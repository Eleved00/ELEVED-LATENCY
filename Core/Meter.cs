using System.Diagnostics;

namespace ElevedLatency.Core;

/// <summary>Count, total, highest value and distribution of one kind of latency, in microseconds.</summary>
public sealed class Series
{
    public static readonly double[] Limits = [250, 500, 1000, 2000, 4000];
    public long Count { get; private set; }
    public double Total { get; private set; }
    /// <summary>Part of <see cref="Total"/> in which another interrupt or DPC had taken over the same core.</summary>
    public double Nested { get; set; }
    /// <summary>Time this routine really used: an interrupt that cuts in is counted once, for its own driver.</summary>
    public double Own => Total - Nested;
    public double Highest { get; private set; }
    public string HighestOwner { get; private set; } = "";
    public long[] Buckets { get; } = new long[Limits.Length + 1];
    public double Average => Count > 0 ? Total / Count : 0;

    public void Add(double us, string owner = "")
    {
        Count++;
        Total += us;
        if (us > Highest) { Highest = us; HighestOwner = owner; }
        int b = 0;
        while (b < Limits.Length && us >= Limits[b]) b++;
        Buckets[b]++;
    }
}

public readonly struct TimelinePoint(double wake, double dpc, double isr, int faults)
{
    public double Wake => wake;
    public double Dpc => dpc;
    public double Isr => isr;
    public int Faults => faults;
}

/// <summary>All the numbers of one session. Written by the trace thread, read by the window under <see cref="Gate"/>.</summary>
public sealed class Meter
{
    public object Gate { get; } = new();
    public Series Isr { get; } = new();
    public Series Dpc { get; } = new();
    public Series Wake { get; } = new();
    public Series Faults { get; } = new();
    public double CurrentWake { get; private set; }
    public Series[] CpuIsr { get; }
    public Series[] CpuDpc { get; }
    public KernelModules Modules { get; } = new();
    public Dictionary<uint, Series> FaultsByProcess { get; } = [];
    public long Lost { get; set; }

    /// <summary>Microseconds between the first and the last interrupt or DPC: the length of the test as Windows saw it.</summary>
    public double Window { get; private set; }
    private double _firstAt = -1;

    /// <summary>Share of the test spent in these routines. The time of all cores is added up, as in Microsoft's own summaries.</summary>
    public double Load(Series s) => Window > 0 ? s.Own * 100 / Window : 0;
    public double TotalLoad => Load(Dpc) + Load(Isr);

    /// <summary>Time of all DPCs and ISRs of the whole recording, in microseconds.</summary>
    public double TotalLatency => Dpc.Own + Isr.Own;

    public (int Core, double Load) BusiestCore()
    {
        int best = 0;
        for (int i = 1; i < CpuDpc.Length; i++)
            if (CpuDpc[i].Own + CpuIsr[i].Own > CpuDpc[best].Own + CpuIsr[best].Own) best = i;
        return (best, Load(CpuDpc[best]) + Load(CpuIsr[best]));
    }

    private readonly Queue<double> _recent = new();
    private readonly Dictionary<uint, string> _names = [];
    private double _tickWake, _tickDpc, _tickIsr;
    private int _tickFaults;
    private readonly List<(double Start, double End)>[] _finished;

    public Meter()
    {
        int n = Environment.ProcessorCount;
        CpuIsr = Enumerable.Range(0, n).Select(_ => new Series()).ToArray();
        CpuDpc = Enumerable.Range(0, n).Select(_ => new Series()).ToArray();
        _finished = Enumerable.Range(0, n).Select(_ => new List<(double, double)>()).ToArray();
    }

    /// <summary>More than ten seconds in one routine is a clock error, not a latency.</summary>
    private static bool Valid(double us) => us >= 0 && us <= 10_000_000;

    public void AddRoutine(bool isr, int cpu, ulong address, double us, double at)
    {
        if (!Valid(us)) return;
        if (_firstAt < 0) _firstAt = at - us;
        Window = Math.Max(Window, at - _firstAt);
        DriverStats driver = Modules.Find(address);
        (isr ? driver.Isr : driver.Dpc).Add(us);
        (isr ? Isr : Dpc).Add(us, driver.Name);
        Series[] cpus = isr ? CpuIsr : CpuDpc;
        if (cpu < cpus.Length)
        {
            cpus[cpu].Add(us);
            double inside = TimeInside(cpu, at - us, at);
            cpus[cpu].Nested += inside;
            (isr ? driver.Isr : driver.Dpc).Nested += inside;
            (isr ? Isr : Dpc).Nested += inside;
        }
        if (isr) _tickIsr = Math.Max(_tickIsr, us); else _tickDpc = Math.Max(_tickDpc, us);
    }

    /// <summary>Routines report when they end, so those that interrupted this one are the last entries of its core.</summary>
    private double TimeInside(int cpu, double start, double end)
    {
        List<(double Start, double End)> done = _finished[cpu];
        double inside = 0;
        while (done.Count > 0 && done[done.Count - 1].Start >= start)
        {
            inside += done[done.Count - 1].End - done[done.Count - 1].Start;
            done.RemoveAt(done.Count - 1);
        }
        if (done.Count >= 64) done.RemoveRange(0, 32);
        done.Add((start, end));
        return inside;
    }

    public void AddWake(double us)
    {
        if (!Valid(us)) return;
        CurrentWake = us;
        Wake.Add(us);
        _recent.Enqueue(us);
        if (_recent.Count > 1000) _recent.Dequeue();
        _tickWake = Math.Max(_tickWake, us);
    }

    public void AddFault(uint process, double us)
    {
        if (!Valid(us)) return;
        if (!FaultsByProcess.TryGetValue(process, out Series? s)) FaultsByProcess[process] = s = new Series();
        s.Add(us);
        Faults.Add(us, ProcessName(process));
        _tickFaults++;
    }

    public string ProcessName(uint id)
    {
        if (_names.TryGetValue(id, out string? name)) return name;
        try { using Process p = Process.GetProcessById((int)id); name = p.ProcessName; }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { name = $"PID {id}"; }
        return _names[id] = name;
    }

    /// <summary>Percentile of the last 1000 wake-ups.</summary>
    public double RecentWake(double p)
    {
        if (_recent.Count == 0) return 0;
        double[] sorted = _recent.ToArray();
        Array.Sort(sorted);
        return sorted[(int)Math.Round((sorted.Length - 1) * p, MidpointRounding.AwayFromZero)];
    }

    /// <summary>Highest values since the previous call, for the live chart.</summary>
    public TimelinePoint TakeTick()
    {
        var point = new TimelinePoint(_tickWake, _tickDpc, _tickIsr, _tickFaults);
        _tickWake = _tickDpc = _tickIsr = _tickFaults = 0;
        return point;
    }
}
