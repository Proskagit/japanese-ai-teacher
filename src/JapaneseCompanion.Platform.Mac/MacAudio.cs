using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using JapaneseCompanion.Core.Speech;

namespace JapaneseCompanion.Platform.Mac;

/// <summary>Штатный звук macOS, AudioQueue: 16 бит, моно. Частоту под устройство меняет сама система.</summary>
static unsafe partial class AudioQueue
{
    const string Lib = "/System/Library/Frameworks/AudioToolbox.framework/AudioToolbox";
    public const uint IsRunning = 0x6171726E, CurrentDevice = 0x61716364; // 'aqrn', 'aqcd'

    [StructLayout(LayoutKind.Sequential)]
    public struct Format
    {
        public double SampleRate; public uint Id, Flags, BytesPerPacket, FramesPerPacket, BytesPerFrame, Channels, Bits, Reserved;
        // 'lpcm', знаковые целые подряд.
        public static Format Mono16(int rate) => new() { SampleRate = rate, Id = 0x6C70636D, Flags = 4 | 8, BytesPerPacket = 2, FramesPerPacket = 1, BytesPerFrame = 2, Channels = 1, Bits = 16 };
    }
    [StructLayout(LayoutKind.Sequential)] public struct Buffer { public uint Capacity; public byte* Data; public uint Size; }

    [LibraryImport(Lib, EntryPoint = "AudioQueueNewInput")] public static partial int NewInput(in Format f, delegate* unmanaged<nint, nint, Buffer*, nint, uint, nint, void> callback, nint user, nint loop, nint mode, uint flags, out nint queue);
    [LibraryImport(Lib, EntryPoint = "AudioQueueNewOutput")] public static partial int NewOutput(in Format f, delegate* unmanaged<nint, nint, Buffer*, void> callback, nint user, nint loop, nint mode, uint flags, out nint queue);
    [LibraryImport(Lib, EntryPoint = "AudioQueueAllocateBuffer")] public static partial int Allocate(nint queue, uint size, out Buffer* buffer);
    [LibraryImport(Lib, EntryPoint = "AudioQueueEnqueueBuffer")] public static partial int Enqueue(nint queue, Buffer* buffer, uint descriptions, nint description);
    [LibraryImport(Lib, EntryPoint = "AudioQueueStart")] public static partial int Start(nint queue, nint time);
    [LibraryImport(Lib, EntryPoint = "AudioQueueFlush")] public static partial int Flush(nint queue);
    [LibraryImport(Lib, EntryPoint = "AudioQueueStop")] public static partial int Stop(nint queue, byte now);
    [LibraryImport(Lib, EntryPoint = "AudioQueueDispose")] public static partial int Dispose(nint queue, byte now);
    [LibraryImport(Lib, EntryPoint = "AudioQueueSetProperty")] public static partial int Set(nint queue, uint id, in nint value, uint size);
    [LibraryImport(Lib, EntryPoint = "AudioQueueGetProperty")] public static partial int Get(nint queue, uint id, out uint value, ref uint size);
    [LibraryImport(Lib, EntryPoint = "AudioQueueAddPropertyListener")] public static partial int Listen(nint queue, uint id, delegate* unmanaged<nint, nint, uint, void> callback, nint user);
}

public sealed unsafe class MacMicrophone : IAudioRecorder
{
    // Запас по краям, чтобы не терять первый и последний слог.
    static readonly TimeSpan Tail = TimeSpan.FromMilliseconds(350);
    const int Rate = 16000, BufferBytes = Rate * 2 / 20;
    const string NoAccess = "Нет доступа к микрофону. Откройте «Системные настройки» → «Конфиденциальность и безопасность» → «Микрофон» и включите Japanese AI Teacher.";
    nint queue; GCHandle handle; MemoryStream? data;
    // Статус доступа в уже запущенной программе может остаться «не спрашивали» и после ответа: после вопроса просто пишем.
    static bool asked;

    public IReadOnlyList<string> Microphones => [.. MacDevices.Inputs().Select(d => d.Name)];

