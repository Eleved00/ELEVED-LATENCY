using System.Runtime.Serialization;

namespace ElevedLatency.Core;

[DataContract]
public sealed class Figures
{
    [DataMember] public long Count { get; private set; }
    [DataMember] public double Total { get; private set; }
    [DataMember] public double Highest { get; private set; }
    [DataMember] public string Owner { get; private set; } = "";
    public double Average => Count > 0 ? Total / Count : 0;

    public static Figures From(Series s) => new() { Count = s.Count, Total = s.Own, Highest = s.Highest, Owner = s.HighestOwner };
}

/// <summary>A driver or a core (DPC and ISR), or a process (hard page faults).</summary>
[DataContract]
public sealed class Source
{
    [DataMember] public string Name { get; set; } = "";
    [DataMember] public string Info { get; set; } = "";
    [DataMember] public Figures? Dpc { get; set; }
    [DataMember] public Figures? Isr { get; set; }
    [DataMember] public Figures? Faults { get; set; }
    public double Highest => Math.Max(Dpc?.Highest ?? 0, Isr?.Highest ?? 0);
    public double Total => (Dpc?.Total ?? 0) + (Isr?.Total ?? 0);
}

/// <summary>Everything the window shows about one test. Times are in microseconds.</summary>
[DataContract]
public sealed class TestRecord
{
    [DataMember] public DateTime Started { get; private set; }
    [DataMember] public double Window { get; private set; }
    [DataMember] public long Lost { get; private set; }
    [DataMember] public Figures Wake { get; private set; } = new();
    [DataMember] public Figures Dpc { get; private set; } = new();
    [DataMember] public Figures Isr { get; private set; } = new();
    [DataMember] public Figures Faults { get; private set; } = new();
    [DataMember] public double WakeP95 { get; private set; }
    [DataMember] public double WakeP99 { get; private set; }
    [DataMember] public Source[] Drivers { get; private set; } = [];
    [DataMember] public Source[] Processes { get; private set; } = [];
    [DataMember] public Source[] Cores { get; private set; } = [];
    [DataMember] public double[][] Points { get; private set; } = [];
    public string? File { get; set; }

    /// <summary>Time of all DPCs and ISRs of the whole recording. Wake-up latency and page faults are shown on their own, not added here.</summary>
    public double TotalLatency => Dpc.Total + Isr.Total;
    public double Load(double total) => Window > 0 ? total * 100 / Window : 0;
    public double DriverLoad => Load(TotalLatency);

    /// <summary>Copies the numbers of a session. The caller holds <see cref="Meter.Gate"/>.</summary>
    public static TestRecord From(Meter m, DateTime started, IEnumerable<TimelinePoint> points) => new()
    {
        Started = started,
        Window = m.Window,
        Lost = m.Lost,
        Wake = Figures.From(m.Wake),
        Dpc = Figures.From(m.Dpc),
        Isr = Figures.From(m.Isr),
        Faults = Figures.From(m.Faults),
        WakeP95 = m.RecentWake(0.95),
        WakeP99 = m.RecentWake(0.99),
        Drivers = m.Modules.All.Where(d => d.Dpc.Count + d.Isr.Count > 0)
            .Select(d => new Source { Name = d.Name, Info = d.Description, Dpc = Figures.From(d.Dpc), Isr = Figures.From(d.Isr) }).OrderByDescending(d => d.Highest).ToArray(),
        Processes = m.FaultsByProcess.OrderByDescending(p => p.Value.Count)
            .Select(p => new Source { Name = m.ProcessName(p.Key), Info = $"PID {p.Key}", Faults = Figures.From(p.Value) }).ToArray(),
        Cores = Enumerable.Range(0, m.CpuDpc.Length).Select(i => new Source { Name = $"CPU {i}", Dpc = Figures.From(m.CpuDpc[i]), Isr = Figures.From(m.CpuIsr[i]) }).ToArray(),
        Points = points.Select(p => new[] { p.Wake, p.Dpc, p.Isr, p.Faults }).ToArray()
    };
}
