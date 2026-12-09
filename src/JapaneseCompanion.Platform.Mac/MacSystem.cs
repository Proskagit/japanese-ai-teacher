using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using JapaneseCompanion.Core.Ai;
using JapaneseCompanion.Infrastructure;

namespace JapaneseCompanion.Platform.Mac;

static partial class Cf
{
    const string Lib = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    public const uint Utf8 = 0x08000100;
    [LibraryImport(Lib)] public static partial nint CFStringCreateWithBytes(nint allocator, byte[] bytes, nint length, uint encoding, byte external);
    [LibraryImport(Lib)] public static partial byte CFStringGetCString(nint text, byte[] buffer, nint size, uint encoding);
    [LibraryImport(Lib)] public static partial nint CFDataCreate(nint allocator, byte[] bytes, nint length);
    [LibraryImport(Lib)] public static partial nint CFDataGetBytePtr(nint data);
    [LibraryImport(Lib)] public static partial nint CFDataGetLength(nint data);
    [LibraryImport(Lib)] public static partial nint CFDictionaryCreate(nint allocator, nint[] keys, nint[] values, nint count, nint keyCalls, nint valueCalls);
    [LibraryImport(Lib)] public static partial void CFRelease(nint o);
    static readonly nint Handle = NativeLibrary.Load(Lib);
    public static readonly nint KeyCalls = NativeLibrary.GetExport(Handle, "kCFTypeDictionaryKeyCallBacks"), ValueCalls = NativeLibrary.GetExport(Handle, "kCFTypeDictionaryValueCallBacks"), True = Marshal.ReadIntPtr(NativeLibrary.GetExport(Handle, "kCFBooleanTrue"));
    public static string? Text(nint s) { var b = new byte[1024]; return s != 0 && CFStringGetCString(s, b, b.Length, Utf8) != 0 ? Encoding.UTF8.GetString(b, 0, Array.IndexOf(b, (byte)0)) : null; }
}

sealed class CfString(string text) : IDisposable
{
    public nint Handle { get; } = Create(Encoding.UTF8.GetBytes(text));
    static nint Create(byte[] b) => Cf.CFStringCreateWithBytes(0, b, b.Length, Cf.Utf8, 0);
    public void Dispose() => Cf.CFRelease(Handle);
}

static partial class MacDevices
{
    const string Core = "/System/Library/Frameworks/CoreAudio.framework/CoreAudio", Objc = "/usr/lib/libobjc.A.dylib";
    [StructLayout(LayoutKind.Sequential)] struct Address { public uint Selector, Scope, Element; }
    [LibraryImport(Core)] private static partial int AudioObjectGetPropertyDataSize(uint id, in Address a, uint qualifierSize, nint qualifier, out uint size);
    [LibraryImport(Core)] private static partial int AudioObjectGetPropertyData(uint id, in Address a, uint qualifierSize, nint qualifier, ref uint size, nint data);
    [LibraryImport(Objc, StringMarshalling = StringMarshalling.Utf8)] private static partial nint objc_getClass(string name);
    [LibraryImport(Objc, StringMarshalling = StringMarshalling.Utf8)] private static partial nint sel_registerName(string name);
    [LibraryImport(Objc, EntryPoint = "objc_msgSend")] private static partial nint Send(nint target, nint selector, nint argument);

    static Address At(string selector, string scope = "glob") => new() { Selector = Code(selector), Scope = Code(scope) };
    static uint Code(string s) => (uint)(s[0] << 24 | s[1] << 16 | s[2] << 8 | s[3]);

    static byte[] Read(uint id, Address a)
    {
        if (AudioObjectGetPropertyDataSize(id, a, 0, 0, out uint size) != 0 || size == 0) return [];
        nint p = Marshal.AllocHGlobal((int)size);
        try { if (AudioObjectGetPropertyData(id, a, 0, 0, ref size, p) != 0) return []; var b = new byte[size]; Marshal.Copy(p, b, 0, b.Length); return b; }
        finally { Marshal.FreeHGlobal(p); }
    }
    static string? Text(uint id, string selector) { if (Read(id, At(selector)) is not { Length: 8 } b) return null; nint s = (nint)BitConverter.ToInt64(b); if (s == 0) return null; try { return Cf.Text(s); } finally { Cf.CFRelease(s); } }

    /// <summary>Устройства со входом. Выбранное в системе — первое.</summary>
    public static IReadOnlyList<(string Name, string? Uid)> Inputs()
    {
        uint main = Read(1, At("dIn ")) is { Length: 4 } d ? BitConverter.ToUInt32(d) : 0;
        return [.. MemoryMarshal.Cast<byte, uint>(Read(1, At("dev#"))).ToArray().Where(id => Read(id, At("stm#", "inpt")).Length > 0).OrderByDescending(id => id == main)
            .Select(id => (Name: Text(id, "lnam") ?? "", Uid: Text(id, "uid "))).Where(x => x.Name.Length > 0)];
    }

