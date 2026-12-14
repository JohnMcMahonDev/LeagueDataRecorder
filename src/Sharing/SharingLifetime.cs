using System.Diagnostics;
using System.Management;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace League_Data_Recorder;

// Keep both Syncthing's monitor and its worker tied to the recorder's lifetime.
internal static class SharingLifetime
{
    [StructLayout(LayoutKind.Sequential)]
    private struct ExtendedLimits
    {
        public long ProcessTime, JobTime;
        public uint Flags;
        public nuint MinimumWorkingSet, MaximumWorkingSet;
        public uint ActiveProcessLimit;
        public nuint Affinity;
        public uint PriorityClass, SchedulingClass;
        public ulong ReadOperations, WriteOperations, OtherOperations, ReadBytes, WriteBytes, OtherBytes;
        public nuint ProcessMemory, JobMemory, PeakProcessMemory, PeakJobMemory;
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateJobObjectW", SetLastError = true)]
    private static extern SafeFileHandle CreateJobObject(IntPtr attributes, IntPtr name);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetInformationJobObject(SafeFileHandle job, int kind, ref ExtendedLimits limits, int size);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AssignProcessToJobObject(SafeFileHandle job, SafeProcessHandle process);

    internal static SafeFileHandle? Track(Process engine)
    {
        var job = CreateJobObject(IntPtr.Zero, IntPtr.Zero);
        var limits = new ExtendedLimits { Flags = 0x2000 }; // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
        if (!job.IsInvalid && SetInformationJobObject(job, 9, ref limits, Marshal.SizeOf<ExtendedLimits>())
            && AssignProcessToJobObject(job, engine.SafeHandle)) return job;
        job.Dispose();
        return null; // Some managed desktops disallow nested jobs. Normal shutdown still applies.
    }

    internal static bool Matches(string? exe, string? command, string expected, string home) =>
        string.Equals(exe, expected, StringComparison.OrdinalIgnoreCase) && command != null &&
        command.Contains(" serve ", StringComparison.OrdinalIgnoreCase) &&
        (command.Contains("\"--home=" + home + "\"", StringComparison.OrdinalIgnoreCase)
         || command.Contains(" --home=\"" + home + "\"", StringComparison.OrdinalIgnoreCase)
         || !home.Contains(' ') && command.Contains(" --home=" + home + " ", StringComparison.OrdinalIgnoreCase));

    // An older instance may have left a worker behind. Do not rewrite its port/key
    // or touch a personal Syncthing installation. Restrict recovery to this session.
    internal static List<Process> FindExisting(string exe, string home)
    {
        var found = new List<Process>();
        try
        {
            using var current = Process.GetCurrentProcess();
            using var search = new ManagementObjectSearcher(
                "SELECT ProcessId,ExecutablePath,CommandLine FROM Win32_Process WHERE Name='syncthing.exe' AND SessionId=" + current.SessionId);
            using var results = search.Get();
            foreach (ManagementObject item in results)
            using (item)
            {
                if (!Matches(item["ExecutablePath"] as string, item["CommandLine"] as string, exe, home)) continue;
                Process? process = null;
                try
                {
                    process = Process.GetProcessById((int)(uint)item["ProcessId"]);
                    // Hold a handle to the specific instance through the prompt.
                    if (!process.SafeHandle.IsInvalid && !process.HasExited &&
                        string.Equals(process.MainModule?.FileName, exe, StringComparison.OrdinalIgnoreCase))
                    {
                        found.Add(process);
                        process = null;
                    }
                }
                catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
                finally { process?.Dispose(); }
            }
        }
        catch (Exception ex) when (ex is ManagementException or COMException or UnauthorizedAccessException or InvalidOperationException)
        { Debug.WriteLine("Existing engine check unavailable. " + ex.Message); }
        return found;
    }

    internal static async Task CheckExistingAsync(string exe, string home, Func<bool>? confirm, CancellationToken token)
    {
        var matches = await Task.Run(() => FindExisting(exe, home), token);
        try
        {
            token.ThrowIfCancellationRequested();
            if (matches.All(p => p.HasExited)) return;
            if (confirm?.Invoke() != true)
                throw new IOException("A sharing engine is still running for this profile. Use Retry share to restart it.");
            token.ThrowIfCancellationRequested();
            foreach (var process in matches)
            {
                if (process.HasExited) continue;
                try { process.Kill(); }
                catch (InvalidOperationException) when (process.HasExited) { }
            }
            foreach (var process in matches) await process.WaitForExitAsync(token).WaitAsync(TimeSpan.FromSeconds(6), token);
        }
        finally { foreach (var process in matches) process.Dispose(); }
    }
}
