using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ElevedLatency.Core;

namespace ElevedLatency.UI;

public sealed class CardItem(string title, string value, string unit, string line1, string line2, Brush color)
{
    public string Title => title;
    public string Value => value;
    public string Unit => unit;
    public string Line1 => line1;
    public string Line2 => line2;
    public Brush Color => color;
}

public sealed class RowItem(string name, string info, string a, string b, string c, string d, string e)
{
    public string Name => name;
    public string Info => info;
    public string A => a;
    public string B => b;
    public string C => c;
    public string D => d;
    public string E => e;
}

public sealed class TestItem(TestRecord test)
{
    public TestRecord Test => test;
    public string Date => test.Started.ToString("d MMM yyyy, HH:mm:ss");
    public string Info => $"{test.Window / 1e6:0.0} s  ·  {test.TotalLatency / 1000:N3} ms";
}

public partial class MainWindow : Window
{
    private const double SideWidth = 250;
    private static readonly Brush Idle = Make("#3B2F52"), Good = Make("#C493F0"), Warn = Make("#E0A030"), Bad = Make("#E5484D");
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly List<TestRecord> _tests = TestLibrary.Load(); // newest first
    private TraceSession? _session;
    private DateTime _started;
    private bool _running, _waiting, _filling;
    private int _tick, _limit;

