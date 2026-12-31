using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace ElevedLatency.Core;

/// <summary>Live Windows kernel trace: interrupts, DPCs, hard page faults and the wake-ups of the probe thread.</summary>
public sealed unsafe class TraceSession : IDisposable
{
    private const string Name = "ElevedLatencySession";
    private const int PropertiesSize = 120, LogfileSize = 448;
    private const uint Query = 0, Stop = 1;

    private static readonly Guid PerfInfo = new("ce1dbfb4-137e-4da6-87b0-3f59aa102cbc");
    private static readonly Guid PageFault = new("3d6fa8d3-fe05-11d0-9dda-00c04fd7ba7c");
    private static readonly Guid ThreadEvents = new("3d6fa8d1-fe05-11d0-9dda-00c04fd7ba7c");
    private static readonly double UsPerTick = 1e6 / Stopwatch.Frequency;

    private readonly Native.EventCallback _onEvent;   // kept alive while Windows calls them
    private readonly Native.BufferCallback _onBuffer;
    private readonly WakeProbe _probe;
    private readonly Thread _reader;
    private readonly Dictionary<uint, uint> _processOfThread = [];
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private ulong _session, _trace;
    private long _readyAt;
    private bool _probeWaiting = true, _disposed;

    public Meter Meter { get; }
    public TimeSpan Elapsed => _clock.Elapsed;

    public TraceSession()
    {
        Native.EnableDebugPrivilege();
        Meter = new Meter();
        Control(0, Stop); // left over from a crash
        _onEvent = OnEvent;
        _onBuffer = _ => 1;

        byte* p = stackalloc byte[PropertiesSize + 256];
        Prepare(p, PropertiesSize + 256);
        *(uint*)(p + 40) = 1;                       // QPC clock
        *(uint*)(p + 48) = 64;                      // KB per buffer
        *(uint*)(p + 52) = 64;                      // buffers
        *(uint*)(p + 56) = 256;
        *(uint*)(p + 64) = 0x100 | 0x02000000;      // real time, private system logger
        *(uint*)(p + 68) = 1;                       // flush every second
        *(uint*)(p + 72) = 0x2 | 0x10 | 0x20 | 0x40 | 0x800 | 0x2000; // thread, context switch, DPC, interrupt, dispatcher, hard faults
        int error = Native.StartTraceW(out _session, Name, p);
        if (error != 0) throw new Win32Exception(error);

        _probe = new WakeProbe();
        nint loggerName = Marshal.StringToHGlobalUni(Name);
        try
        {
            byte* log = stackalloc byte[LogfileSize];
            for (int i = 0; i < LogfileSize; i++) log[i] = 0;
            *(nint*)(log + 8) = loggerName;
            *(uint*)(log + 28) = 0x100 | 0x1000 | 0x10000000; // real time, raw timestamps, event records
            *(nint*)(log + 400) = Marshal.GetFunctionPointerForDelegate(_onBuffer);
            *(nint*)(log + 424) = Marshal.GetFunctionPointerForDelegate(_onEvent);
            _trace = Native.OpenTraceW(log);
            error = Marshal.GetLastWin32Error();
        }
        finally { Marshal.FreeHGlobal(loggerName); }
        if (_trace == ulong.MaxValue)
        {
            _probe.Dispose();
            Control(_session, Stop);
            throw new Win32Exception(error);
        }
        _reader = new Thread(() => { ulong h = _trace; Native.ProcessTrace(&h, 1, null, null); }) { IsBackground = true, Priority = ThreadPriority.AboveNormal, Name = "trace reader" };
        _reader.Start();
    }

    private static void Prepare(byte* p, int size)
    {
        for (int i = 0; i < size; i++) p[i] = 0;
        *(uint*)p = (uint)size;
        *(uint*)(p + 44) = 0x20000;
        *(uint*)(p + 116) = PropertiesSize;
    }

    /// <summary>Returns the events and buffers Windows had to drop.</summary>
    private static long Control(ulong session, uint code)
    {
        byte* p = stackalloc byte[PropertiesSize + 256];
        Prepare(p, PropertiesSize + 256);
        return Native.ControlTraceW(session, Name, p, code) == 0 ? *(uint*)(p + 88) + *(uint*)(p + 100) : 0;
    }

    /// <summary>True while another program records with the shared Windows kernel logger.</summary>
    public static bool OtherTraceRunning()
    {
        byte* p = stackalloc byte[PropertiesSize + 256];
        Prepare(p, PropertiesSize + 256);
        *(uint*)(p + 112) = 0;
        return Native.ControlTraceW(0, "NT Kernel Logger", p, Query) == 0;
    }

    public void UpdateLost() { if (!_disposed) Meter.Lost = Control(_session, Query); }

    private void OnEvent(byte* e)
    {
        Guid* provider = (Guid*)(e + 24);
        byte opcode = e[45];
        long time = *(long*)(e + 16);
        int length = *(ushort*)(e + 86);
        byte* data = *(byte**)(e + 96);
        if (data == null) return;

        if (*provider == ThreadEvents) OnThread(opcode, time, data, length);
        else if (*provider == PerfInfo)
        {
            bool isr = opcode is 67 or 50, dpc = opcode is 66 or 68 or 69;
            if (!(isr || dpc) || length < 16) return;
            double us = Math.Max(0, time - *(long*)data) * UsPerTick;
            lock (Meter.Gate) Meter.AddRoutine(isr, *(ushort*)(e + 80), *(ulong*)(data + 8), us, time * UsPerTick);
        }
        else if (*provider == PageFault && opcode == 32 && length >= 40)
        {
            double us = Math.Max(0, time - *(long*)data) * UsPerTick;
            uint process = ProcessOf(*(uint*)(data + 32));
            lock (Meter.Gate) Meter.AddFault(process, us);
        }
    }

    private void OnThread(byte opcode, long time, byte* data, int length)
    {
        if (length < 8) return;
        uint first = *(uint*)data, second = *(uint*)(data + 4), probe = _probe.ThreadId;
        switch (opcode)
        {
            case 1 or 3: _processOfThread[second] = first; break;
            case 2: _processOfThread.Remove(second); break;
            case 50 when probe != 0 && first == probe: // the probe is ready to run
                if (_probeWaiting) _readyAt = time;
                break;
            case 36 when probe != 0 && first == probe: // the probe is running
                if (_readyAt != 0 && time >= _readyAt) lock (Meter.Gate) Meter.AddWake((time - _readyAt) * UsPerTick);
                _readyAt = 0;
                break;
            case 36 when probe != 0 && second == probe: // it left the CPU: only a real wait counts, not a move to another core
                _probeWaiting = length < 15 || data[14] == 5;
                if (!_probeWaiting) _readyAt = 0;
                break;
        }
    }

    private uint ProcessOf(uint thread)
    {
        if (_processOfThread.TryGetValue(thread, out uint process)) return process;
        nint h = Native.OpenThread(0x800, false, thread);
        if (h != 0) { process = Native.GetProcessIdOfThread(h); Native.CloseHandle(h); }
        return _processOfThread[thread] = process != 0 ? process : 4;
    }

    public void Dispose()
    {
        if (_disposed) return;
        UpdateLost();
        _disposed = true;
        _clock.Stop();
        _probe.Dispose();
        Control(_session, Stop);  // Windows delivers the last buffers, then the reader ends
        _reader.Join(5000);
        Native.CloseTrace(_trace);
    }
}
