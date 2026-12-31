using System.Globalization;
using System.IO;
using System.Windows;
using ElevedLatency.Core;

namespace ElevedLatency;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        // --probe <seconds> <file>: measure without a window and write the report
        if (args.Length == 3 && args[0] == "--probe" && int.TryParse(args[1], out int seconds))
        {
            try
            {
                using var session = new TraceSession();
                Thread.Sleep(Math.Max(1, seconds) * 1000);
                session.Dispose();
                File.WriteAllText(args[2], Report.Build(session.Meter, session.Elapsed));
                return 0;
            }
            catch (Exception e) { File.WriteAllText(args[2], e.ToString()); return 1; }
        }
        // --follow <file>: measure exactly while another kernel trace runs, to compare the two results
        if (args.Length == 2 && args[0] == "--follow")
        {
            try
            {
                DateTime limit = DateTime.UtcNow.AddMinutes(9);
                while (!TraceSession.OtherTraceRunning())
                {
                    if (DateTime.UtcNow > limit) { File.WriteAllText(args[1], "No other trace was started."); return 2; }
                    Thread.Sleep(10);
                }
                using var session = new TraceSession();
                while (TraceSession.OtherTraceRunning() && DateTime.UtcNow < limit) Thread.Sleep(10);
                session.Dispose();
                File.WriteAllText(args[1], Report.Build(session.Meter, session.Elapsed));
                return 0;
            }
            catch (Exception e) { File.WriteAllText(args[1], e.ToString()); return 1; }
        }
        using var single = new Mutex(true, "ElevedLatency.SingleInstance", out bool first);
        if (!first) return 0;
        var app = new Application();
        foreach (string part in new[] { "Theme", "Logo" })
            app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri($"/ElevedLatency;component/UI/{part}.xaml", UriKind.Relative) });
        return app.Run(new UI.MainWindow(startNow: args.Contains("--start"))); // --start: begin measuring at once
    }
}