    public void Start(string? microphone)
    {
        var devices = MacDevices.Inputs(); if (devices.Count == 0) throw new SpeechException("Микрофон не найден.");
        int access = MacDevices.MicrophoneAccess(); if (access is 1 or 2) throw new SpeechException(NoAccess);
        data = new(); handle = GCHandle.Alloc(data);
        try
        {
            Check(AudioQueue.NewInput(AudioQueue.Format.Mono16(Rate), &OnData, GCHandle.ToIntPtr(handle), 0, 0, 0, out queue));
            if (devices.FirstOrDefault(d => d.Name == microphone) is { Uid: { } uid }) using (var id = new CfString(uid)) _ = AudioQueue.Set(queue, AudioQueue.CurrentDevice, id.Handle, (uint)sizeof(nint));
            for (int i = 0; i < 4; i++) { Check(AudioQueue.Allocate(queue, BufferBytes, out var b)); Check(AudioQueue.Enqueue(queue, b, 0, 0)); }
            Check(AudioQueue.Start(queue, 0));
        }
        catch { Close(); throw; }
        // Система показывает вопрос о доступе при первом включении, а записывает пока тишину.
        if (access == 0 && !asked) { asked = true; Close(); throw new SpeechException("macOS спрашивает доступ к микрофону. Разрешите его и начните запись ещё раз."); }
    }

    static void Check(int status) { if (status != 0) throw new SpeechException($"Не удалось включить микрофон (код {status})."); }

    [UnmanagedCallersOnly]
    static void OnData(nint user, nint queue, AudioQueue.Buffer* b, nint time, uint packets, nint description)
    {
        if (GCHandle.FromIntPtr(user).Target is MemoryStream to) to.Write(new ReadOnlySpan<byte>(b->Data, (int)b->Size));
        _ = AudioQueue.Enqueue(queue, b, 0, 0);
    }

    void Close() { if (queue != 0) { _ = AudioQueue.Stop(queue, 1); _ = AudioQueue.Dispose(queue, 1); queue = 0; } if (handle.IsAllocated) handle.Free(); }

    public Task<AudioClip> StopAsync() => queue == 0 ? throw new InvalidOperationException("Запись не идёт") : Task.Delay(Tail).ContinueWith(_ =>
    {
        Close(); var pcm = data!.ToArray(); if (pcm.Length == 0) throw new SpeechException("Микрофон не передал звук. Проверьте, что он подключён.");
        // Без доступа macOS отдаёт ровную тишину.
        if (!pcm.AsSpan().ContainsAnyExcept((byte)0)) throw new SpeechException(NoAccess);
        return new AudioClip(pcm, Rate);
    }, TaskScheduler.Default);
}

public sealed class MacSpeaker : IAudioPlayer
{
    public async Task PlayAsync(AudioClip clip, CancellationToken ct)
    {
        if (clip.Pcm.Length == 0) return;
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously); var handle = GCHandle.Alloc(done); nint queue = 0;
        try
        {
            queue = Begin(clip, GCHandle.ToIntPtr(handle));
            // Запас на случай, если устройство пропало и сигнала о конце не будет.
            var limit = TimeSpan.FromSeconds(clip.Pcm.Length / 2.0 / clip.SampleRate + 3);
            using (ct.Register(() => done.TrySetResult())) try { await done.Task.WaitAsync(limit, CancellationToken.None); } catch (TimeoutException e) { throw new SpeechException("Воспроизведение прервалось.", e); }
        }
        finally { if (queue != 0) End(queue); handle.Free(); }
    }

    static void End(nint queue) { _ = AudioQueue.Stop(queue, 1); _ = AudioQueue.Dispose(queue, 1); }

    static unsafe nint Begin(AudioClip clip, nint user)
    {
        nint queue = 0;
        void Check(int status) { if (status == 0) return; if (queue != 0) End(queue); throw new SpeechException($"Не удалось включить звук (код {status})."); }
        Check(AudioQueue.NewOutput(AudioQueue.Format.Mono16(clip.SampleRate), &Played, 0, 0, 0, 0, out queue));
        Check(AudioQueue.Listen(queue, AudioQueue.IsRunning, &Changed, user));
        AudioQueue.Buffer* b; Check(AudioQueue.Allocate(queue, (uint)clip.Pcm.Length, out b));
        clip.Pcm.CopyTo(new Span<byte>(b->Data, clip.Pcm.Length)); b->Size = (uint)clip.Pcm.Length;
        Check(AudioQueue.Enqueue(queue, b, 0, 0)); Check(AudioQueue.Start(queue, 0));
        // Доиграть всё, что в очереди, и остановиться.
        _ = AudioQueue.Flush(queue); Check(AudioQueue.Stop(queue, 0));
        return queue;
    }

    [UnmanagedCallersOnly] static unsafe void Played(nint user, nint queue, AudioQueue.Buffer* b) { }

    [UnmanagedCallersOnly]
    static void Changed(nint user, nint queue, uint id)
    {
        uint running = 1, size = 4;
        if (AudioQueue.Get(queue, id, out running, ref size) == 0 && running == 0 && GCHandle.FromIntPtr(user).Target is TaskCompletionSource done) done.TrySetResult();
    }
}
