using System.Runtime.InteropServices;

namespace ElevedLatency.Core;

internal static unsafe class Native
{
    public delegate void EventCallback(byte* record);
    public delegate uint BufferCallback(byte* logfile);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] public static extern int StartTraceW(out ulong session, string name, byte* properties);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] public static extern int ControlTraceW(ulong session, string name, byte* properties, uint control);
    [DllImport("advapi32.dll", SetLastError = true)] public static extern ulong OpenTraceW(byte* logfile);
    [DllImport("advapi32.dll")] public static extern int ProcessTrace(ulong* handles, uint count, void* start, void* end);
    [DllImport("advapi32.dll")] public static extern int CloseTrace(ulong handle);

    [DllImport("ntdll.dll")] public static extern int NtQuerySystemInformation(int kind, byte* buffer, int size, out int needed);

    [DllImport("advapi32.dll", SetLastError = true)] public static extern bool OpenProcessToken(nint process, uint access, out nint token);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] public static extern bool LookupPrivilegeValueW(string? system, string name, out long luid);
    [DllImport("advapi32.dll", SetLastError = true)] public static extern bool AdjustTokenPrivileges(nint token, bool disableAll, byte* state, int size, void* previous, void* needed);
    [DllImport("kernel32.dll")] public static extern nint GetCurrentProcess();
    [DllImport("kernel32.dll")] public static extern bool CloseHandle(nint handle);

    [DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();
    [DllImport("kernel32.dll")] public static extern nint OpenThread(uint access, bool inherit, uint id);
    [DllImport("kernel32.dll")] public static extern uint GetProcessIdOfThread(nint thread);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] public static extern nint CreateWaitableTimerExW(void* security, string? name, uint flags, uint access);
    [DllImport("kernel32.dll")] public static extern bool SetWaitableTimer(nint timer, long* due, int period, void* routine, void* argument, bool resume);
    [DllImport("kernel32.dll")] public static extern uint WaitForSingleObject(nint handle, uint ms);
    [DllImport("avrt.dll", CharSet = CharSet.Unicode)] public static extern nint AvSetMmThreadCharacteristicsW(string task, ref uint index);
    [DllImport("avrt.dll")] public static extern bool AvSetMmThreadPriority(nint handle, int priority);
    [DllImport("avrt.dll")] public static extern bool AvRevertMmThreadCharacteristics(nint handle);

    /// <summary>Recent Windows builds hide the addresses of the drivers unless this privilege is on.</summary>
    public static void EnableDebugPrivilege()
    {
        if (!OpenProcessToken(GetCurrentProcess(), 0x28, out nint token)) return;
        if (LookupPrivilegeValueW(null, "SeDebugPrivilege", out long luid))
        {
            byte* state = stackalloc byte[16];
            *(uint*)state = 1;
            *(long*)(state + 4) = luid;
            *(uint*)(state + 12) = 2;
            AdjustTokenPrivileges(token, false, state, 16, null, null);
        }
        CloseHandle(token);
    }
}
