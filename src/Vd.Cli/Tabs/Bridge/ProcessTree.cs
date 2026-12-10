using System.Runtime.InteropServices;

namespace Vd.Cli.Tabs.Bridge;

/// <summary>
/// Finds the browser process a native host serves: the browser starts the host (Chromium through cmd.exe), so it is
/// the nearest ancestor with the browser's process name. That process owns the browser's top-level windows, which
/// tells two instances of one browser apart (Edge and Edge Beta are both msedge).
/// </summary>
internal static partial class ProcessTree
{
    private const uint SnapshotProcesses = 0x00000002;
    private const int MaxDepth = 4;

    /// <summary>The nearest ancestor of <paramref name="processId"/> called <paramref name="processName"/> (without .exe), or null.</summary>
    public static int? FindAncestor(int processId, string? processName)
    {
        if (processName is null || !OperatingSystem.IsWindows())
            return null;

        Dictionary<int, (int Parent, string Name)> processes;
        try
        {
            processes = Snapshot();
        }
        catch (Exception ex) when (ex is ExternalException or EntryPointNotFoundException or DllNotFoundException)
        {
            return null;
        }

        var current = processId;
        for (var depth = 0; depth < MaxDepth && processes.TryGetValue(current, out var entry); depth++)
        {
            var parent = entry.Parent;
            if (parent == 0 || parent == current || !processes.TryGetValue(parent, out var parentEntry))
                return null;
            if (Path.GetFileNameWithoutExtension(parentEntry.Name).Equals(processName, StringComparison.OrdinalIgnoreCase))
                return parent;
            current = parent;
        }

        return null;
    }

    private static unsafe Dictionary<int, (int Parent, string Name)> Snapshot()
    {
        var result = new Dictionary<int, (int, string)>();
        var snapshot = CreateToolhelp32Snapshot(SnapshotProcesses, 0);
        if (snapshot == IntPtr.Zero || snapshot == new IntPtr(-1))
            return result;

        try
        {
            var entry = new ProcessEntry32 { Size = (uint)sizeof(ProcessEntry32) };
            for (var ok = Process32First(snapshot, ref entry); ok; ok = Process32Next(snapshot, ref entry))
                result[(int)entry.ProcessId] = ((int)entry.ParentProcessId, new string(entry.ExeFile));
        }
        finally
        {
            CloseHandle(snapshot);
        }

        return result;
    }

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct ProcessEntry32
    {
        public uint Size;
        public uint Usage;
        public uint ProcessId;
        public nuint DefaultHeapId;
        public uint ModuleId;
        public uint Threads;
        public uint ParentProcessId;
        public int PriorityClassBase;
        public uint Flags;
        public fixed char ExeFile[260];
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial IntPtr CreateToolhelp32Snapshot(uint flags, uint processId);

    [LibraryImport("kernel32.dll", EntryPoint = "Process32FirstW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool Process32First(IntPtr snapshot, ref ProcessEntry32 entry);

    [LibraryImport("kernel32.dll", EntryPoint = "Process32NextW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool Process32Next(IntPtr snapshot, ref ProcessEntry32 entry);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(IntPtr handle);
}
