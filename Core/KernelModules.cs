using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace ElevedLatency.Core;

public sealed class DriverStats(string name, string path)
{
    public string Name { get; } = name;
    public string Path { get; } = path;
    public Series Isr { get; } = new();
    public Series Dpc { get; } = new();

    /// <summary>File description, read only when a driver is shown.</summary>
    public string Description => _description ??= ReadDescription();
    private string? _description;

    private string ReadDescription()
    {
        try { return File.Exists(Path) ? FileVersionInfo.GetVersionInfo(Path).FileDescription ?? "" : ""; }
        catch (IOException) { return ""; }
    }
}

/// <summary>Turns the address of a kernel routine into the driver that owns it.</summary>
public sealed unsafe class KernelModules
{
    private readonly Dictionary<string, DriverStats> _byName = new(StringComparer.OrdinalIgnoreCase);
    private readonly DriverStats _unknown = new("Unknown", "");
    private ulong[] _start = [];
    private ulong[] _end = [];
    private DriverStats[] _owner = [];
    private int _lastRefresh;

    public KernelModules() => Refresh();
    public int Count => _start.Length;
    public IEnumerable<DriverStats> All => _byName.Values.Append(_unknown);

    public DriverStats Find(ulong address)
    {
        if (Lookup(address) is { } known) return known;
        // A driver loaded after the start: read the list again, at most once per second.
        if (unchecked(Environment.TickCount - _lastRefresh) > 1000) { Refresh(); return Lookup(address) ?? _unknown; }
        return _unknown;
    }

    private DriverStats? Lookup(ulong address)
    {
        int i = Array.BinarySearch(_start, address);
        if (i < 0) i = ~i - 1;
        return i >= 0 && address < _end[i] ? _owner[i] : null;
    }

    private void Refresh()
    {
        const int moduleInformation = 11, entry = 296;
        _lastRefresh = Environment.TickCount;
        byte[] buffer = new byte[1 << 18];
        int status;
        while (true)
        {
            int needed;
            fixed (byte* p = buffer) status = Native.NtQuerySystemInformation(moduleInformation, p, buffer.Length, out needed);
            if (status != unchecked((int)0xC0000004)) break;
            buffer = new byte[Math.Max(needed, buffer.Length) + 65536];
        }
        if (status != 0) return;

        string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var found = new List<(ulong Start, ulong End, DriverStats Owner)>();
        fixed (byte* p = buffer)
        {
            int count = *(int*)p;
            for (int i = 0; i < count; i++)
            {
                byte* m = p + 8 + (long)i * entry;
                ulong start = *(ulong*)(m + 16);
                if (start == 0) continue;
                string path = Marshal.PtrToStringAnsi((nint)(m + 40)) ?? "";
                if (path.StartsWith(@"\SystemRoot\", StringComparison.OrdinalIgnoreCase)) path = windows + path.Substring(11);
                else if (path.StartsWith(@"\??\", StringComparison.Ordinal)) path = path.Substring(4);
                string name = path.Substring(path.LastIndexOf('\\') + 1);
                if (!_byName.TryGetValue(name, out DriverStats? owner)) _byName[name] = owner = new DriverStats(name, path);
                found.Add((start, start + *(uint*)(m + 24), owner));
            }
        }
        found.Sort((a, b) => a.Start.CompareTo(b.Start));
        _start = found.Select(f => f.Start).ToArray();
        _end = found.Select(f => f.End).ToArray();
        _owner = found.Select(f => f.Owner).ToArray();
    }
}
