using System.Text;

namespace FlowDesk.Core.Palette;

/// <summary>
/// Optional agent instruction file: one Markdown file, agent.md in the FlowDesk data folder, used with
/// every AI provider. It goes first in the system prompt of ordinary answers and chats, so the prompt prefix stays
/// byte-identical between requests and the provider's prompt cache keeps matching. Editing the file
/// changes the agent on the next new chat; no rebuild or restart is needed.
/// </summary>
public static class AiAgentInstructions
{
    public const string FileName = "agent.md";
    /// <summary>The file should stay near 1,000 characters; anything past this hard cap is cut.</summary>
    public const int MaxChars = 4000;
    private const int MaxBytes = 64 * 1024;

    public static string FilePath(string dataFolder) => Path.Combine(dataFolder, FileName);

    /// <summary>The file's text, normalized so the same file always gives the same bytes; "" when missing or unreadable.</summary>
    public static string Read(string dataFolder)
    {
        try
        {
            var info = new FileInfo(FilePath(dataFolder));
            if (!info.Exists) return "";
            using var stream = info.Open(FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var buffer = new byte[MaxBytes];
            int count = 0, read;
            while (count < buffer.Length && (read = stream.Read(buffer, count, buffer.Length - count)) > 0) count += read;
            return Normalize(new UTF8Encoding(false).GetString(buffer, 0, count));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException or NotSupportedException)
        {
            return "";
        }
    }

    public static string Normalize(string text)
    {
        var value = text.TrimStart('﻿').Replace("\r\n", "\n").Replace('\r', '\n');
        var clean = new StringBuilder(value.Length);
        foreach (char c in value)
            if (c == '\n' || c == '\t' || !char.IsControl(c)) clean.Append(c);
        value = clean.ToString().Trim();
        if (value.Length > MaxChars)
        {
            int cut = MaxChars;
            if (char.IsHighSurrogate(value[cut - 1])) cut--;
            value = value[..cut].TrimEnd();
        }
        return value;
    }

    /// <summary>The agent's instructions first, then FlowDesk's own prompt. Without instructions the prompt is unchanged.</summary>
    public static string Compose(string instructions, string systemPrompt) =>
        string.IsNullOrEmpty(instructions) ? systemPrompt : instructions + "\n\n" + systemPrompt;
}

/// <summary>One chat's copy of the agent instructions: read once on first use, then reused for every follow-up.</summary>
public sealed class AiAgentInstructionSnapshot(Func<string> load)
{
    private readonly Lazy<string> value = new(() =>
    {
        try { return load() ?? ""; } catch (Exception) { return ""; }
    }, LazyThreadSafetyMode.ExecutionAndPublication);
    public string Value => value.Value;
    public static AiAgentInstructionSnapshot ForFile(string dataFolder) =>
        new(() => AiAgentInstructions.Read(dataFolder));
}
