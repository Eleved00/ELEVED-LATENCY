using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using Microsoft.VisualBasic.FileIO;

namespace ElevedLatency.Core;

/// <summary>Saved tests: one JSON file each in Documents\ELEVED LATENCY.</summary>
public static class TestLibrary
{
    public static string Folder { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "ELEVED LATENCY");
    private static readonly DataContractJsonSerializer Json = new(typeof(TestRecord));

    /// <summary>Newest first. A file that is not a test is left alone.</summary>
    public static List<TestRecord> Load()
    {
        var tests = new List<TestRecord>();
        if (!Directory.Exists(Folder)) return tests;
        foreach (string file in Directory.GetFiles(Folder, "*.json"))
        {
            try
            {
                using FileStream stream = File.OpenRead(file);
                if (Json.ReadObject(stream) is not TestRecord { Wake: not null, Dpc: not null, Isr: not null, Faults: not null, Drivers: not null, Processes: not null, Cores: not null, Points: not null, Window: > 0 } test) continue;
                test.File = file;
                tests.Add(test);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or SerializationException or FormatException) { }
        }
        return tests.OrderByDescending(t => t.Started).ToList();
    }

    public static void Save(TestRecord test)
    {
        Directory.CreateDirectory(Folder);
        string file = Path.Combine(Folder, test.Started.ToString("yyyy-MM-dd HH-mm-ss") + ".json");
        using (FileStream stream = File.Create(file + ".tmp")) Json.WriteObject(stream, test);
        if (File.Exists(file)) File.Delete(file);
        File.Move(file + ".tmp", file);
        test.File = file;
    }

    /// <summary>Moves the file to the Recycle Bin.</summary>
    public static void Delete(TestRecord test)
    {
        if (test.File != null && File.Exists(test.File)) FileSystem.DeleteFile(test.File, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
    }
}