    private static Brush Make(string c) { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(c)); b.Freeze(); return b; }

    public MainWindow(bool startNow = false)
    {
        InitializeComponent();
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);
        ShowSide(SystemParameters.WorkArea.Width >= 1000 + SideWidth);
        _timer.Tick += (_, _) => OnTimer();
        StateChanged += (_, _) => Root.Margin = new Thickness(WindowState == WindowState.Maximized ? 7 : 0);
        Closing += OnClosing;
        FillList(null);
        if (startNow)
        {
            Delays.Children.OfType<RadioButton>().First().IsChecked = true;
            Loaded += (_, _) => OnStartStop(this, new RoutedEventArgs());
        }
    }

    // ---- recording

    private async void OnStartStop(object sender, RoutedEventArgs e)
    {
        if (_waiting) { _waiting = StartButton.IsEnabled = false; return; } // Cancel during the countdown
        StartButton.IsEnabled = false;
        if (_running) await Finish(); else await Begin();
        StartButton.Content = _running ? "Stop" : "Start";
        StartButton.IsEnabled = true;
        Lengths.IsEnabled = Delays.IsEnabled = Side.IsEnabled = !_running;
    }

    private async Task Begin()
    {
        _limit = Seconds(Lengths);
        int delay = Seconds(Delays);
        Side.IsEnabled = Lengths.IsEnabled = Delays.IsEnabled = false;
        Tests.UnselectAll();
        if (delay > 0 && !await Countdown(delay)) { ShowAll(); return; }
        try
        {
            Chart.Clear();
            _started = DateTime.Now;
            _session = await Task.Run(() => new TraceSession());
            _running = true;
            _tick = 0;
            _timer.Start();
            ShowAll();
            ShowClock();
        }
        catch (Win32Exception error)
        {
            _session = null;
            ShowAll();
            ShowScore("Could not start", "–", error.NativeErrorCode == 5 ? "Administrator rights are needed" : error.Message);
        }
    }

    private static int Seconds(Panel choice) => choice.Children.OfType<RadioButton>().Where(r => r.IsChecked == true).Select(r => int.Parse((string)r.Tag)).FirstOrDefault();

    /// <summary>Lets the PC settle, so the click on Start is not part of the test.</summary>
    private async Task<bool> Countdown(int seconds)
    {
        _waiting = true;
        StartButton.Content = "Cancel";
        StartButton.IsEnabled = true;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (_waiting && clock.Elapsed.TotalSeconds < seconds)
        {
            ShowScore("Starting in", $"{Math.Ceiling(seconds - clock.Elapsed.TotalSeconds)} s", " ");
            await Task.Delay(50);
        }
        bool go = _waiting;
        _waiting = false;
        StartButton.IsEnabled = false;
        return go;
    }

    private async Task Finish()
    {
        _running = false;
        _timer.Stop();
        TraceSession finished = _session!;
        await Task.Run(finished.Dispose); // delivers the last events
        if (_session == finished) Keep(finished); // else the window was closed meanwhile and has saved it
    }

    private void Keep(TraceSession finished)
    {
        _session = null;
        TestRecord test;
        lock (finished.Meter.Gate) test = TestRecord.From(finished.Meter, _started, Chart.Points);
        if (test.Window <= 0) { ShowAll(); return; }
        string problem = "";
        try { TestLibrary.Save(test); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { problem = "Not saved: " + e.Message; }
        _tests.Insert(0, test);
        FillList(test);
        if (problem != "") LostText.Text = problem;
    }

    private void OnTimer()
    {
        if (_session is not { } s) return;
        TimelinePoint point;
        lock (s.Meter.Gate) point = s.Meter.TakeTick();
        Chart.Add(point);
        ShowClock();
        if (_running && _limit > 0 && s.Elapsed.TotalSeconds >= _limit) { OnStartStop(this, new RoutedEventArgs()); return; }
        if (++_tick % 4 != 0) return; // tables and cards once per second
        s.UpdateLost();
        ShowAll();
    }

    // ---- saved tests

    private void FillList(TestRecord? select)
    {
        _filling = true;
        TestItem[] items = _tests.Select(t => new TestItem(t)).ToArray();
        Tests.ItemsSource = items;
        Tests.SelectedItem = items.FirstOrDefault(i => i.Test == select);
        NoTests.Visibility = items.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        _filling = false;
        OnSelect(this, null);
    }

    private TestRecord[] Selected => Tests.SelectedItems.Cast<TestItem>().Select(i => i.Test).OrderBy(t => t.Started).ToArray();

    private void OnSelect(object sender, SelectionChangedEventArgs? e)
    {
        if (_filling || _running || _waiting) return;
        TestRecord[] tests = Selected;
        DeleteButton.IsEnabled = tests.Length > 0;
        DeleteButton.Content = tests.Length > 1 ? $"Delete {tests.Length} tests" : "Delete";
        SideHint.Text = tests.Length > 1 ? $"Comparing {tests.Length} tests" : "Click a test to see it, tick two or more to compare them.";
        Chart.Load(tests.Length > 0 ? tests[tests.Length - 1].Points : []);
        ShowAll();
    }

    private void OnListKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Delete && DeleteButton.IsEnabled) OnDelete(sender, e);
    }

    private void OnDelete(object sender, RoutedEventArgs e)
    {
        string problem = "";
        foreach (TestRecord test in Selected)
        {
            try { TestLibrary.Delete(test); _tests.Remove(test); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or OperationCanceledException) { problem = "Not deleted: " + error.Message; }
        }
        FillList(null);
        if (problem != "") SideHint.Text = problem;
    }

    private void ShowSide(bool open)
    {
        Side.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        MinWidth = open ? Math.Min(1000 + SideWidth, SystemParameters.WorkArea.Width) : 1000;
        SideButton.Content = open ? "Hide saved tests" : "Saved tests";
    }

    private void OnSide(object sender, RoutedEventArgs e) => ShowSide(Side.Visibility != Visibility.Visible);

    // ---- what is on screen: the running test, the selected one, or a comparison

    private static string N(double v) => v.ToString(v < 100 ? "0.0" : "0");
    private static Brush Level(double v, double warn, double bad, bool any) => !any ? Idle : v >= bad ? Bad : v >= warn ? Warn : Good;
    private void ShowScore(string label, string ms, string ns) => (ScoreLabel.Text, ScoreMs.Text, ScoreNs.Text) = (label, ms, ns);

    private void ShowClock()
    {
        if (_running && _session is { } s) ShowScore("Recording", $"{(int)s.Elapsed.TotalMinutes:00}:{s.Elapsed.Seconds:00}", _limit > 0 ? $"of {_limit} s" : " ");
    }

    private void ShowAll()
    {
        TestRecord[] selected = _running ? [] : Selected;
        bool compare = selected.Length > 1;
        CompareBox.Visibility = compare ? Visibility.Visible : Visibility.Collapsed;
        Details.Visibility = compare ? Visibility.Collapsed : Visibility.Visible;
        if (compare)
        {
            Compare.Show(selected);
            bool differ = selected.Max(t => t.Window) > selected.Min(t => t.Window) * 1.05;
            CompareHint.Text = "Each value is compared with the test on its left: ▼ lower, ▲ higher." + (differ ? " These tests have different lengths: totals and counts grow with time, so look at averages and CPU time." : "");
        }

        TestRecord? t = selected.LastOrDefault();
        double now = 0;
        if (_running && _session is { } s) lock (s.Meter.Gate) { t = TestRecord.From(s.Meter, _started, []); now = s.Meter.CurrentWake; }
        if (t == null)
        {
            PetalWake.Fill = PetalDpc1.Fill = PetalDpc2.Fill = PetalIsr1.Fill = PetalIsr2.Fill = PetalFault.Fill = Idle;
            Cards.ItemsSource = new[] { "Wake-up latency", "DPC", "ISR", "Hard page faults" }.Select(c => new CardItem(c, "–", "", "No data yet", " ", Idle)).ToArray();
            if (!_waiting) ShowScore("Total latency", "– ms", "– ns");
            LostText.Text = " ";
            (LoadText.Text, LoadParts.Text, LoadChange.Text) = ("–", " ", " ");
            ShowRows(null);
            return;
        }
        Brush wake = Level(t.Wake.Highest, 1000, 2000, t.Wake.Count > 0), dpc = Level(t.Dpc.Highest, 1000, 2000, t.Dpc.Count > 0);
        Brush isr = Level(t.Isr.Highest, 500, 1000, t.Isr.Count > 0), fault = t.Faults.Count > 0 && t.Faults.Highest >= 5000 ? Warn : t.Wake.Count > 0 ? Good : Idle;
        PetalWake.Fill = wake;
        PetalDpc1.Fill = PetalDpc2.Fill = dpc;
        PetalIsr1.Fill = PetalIsr2.Fill = isr;
        PetalFault.Fill = fault;
        Cards.ItemsSource = new[]
        {
            new CardItem("Wake-up latency", N(t.Wake.Highest), " µs max", (_running ? $"now {N(now)}  ·  " : "") + $"avg {N(t.Wake.Average)}", $"P95 {N(t.WakeP95)}  ·  P99 {N(t.WakeP99)}", wake),
            new CardItem("DPC", N(t.Dpc.Highest), " µs max", t.Dpc.Owner, $"{t.Dpc.Count:N0} calls  ·  avg {N(t.Dpc.Average)}", dpc),
            new CardItem("ISR", N(t.Isr.Highest), " µs max", t.Isr.Owner, $"{t.Isr.Count:N0} calls  ·  avg {N(t.Isr.Average)}", isr),
            new CardItem("Hard page faults", t.Faults.Count.ToString("N0"), "", $"longest {N(t.Faults.Highest)} µs", t.Faults.Owner, fault)
        };
        if (!_running) ShowScore($"Total latency in {t.Window / 1e6:0.0} s", $"{t.TotalLatency / 1000:N3} ms", $"{t.TotalLatency * 1000:N0} ns"); // only when the recording is over
        LostText.Text = t.Lost > 0 ? $"{t.Lost:N0} events lost: values may be incomplete" : " ";
        Source busiest = t.Cores.OrderByDescending(c => c.Total).First();
        LoadText.Text = $"{t.DriverLoad:0.000} %";
        LoadParts.Text = $"DPC {t.Load(t.Dpc.Total):0.000}  ·  ISR {t.Load(t.Isr.Total):0.000}  ·  most on {busiest.Name} ({t.Load(busiest.Total):0.00})";
        LoadChange.Text = _tests.FirstOrDefault(p => p.Started < t.Started) is { } last ? $"{t.DriverLoad - last.DriverLoad:+0.000;-0.000;0.000} vs previous  ·  DPC max {t.Dpc.Highest - last.Dpc.Highest:+0;-0;0} µs" : " ";
        ShowRows(t);
    }

    private void ShowRows(TestRecord? t)
    {
        bool processes = TabProcesses.IsChecked == true, cores = TabCores.IsChecked == true;
        string[] head = processes ? ["Process", "Faults", "Longest µs", "Average µs", "Total ms", ""] : [cores ? "Core" : "Driver", "DPC count", "DPC max µs", "ISR count", "ISR max µs", "Total ms"];
        (Head0.Text, HeadA.Text, HeadB.Text, HeadC.Text, HeadD.Text, HeadE.Text) = (head[0], head[1], head[2], head[3], head[4], head[5]);
        RowItem Row(Source r) => r.Faults is { } f ? new(r.Name, r.Info, f.Count.ToString("N0"), N(f.Highest), N(f.Average), (f.Total / 1000).ToString("0.00"), "")
            : new(r.Name, r.Info, r.Dpc!.Count.ToString("N0"), N(r.Dpc.Highest), r.Isr!.Count.ToString("N0"), N(r.Isr.Highest), (r.Total / 1000).ToString("0.00"));
        RowItem[] rows = t == null ? [] : (processes ? t.Processes : cores ? t.Cores : t.Drivers).Select(Row).ToArray();
        Rows.ItemsSource = rows;
        Empty.Text = rows.Length > 0 ? "" : t == null ? "No data yet" : processes ? "No hard page faults so far." : "Waiting for events…";
    }

    private void OnTab(object sender, RoutedEventArgs e) { if (IsInitialized) ShowAll(); }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        _waiting = false;
        _timer.Stop();
        if (_session is not { } s) return;
        _running = false;
        s.Dispose();
        Keep(s); // a test closed halfway is saved too
    }

    private void OnMinimize(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void OnMaximize(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
