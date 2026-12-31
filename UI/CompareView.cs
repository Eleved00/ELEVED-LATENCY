using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ElevedLatency.Core;

namespace ElevedLatency.UI;

/// <summary>Saved tests side by side, oldest first. Every value shows how it moved from the test on its left. Titles and names stay in place while the values scroll.</summary>
public sealed class CompareView : Grid
{
    private const double NameWidth = 210, TestWidth = 200, RowHeight = 28;
    private static readonly Brush Lower = Frozen("#6BD69A"), Higher = Frozen("#FF7A7F"), Same = Frozen("#8F86A4"), Value = Frozen("#F3EEFB"), Line = Frozen("#1FD6BEFF"), Lilac = Frozen("#CEA2EC");
    private readonly ScrollViewer _titles = Viewer(), _names = Viewer(), _values = Viewer();

    private static Brush Frozen(string c) { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(c)); b.Freeze(); return b; }
    private static ScrollViewer Viewer() => new() { Focusable = false, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden };

    public CompareView()
    {
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(NameWidth) });
        ColumnDefinitions.Add(new ColumnDefinition());
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition());
        _values.HorizontalScrollBarVisibility = _values.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        _values.Resources[SystemColors.ControlBrushKey] = Brushes.Transparent; // the corner between the two scroll bars
        SetColumn(_titles, 1);
        SetRow(_names, 1);
        SetColumn(_values, 1);
        SetRow(_values, 1);
        foreach (ScrollViewer v in new[] { _titles, _names, _values }) Children.Add(v);
        _values.ScrollChanged += (_, _) => { _titles.ScrollToHorizontalOffset(_values.HorizontalOffset); _names.ScrollToVerticalOffset(_values.VerticalOffset); };
        _names.PreviewMouseWheel += (_, e) => { _values.ScrollToVerticalOffset(_values.VerticalOffset - e.Delta / 2.0); e.Handled = true; };
    }

    public void Show(IReadOnlyList<TestRecord> tests)
    {
        var titles = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 8, 6) }; // 8: the scroll bar below
        foreach (TestRecord t in tests)
        {
            var title = new StackPanel { Width = TestWidth };
            title.Children.Add(Text(t.Started.ToString("d MMM yyyy, HH:mm:ss"), Value, true));
            title.Children.Add(Text($"{t.Window / 1e6:0.0} s", Same, false));
            titles.Children.Add(title);
        }
        _titles.Content = titles;

        var names = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
        var values = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left };
        _names.Content = names;
        _values.Content = values;

        void Group(string title)
        {
            names.Children.Add(Row(new TextBlock { Text = title, Foreground = Lilac, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(6, 0, 0, 5), TextTrimming = TextTrimming.CharacterEllipsis }, NameWidth, 36));
            values.Children.Add(Row(new Border(), TestWidth * tests.Count, 36));
        }
        void Add(string name, Func<TestRecord, double?> read, string format, string unit = "")
        {
            names.Children.Add(Row(new TextBlock { Text = name, Foreground = Value, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 8, 0), TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = name }, NameWidth, RowHeight));
            var cells = new StackPanel { Orientation = Orientation.Horizontal };
            double? before = null;
            for (int i = 0; i < tests.Count; i++)
            {
                double? now = read(tests[i]);
                var cell = new DockPanel { Width = TestWidth, LastChildFill = false };
                cell.Children.Add(Text(now is { } v ? v.ToString(format) + unit : "–", now != null ? Value : Same, false));
                if (i > 0 && now is { } b && before is { } a) cell.Children.Add(Change(a, b));
                cells.Children.Add(cell);
                before = now;
            }
            values.Children.Add(Row(cells, TestWidth * tests.Count, RowHeight));
        }
        void Kind(string title, Func<TestRecord, Figures> of, string? count, string longest)
        {
            Group(title);
            Add(longest, t => of(t).Highest, "0.0", " µs");
            Add("Average", t => of(t).Average, "0.00", " µs");
            Add("Total", t => of(t).Total / 1000, "0.000", " ms");
            if (count != null) Add(count, t => of(t).Count, "N0");
        }

        Group("Whole recording");
        Add("Total latency, ms", t => t.TotalLatency / 1000, "N3");
        Add("Total latency, ns", t => t.TotalLatency * 1000, "N0");
        Add("CPU time taken by drivers", t => t.DriverLoad, "0.000", " %");
        Add("of which DPC", t => t.Load(t.Dpc.Total), "0.000", " %");
        Add("of which ISR", t => t.Load(t.Isr.Total), "0.000", " %");
        Kind("Wake-up latency", t => t.Wake, null, "Highest");
        Add("P95", t => t.WakeP95, "0.0", " µs");
        Add("P99", t => t.WakeP99, "0.0", " µs");
        Kind("DPC", t => t.Dpc, "Calls", "Highest");
        Kind("ISR", t => t.Isr, "Calls", "Highest");
        Kind("Hard page faults", t => t.Faults, "Faults", "Longest");

        var perTest = tests.ToDictionary(t => t, t => t.Drivers.GroupBy(d => d.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase));
        string[] drivers = tests.SelectMany(t => t.Drivers).GroupBy(d => d.Name, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Max(d => d.Highest)).Select(g => g.Key).ToArray();
        Source? Of(TestRecord t, string name) => perTest[t].TryGetValue(name, out Source? d) ? d : null;
        Group("Drivers, highest DPC or ISR");
        foreach (string name in drivers) Add(name, t => Of(t, name)?.Highest, "0.0", " µs");
        Group("Drivers, total time");
        foreach (string name in drivers) Add(name, t => Of(t, name)?.Total / 1000, "0.00", " ms");
        _values.ScrollToHome();
        _values.ScrollToLeftEnd();
    }

    private static TextBlock Text(string text, Brush color, bool bold) => new() { Text = text, Foreground = color, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center, FontSize = 12.5 };

    private static Border Row(UIElement content, double width, double height) => new() { Child = content, Width = width, Height = height, BorderBrush = Line, BorderThickness = new Thickness(0, 0, 0, 1), HorizontalAlignment = HorizontalAlignment.Left };

    /// <summary>For every value here lower is better: green went down, red went up.</summary>
    private static TextBlock Change(double before, double now)
    {
        double percent = before != 0 ? (now - before) * 100 / Math.Abs(before) : 0;
        bool same = before != 0 ? Math.Abs(percent) < 0.05 : now == 0;
        TextBlock t = Text(same ? "=" : (now > before ? "▲ " : "▼ ") + (before != 0 ? Math.Abs(percent).ToString(Math.Abs(percent) < 1000 ? "0.0" : "N0") + "%" : ""), same ? Same : now > before ? Higher : Lower, true);
        t.Margin = new Thickness(10, 0, 0, 0);
        t.FontSize = 11.5;
        return t;
    }
}
