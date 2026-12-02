using System.Text.RegularExpressions;

namespace FlowDesk.Core.Palette;

public sealed record AiConversationTurn(string Question, string Answer, string[] AttachmentNames, string? DisplayQuestion = null)
{
    public string ShownQuestion => string.IsNullOrEmpty(DisplayQuestion) ? Question : DisplayQuestion;
    public AiTurn ToTurn() => new(Question, Answer, AttachmentNote: string.Join("\n", AttachmentNames.Select(n => $"[attachment: {AiAttachments.FileName(n)} was attached earlier]")), DisplayQuestion: DisplayQuestion);
    public static AiConversationTurn FromTurn(AiTurn turn) => new(turn.Question, turn.Answer,
        turn.AttachmentNote.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(n =>
        {
            int start = n.IndexOf(": ", StringComparison.Ordinal);
            const string suffix = " was attached earlier]";
            return AiAttachments.FileName(start >= 0 && n.EndsWith(suffix, StringComparison.Ordinal) ? n[(start + 2)..^suffix.Length] : n);
        }).Take(AiAttachments.MaxCount).ToArray(), turn.DisplayQuestion);
}
public sealed record AiConversation(Guid Id, DateTimeOffset UpdatedAt, string Provider, string Model, AiConversationTurn[] Turns)
{
    public string Title
    {
        get
        {
            string title = Regex.Replace(Turns.FirstOrDefault()?.ShownQuestion ?? "Conversation", @"\s+", " ").Trim();
            return title.Length <= 80 ? title : title[..79] + "…";
        }
    }
    public bool Matches(string query) => string.IsNullOrWhiteSpace(query) || Turns.Any(t =>
        t.Question.Contains(query.Trim(), StringComparison.OrdinalIgnoreCase) || t.ShownQuestion.Contains(query.Trim(), StringComparison.OrdinalIgnoreCase) ||
        t.Answer.Contains(query.Trim(), StringComparison.OrdinalIgnoreCase) ||
        t.AttachmentNames.Any(n => n.Contains(query.Trim(), StringComparison.OrdinalIgnoreCase)));
    public string Markdown() => string.Join("\n\n", Turns.Select(t => "## You\n\n" + t.ShownQuestion +
        (t.AttachmentNames.Length == 0 ? "" : "\n\nAttachments: " + string.Join(", ", t.AttachmentNames)) + "\n\n## Assistant\n\n" + t.Answer));
    public string Age(DateTimeOffset now)
    {
        var age = now - UpdatedAt;
        return age.TotalMinutes < 1 ? "Just now" : age.TotalHours < 1 ? $"{(int)age.TotalMinutes} min ago" : age.TotalDays < 1 ? $"{(int)age.TotalHours} hr ago" : $"{Math.Max(1, (int)age.TotalDays)} days ago";
    }
}
