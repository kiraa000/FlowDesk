using FlowDesk.App.Services;
using FlowDesk.Core.Palette;
using Microsoft.UI.Xaml;

namespace FlowDesk.App.Views;

internal sealed partial class CommandPaletteWindow
{
    public Func<(IAiAnswerProvider? Provider, string Model)>? FileFindProvider { get; set; }
    public Func<AiFileFilter, CancellationToken, Task<AiFileFindResult>>? FindLocalFiles { get; set; }
    private CancellationTokenSource? aiFindRequest;
    private IReadOnlyList<CommandMatch>? aiFindResults;
    private string aiFindText = "", aiFindDescription = "";
    private PaletteMode aiFindMode;

    public Task PreviewAiFindAsync(string words)
    {
        if (!IsOpen) return Task.CompletedTask;
        ClearAiFind();
        var configuration = FileFindProvider?.Invoke() ?? (null, "");
        bool valid = AiFileFinder.ValidWords(words);
        string status = !valid ? "Enter a file request up to 2,000 characters, on one line." : configuration.Item1 is null
            ? "Add an AI key in Settings to find files." : "Only these words and today's date will be sent. No file names or results are shared.";
        long version = 0;
        DateOnly today = DateOnly.FromDateTime(DateTime.Now);
        string body = words + "\n\nToday: " + today.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) +
            (configuration.Item1 is null ? "" : " · Model " + configuration.Item2);
        version = ShowContentPreview(new("Find files with AI", status, body,
            valid && configuration.Item1 is not null ? "Enter · Find files   Esc · Cancel" : "Esc · Close",
            valid && configuration.Item1 is { } provider ? () => RunAiFindAsync(provider, words, today, version) : null));
        return Task.CompletedTask;
    }
    private async Task RunAiFindAsync(IAiAnswerProvider provider, string words, DateOnly today, long version)
    {
        if (!IsContentPreview(version) || aiFindRequest is not null) return;
        var request = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        aiFindRequest = request;
        var token = request.Token;
        try
        {
            UpdateContentPreview(version, new("Find files with AI", "Reading the file request…", words, "Esc · Cancel", null));
            var filter = await AiFileFinder.PlanAsync(provider, words, today, token);
            if (token.IsCancellationRequested || !IsContentPreview(version)) return;
            if (filter is null)
            {
                UpdateContentPreview(version, new("Find files with AI", "The provider returned an invalid filter. Nothing was searched.", words, "Esc · Close", null));
                return;
            }
            string description = AiFileFinder.Describe(filter);
            UpdateContentPreview(version, new("Find files with AI", filter.ContentTerms.Count > 0 ? "Searching locally… Reading files can take up to 20 seconds." : "Searching locally…", description, "Esc · Cancel", null));
            if (FindLocalFiles is not { } find) throw new InvalidOperationException();
            var result = await find(filter, token);
            if (token.IsCancellationRequested || !IsContentPreview(version)) return;
            var matches = result.Matches;
            if (!result.TextSearched) description += " · names only: searching file text needs Windows Search";
            if (result.Note is { Length: > 0 } note) description += " · " + note;
            ClearContentPreview(notifyClosed: true);
            answer.Close();
            SearchBox.IsReadOnly = false;
            aiFindResults = matches;
            aiFindText = SearchBox.Text;
            aiFindMode = Mode;
            aiFindDescription = description;
            RenderAnswer();
            RefreshResults();
            SearchBox.Focus(FocusState.Programmatic);
        }
        catch (OperationCanceledException)
        {
            if (IsContentPreview(version)) UpdateContentPreview(version, new("Find files with AI", "File search cancelled or timed out. Try again.", "", "Esc · Close", null));
        }
        catch (Exception)
        {
            // Static errors only: never log provider text, user words, query expressions or file paths.
            if (IsContentPreview(version)) UpdateContentPreview(version, new("Find files with AI", "File search is unavailable. Enable Files and check Everything or Windows Search.", "", "Esc · Close", null));
        }
        finally
        {
            if (ReferenceEquals(aiFindRequest, request)) aiFindRequest = null;
            request.Dispose();
        }
    }
    private void CancelAiFindRequest()
    {
        var previous = aiFindRequest;
        aiFindRequest = null;
        previous?.Cancel();
    }
    private void ClearAiFind()
    {
        CancelAiFindRequest();
        aiFindResults = null; aiFindText = ""; aiFindDescription = "";
    }
    private bool HasAiFindResults(string text, PaletteMode mode) => aiFindResults is not null && text == aiFindText && mode == aiFindMode;
}
