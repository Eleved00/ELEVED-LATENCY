namespace ElevedLatency.Core;

/// <summary>
/// A thread with the priority of a professional audio program that sleeps and wakes every 10 ms.
/// The trace measures how long Windows takes to run it once it is ready.
/// </summary>
internal sealed unsafe class WakeProbe : IDisposable
{
    private readonly Thread _thread;
    private volatile bool _stop;
    public volatile uint ThreadId;

    public WakeProbe()
    {
        _thread = new Thread(Run) { IsBackground = true, Priority = ThreadPriority.Highest, Name = "wake probe" };
        _thread.Start();
    }

    private void Run()
    {
        const uint highResolution = 2, allAccess = 0x1F0003;
        const int critical = 2;
        Thread.BeginThreadAffinity();
        uint index = 0;
        nint task = Native.AvSetMmThreadCharacteristicsW("Pro Audio", ref index);
        if (task != 0) Native.AvSetMmThreadPriority(task, critical);
        nint timer = Native.CreateWaitableTimerExW(null, null, highResolution, allAccess);
        if (timer == 0) timer = Native.CreateWaitableTimerExW(null, null, 0, allAccess);
        if (timer != 0)
        {
            ThreadId = Native.GetCurrentThreadId();
            long due = -100_000; // 10 ms
            while (!_stop && Native.SetWaitableTimer(timer, &due, 0, null, null, false)) Native.WaitForSingleObject(timer, 1000);
            ThreadId = 0;
            Native.CloseHandle(timer);
        }
        if (task != 0) Native.AvRevertMmThreadCharacteristics(task);
        Thread.EndThreadAffinity();
    }

    public void Dispose()
    {
        _stop = true;
        _thread.Join(2000);
    }
}