    /// <returns>0 — ещё не спрашивали, 1 — запрещено правилами, 2 — отказано, 3 — разрешено.</returns>
    public static int MicrophoneAccess()
    {
        NativeLibrary.Load("/System/Library/Frameworks/AVFoundation.framework/AVFoundation"); using var audio = new CfString("soun"); // AVMediaTypeAudio
        return (int)Send(objc_getClass("AVCaptureDevice"), sel_registerName("authorizationStatusForMediaType:"), audio.Handle);
    }
}

/// <summary>Связка ключей macOS. Прочитанное помним: неподписанную программу система может спрашивать о доступе при каждом чтении.</summary>
public sealed partial class KeychainSecretStore(string service = "JapaneseCompanion") : ISecretStore
{
    const string Lib = "/System/Library/Frameworks/Security.framework/Security";
    const int NotFound = -25300;
    [LibraryImport(Lib)] private static partial int SecItemAdd(nint attributes, nint result);
    [LibraryImport(Lib)] private static partial int SecItemUpdate(nint query, nint changes);
    [LibraryImport(Lib)] private static partial int SecItemDelete(nint query);
    [LibraryImport(Lib)] private static partial int SecItemCopyMatching(nint query, out nint result);
    static readonly nint Handle = NativeLibrary.Load(Lib);
    static nint Const(string name) => Marshal.ReadIntPtr(NativeLibrary.GetExport(Handle, name));
    readonly Dictionary<string, string?> known = []; readonly Lock gate = new();

    /// <summary>Словарь из записи этой программы и дополнительных полей.</summary>
    T With<T>(string? name, (nint Key, nint Value)[] more, Func<nint, T> use)
    {
        using var s = new CfString(service); using var n = new CfString(name ?? "");
        (nint Key, nint Value)[] all = name is null ? more : [(Const("kSecClass"), Const("kSecClassGenericPassword")), (Const("kSecAttrService"), s.Handle), (Const("kSecAttrAccount"), n.Handle), .. more];
        nint d = Cf.CFDictionaryCreate(0, [.. all.Select(x => x.Key)], [.. all.Select(x => x.Value)], all.Length, Cf.KeyCalls, Cf.ValueCalls);
        try { return use(d); } finally { Cf.CFRelease(d); }
    }

    public string? Load(string name)
    {
        lock (gate)
        {
            if (known.TryGetValue(name, out var saved)) return saved;
            return known[name] = With(name, [(Const("kSecReturnData"), Cf.True)], q =>
            {
                if (SecItemCopyMatching(q, out nint data) != 0 || data == 0) return null;
                try { var b = new byte[(int)Cf.CFDataGetLength(data)]; Marshal.Copy(Cf.CFDataGetBytePtr(data), b, 0, b.Length); return Encoding.UTF8.GetString(b); } finally { Cf.CFRelease(data); }
            });
        }
    }

    public void Save(string name, string value)
    {
        lock (gate)
        {
            var bytes = Encoding.UTF8.GetBytes(value); nint data = Cf.CFDataCreate(0, bytes, bytes.Length);
            try
            {
                (nint, nint)[] field = [(Const("kSecValueData"), data)];
                int status = With(name, [], q => With(null, field, c => SecItemUpdate(q, c))); if (status == NotFound) status = With(name, field, q => SecItemAdd(q, 0));
                if (status != 0) throw new CryptographicException($"Связка ключей не сохранила вход (код {status}).");
                known[name] = value;
            }
            finally { Cf.CFRelease(data); }
        }
    }

    public void Delete(string name) { lock (gate) { With(name, [], SecItemDelete); known[name] = null; } }
}

/// <summary>
/// Движки закрываются вместе с программой. На случай сбоя рядом с каждым работает маленький сторож:
/// когда программы больше нет, он закрывает движок.
/// </summary>
public sealed class MacEngineHost : EngineHost
{
    const string Watch = "trap '' INT HUP; while kill -0 $0 2>/dev/null && kill -0 $1 2>/dev/null; do sleep 1; done; if kill -0 $1 2>/dev/null; then pkill -P $1; kill $1; fi";
    readonly ConcurrentBag<Process> running = [];

    protected override void Own(Process process)
    {
        running.Add(process); var info = new ProcessStartInfo("/bin/sh") { UseShellExecute = false };
        foreach (var a in new[] { "-c", Watch, Environment.ProcessId.ToString(), process.Id.ToString() }) info.ArgumentList.Add(a);
        Process.Start(info)!.Dispose();
    }

    public override void Dispose() { foreach (var p in running) { try { p.Kill(true); } catch (InvalidOperationException) { } p.Dispose(); } running.Clear(); }
}
