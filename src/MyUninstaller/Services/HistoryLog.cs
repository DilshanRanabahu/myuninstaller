using System.IO;
using System.Text.Json;

namespace MyUninstaller.Services;

public sealed record HistoryEntry
{
    public DateTime Date { get; init; }
    public string Name { get; init; } = "";
    public string Publisher { get; init; } = "";
    public string Version { get; init; } = "";
    public bool IsStoreApp { get; init; }
    public bool Forced { get; init; }
    public UninstallOutcome Outcome { get; init; }
    public long FreedBytes { get; init; }
    public int LeftoversRemoved { get; init; }
}

/// <summary>One JSON object per line in history.jsonl, newest last.</summary>
public static class HistoryLog
{
    private static readonly object Gate = new();
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = false };

    private static string FilePath => Path.Combine(AppData.Ensure(""), "history.jsonl");

    public static void Append(IEnumerable<HistoryEntry> entries)
    {
        var lines = entries.Select(e => JsonSerializer.Serialize(e, Options)).ToList();
        if (lines.Count == 0) return;
        lock (Gate)
        {
            try { File.AppendAllLines(FilePath, lines); }
            catch (IOException) { /* history is best effort, never block an uninstall */ }
        }
    }

    public static List<HistoryEntry> Read()
    {
        lock (Gate)
        {
            if (!File.Exists(FilePath)) return [];
            var list = new List<HistoryEntry>();
            foreach (var line in File.ReadLines(FilePath))
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                try
                {
                    if (JsonSerializer.Deserialize<HistoryEntry>(line, Options) is { } e) list.Add(e);
                }
                catch (JsonException) { /* skip a damaged line */ }
            }
            list.Reverse();
            return list;
        }
    }

    public static void Clear()
    {
        lock (Gate)
        {
            try { File.Delete(FilePath); } catch (IOException) { }
        }
    }
}
