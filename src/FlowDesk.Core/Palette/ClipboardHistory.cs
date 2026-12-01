using System.Text.RegularExpressions;

namespace FlowDesk.Core.Palette;

public sealed record ClipboardPrivacy(bool Excluded = false, uint? IncludeHistory = null, uint? UploadCloud = null, bool ReadFailed = false)
{
    public bool AllowsCapture(bool selfWrite) => !selfWrite && !ReadFailed && !Excluded && IncludeHistory != 0 && UploadCloud != 0;
}
public enum ClipboardContentKind { Text, Image, Files }
public sealed record ClipboardEntry(long Id, string Text, DateTimeOffset CapturedAt,
    bool Pinned = false, ClipboardContentKind Kind = ClipboardContentKind.Text, byte[]? Image = null, string[]? Files = null)
{
    public string Display => Kind switch { ClipboardContentKind.Image => "Image · " + (Image?.Length ?? 0).ToString("N0") + " bytes",
        ClipboardContentKind.Files => string.Join(", ", (Files ?? []).Select(System.IO.Path.GetFileName)), _ => Regex.Replace(Text.Trim(), @"\s+", " ") };
    public string Subtitle(DateTimeOffset now)
    {
        var age = now - CapturedAt;
        string time = age.TotalMinutes < 1 ? "Just now" : age.TotalHours < 1 ? $"{(int)age.TotalMinutes} min ago" : age.TotalDays < 1 ? $"{(int)age.TotalHours} hr ago" : $"{CountText.Format((int)age.TotalDays, "day")} ago";
        return (Pinned ? "Pinned · " : "") + $"{time} · " + (Kind == ClipboardContentKind.Text ? CountText.Format(Text.Length, "char") : Kind.ToString());
    }
}

/// <summary>UI-thread owned. Memory only unless the user explicitly enables encrypted persistence.</summary>
public sealed class ClipboardHistory
{
    public const int MaxItems = 50, MaxBytes = 100 * 1024, MaxImageBytes = 4 * 1024 * 1024, MaxTotalBytes = 16 * 1024 * 1024;
    private readonly List<ClipboardEntry> items = [];
    private long nextId;
    public bool Enabled { get; private set; }
    public void SetEnabled(bool enabled) { Enabled = enabled; if (!enabled) items.Clear(); }
    public void Clear() => items.RemoveAll(e => !e.Pinned);
    public bool TogglePin(long id)
    {
        int index = items.FindIndex(e => e.Id == id); if (index < 0) return false;
        items[index] = items[index] with { Pinned = !items[index].Pinned }; return true;
    }
    public void Delete(long id) => items.RemoveAll(e => e.Id == id);
    public ClipboardEntry[] Snapshot() => items.OrderByDescending(e => e.Pinned).Select(Clone).ToArray();
    public bool Capture(string? text, ClipboardPrivacy privacy, bool selfWrite, DateTimeOffset now)
    {
        if (!Enabled || !privacy.AllowsCapture(selfWrite) || string.IsNullOrWhiteSpace(text) || (long)text.Length * 2 > MaxBytes) return false;
        return Add(new(0, text, now));
    }
    public bool CaptureImage(byte[] data, ClipboardPrivacy privacy, bool selfWrite, DateTimeOffset now) =>
        Enabled && privacy.AllowsCapture(selfWrite) && data.Length is > 0 and <= MaxImageBytes && Add(new(0, "", now, Kind: ClipboardContentKind.Image, Image: data.ToArray()));
    public bool CaptureFiles(string[] paths, ClipboardPrivacy privacy, bool selfWrite, DateTimeOffset now) =>
        Enabled && privacy.AllowsCapture(selfWrite) && ValidFiles(paths) && Add(new(0, "", now, Kind: ClipboardContentKind.Files, Files: paths.ToArray()));
    private bool Add(ClipboardEntry entry)
    {
        var duplicate = items.FirstOrDefault(e => e.Kind == entry.Kind && (e.Kind switch {
            ClipboardContentKind.Text => e.Text == entry.Text,
            ClipboardContentKind.Image => (e.Image ?? []).AsSpan().SequenceEqual(entry.Image ?? []),
            _ => (e.Files ?? []).SequenceEqual(entry.Files ?? [], StringComparer.Ordinal) }));
        bool pinned = duplicate?.Pinned == true;
        long Size(ClipboardEntry e) => (long)e.Text.Length * 2 + (e.Image?.Length ?? 0) + (e.Files?.Sum(p => p.Length * 2L) ?? 0);
        if (items.Where(e => e.Pinned && e != duplicate).Sum(Size) + Size(entry) > MaxTotalBytes) return false;
        if (duplicate is not null) items.Remove(duplicate);
        while (items.Count >= MaxItems || items.Sum(Size) + Size(entry) > MaxTotalBytes)
        {
            int remove = items.FindLastIndex(e => !e.Pinned); if (remove < 0) return false;
            items.RemoveAt(remove);
        }
        items.Insert(0, entry with { Id = ++nextId, Pinned = pinned || entry.Pinned }); return true;
    }
    public void Restore(IEnumerable<ClipboardEntry> entries)
    {
        if (!Enabled) return;
        foreach (var entry in entries.Where(e => e is not null).Take(MaxItems).Reverse())
        {
            bool valid = entry.Kind switch {
                ClipboardContentKind.Text => !string.IsNullOrWhiteSpace(entry.Text) && (long)entry.Text.Length * 2 <= MaxBytes,
                ClipboardContentKind.Image => entry.Image is { Length: > 0 and <= MaxImageBytes },
                ClipboardContentKind.Files => ValidFiles(entry.Files), _ => false };
            if (valid) Add(Clone(entry));
        }
    }
    private static bool ValidFiles(string[]? paths) => paths is { Length: > 0 and <= 100 } && paths.Sum(p => (long)(p?.Length ?? MaxBytes)) * 2 <= MaxBytes &&
        paths.All(p => !string.IsNullOrWhiteSpace(p) && !p.Any(char.IsControl) && System.IO.Path.IsPathFullyQualified(p));
    private static ClipboardEntry Clone(ClipboardEntry e) => e with { Text = e.Text ?? "", Image = e.Image?.ToArray(), Files = e.Files?.ToArray() };
    public static bool Matches(ClipboardEntry entry, string query) => string.IsNullOrWhiteSpace(query) || CommandMatcher.Match(entry.Display, query, allowFuzzy: false).Score > 0;
}

public enum PaletteMode { Commands, Clipboard, Windows, Calculator, Web, Help, Files, Run, Bookmarks, Ai, Keys }
public static class ClipboardModeRules
{
    public static PaletteMode Resolve(PaletteMode requested, bool enabled) => enabled ? requested : PaletteMode.Commands;
    public static PaletteMode Backspace(PaletteMode current, string query) => current == PaletteMode.Clipboard && query.Length == 0 ? PaletteMode.Commands : current;
}
public static class ClipboardPasteRules
{
    public static bool CanPaste(uint capturedProcess, uint currentProcess, uint ownProcess, bool exists, bool elevatedOrUnknown, bool foreground, bool modifiersDown) =>
        exists && capturedProcess != 0 && capturedProcess != ownProcess && capturedProcess == currentProcess && !elevatedOrUnknown && foreground && !modifiersDown;
}
