using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using JapaneseCompanion.Infrastructure;

namespace JapaneseCompanion.Platform.Windows;

/// <summary>Все движки входят в Windows Job: они закрываются вместе с приложением, даже если оно упало.</summary>
public sealed class WindowsEngineHost : EngineHost
{
    readonly nint job = CreateJob();

    protected override void Own(Process process) { if (!AssignProcessToJobObject(job, process.Handle)) throw new Win32Exception(); }

    static nint CreateJob()
    {
        var h = CreateJobObjectW(0, null); var info = new ExtendedLimits { Flags = 0x2000 }; // KILL_ON_JOB_CLOSE
        if (h == 0 || !SetInformationJobObject(h, 9, ref info, Marshal.SizeOf<ExtendedLimits>())) throw new Win32Exception();
        return h;
    }

    public override void Dispose() => CloseHandle(job);

    // JOBOBJECT_EXTENDED_LIMIT_INFORMATION, x64: 144 байта, LimitFlags по смещению 16.
    [StructLayout(LayoutKind.Explicit, Size = 144)] struct ExtendedLimits { [FieldOffset(16)] public uint Flags; }
    [DllImport("kernel32", SetLastError = true, CharSet = CharSet.Unicode)] static extern nint CreateJobObjectW(nint attributes, string? name);
    [DllImport("kernel32", SetLastError = true)] static extern bool SetInformationJobObject(nint job, int kind, ref ExtendedLimits info, int size);
    [DllImport("kernel32", SetLastError = true)] static extern bool AssignProcessToJobObject(nint job, nint process);
    [DllImport("kernel32")] static extern bool CloseHandle(nint h);
}
