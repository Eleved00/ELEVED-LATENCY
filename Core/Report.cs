using System.Globalization;
using System.Text;

namespace ElevedLatency.Core;

public static class Report
{
    public static string Build(Meter m, TimeSpan elapsed)
    {
        var text = new StringBuilder();
        void Line(string s = "") => text.AppendLine(s);
        string N(double v) => v.ToString("0.00", CultureInfo.InvariantCulture);
        void Part(string title, Series s)
        {
            Line($"{title}: count {s.Count}, highest {N(s.Highest)} us {s.HighestOwner}, average {N(s.Average)} us, total {N(s.Own / 1000)} ms");
            Line($"  <250: {s.Buckets[0]}  250-500: {s.Buckets[1]}  500-1000: {s.Buckets[2]}  1000-2000: {s.Buckets[3]}  2000-4000: {s.Buckets[4]}  >=4000: {s.Buckets[5]}");
        }
        lock (m.Gate)
        {
            Line("ELEVED LATENCY report");
            Line($"Duration {N(elapsed.TotalSeconds)} s, lost events {m.Lost}, drivers known {m.Modules.Count}");
            Line($"Total latency of the whole recording: {(m.TotalLatency / 1000).ToString("0.000", CultureInfo.InvariantCulture)} ms = {(m.TotalLatency * 1000).ToString("0", CultureInfo.InvariantCulture)} ns");
            (int core, double load) = m.BusiestCore();
            Line($"CPU time in DPC {m.Load(m.Dpc):0.000} %, in ISR {m.Load(m.Isr):0.000} %, together {m.TotalLoad:0.000} %, measured over {N(m.Window / 1e6)} s");
            Line($"Busiest core: CPU {core}, {load:0.00} %");
            Line();
            Part("Wake-up latency", m.Wake);
            Line($"  last {N(m.CurrentWake)}  P95 {N(m.RecentWake(0.95))}  P99 {N(m.RecentWake(0.99))}");
            Part("DPC", m.Dpc);
            Part("ISR", m.Isr);
            Part("Hard page faults", m.Faults);
            Line();
            Line("Drivers");
            foreach (DriverStats d in m.Modules.All.Where(d => d.Dpc.Count + d.Isr.Count > 0).OrderByDescending(d => Math.Max(d.Dpc.Highest, d.Isr.Highest)))
                Line($"  {d.Name,-28} DPC {d.Dpc.Count,8} max {N(d.Dpc.Highest),9}   ISR {d.Isr.Count,8} max {N(d.Isr.Highest),9}   total {N((d.Dpc.Own + d.Isr.Own) / 1000),9} ms   {d.Description}");
            Line();
            Line("CPUs");
            for (int i = 0; i < m.CpuDpc.Length; i++)
                Line($"  {i,3}  DPC {m.CpuDpc[i].Count,8} max {N(m.CpuDpc[i].Highest),9}   ISR {m.CpuIsr[i].Count,8} max {N(m.CpuIsr[i].Highest),9}");
        }
        return text.ToString();
    }
}
