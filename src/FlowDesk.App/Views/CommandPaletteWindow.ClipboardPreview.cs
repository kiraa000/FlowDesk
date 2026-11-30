using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using FlowDesk.Core;
using FlowDesk.Core.Palette;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage.Streams;

namespace FlowDesk.App.Views;

internal sealed partial class CommandPaletteWindow
{
    // A local clipboard preview is not an AI answer, so Ask again and browser chat must stay hidden.
    private bool localContentPreview;

    /// <summary>Shows a clipboard image or the full file list in the existing answer pane. The bytes or
    /// paths never leave the palette window: no network, filesystem, icon extraction or launch.</summary>
    public async Task ShowClipboardPreviewAsync(ClipboardEntry entry)
    {
        if (!IsOpen || entry is null) return;
        // A content preview owns the pane and would otherwise hide this local preview.
        if (contentPreview is not null) ClearContentPreview(notifyClosed: true);
        answer.Close();
        threadProvider = null;
        localContentPreview = true;
        answerFocusVersion++;
        ClosePreview?.Invoke(); CancelConfirmation(); CloseActions(); query?.Cancel(); generation++;
        long version = answerFocusVersion, queryGeneration = generation;
        switch (entry.Kind)
        {
            case ClipboardContentKind.Image:
                await ShowClipboardImagePreviewAsync(entry, version, queryGeneration);
                break;
            case ClipboardContentKind.Files:
                await ShowClipboardFilesPreviewAsync(entry);
                break;
            default:
                await answer.AskAsync(new ClipboardPreviewProvider("There is no preview for this item. Paste it to use it."), "Clipboard preview");
                break;
        }
    }

    private async Task ShowClipboardImagePreviewAsync(ClipboardEntry entry, long version, long queryGeneration)
    {
        byte[]? dib = entry.Image;
        byte[]? bitmap = dib is { Length: > 0 } ? ClipboardImageRules.ToBitmap(dib) : null;
        if (dib is null || bitmap is null)
        {
            await answer.AskAsync(new ClipboardPreviewProvider(
                "This clipboard image uses an unsupported format. Paste it into an app to view it."), "Clipboard image");
            return;
        }
        (int width, int height) = ClipboardImageSize(bitmap);
        await answer.AskAsync(new ClipboardPreviewProvider($"{width:N0} × {height:N0} · {dib.Length:N0} bytes"), "Clipboard image");
        if (!ClipboardPreviewIsCurrent(version, queryGeneration)) return;
        try
        {
            BitmapImage source = await DecodeClipboardBitmapAsync(bitmap);
            if (!ClipboardPreviewIsCurrent(version, queryGeneration)) return;
            var image = new Image
            {
                Source = source, Stretch = Stretch.Uniform, MaxWidth = 480, MaxHeight = 240,
                HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0)
            };
            AutomationProperties.SetName(image, $"Clipboard image, {width:N0} by {height:N0} pixels");
            var paragraph = new Paragraph();
            paragraph.Inlines.Add(new InlineUIContainer { Child = image });
            AnswerBody.Blocks.Add(paragraph);
            ResizeForAnswer();
        }
        catch (Exception)
        {
            if (!ClipboardPreviewIsCurrent(version, queryGeneration)) return;
            var error = new Paragraph();
            error.Inlines.Add(new Run { Text = "The image could not be decoded. Paste it into an app to view it." });
            AnswerBody.Blocks.Add(error);
            ResizeForAnswer();
        }
    }

    private async Task ShowClipboardFilesPreviewAsync(ClipboardEntry entry)
    {
        string[] files = entry.Files ?? [];
        string text = files.Length == 0
            ? "This clipboard item has no file paths to show."
            : CountText.Format(files.Length, "file") + "\n\n" + string.Join('\n', files);
        await answer.AskAsync(new ClipboardPreviewProvider(text), "Clipboard files");
    }

    /// <summary>A newer answer, Escape or a hidden palette invalidates the pending image render.</summary>
    private bool ClipboardPreviewIsCurrent(long version, long queryGeneration) =>
        IsOpen && answerFocusVersion == version && generation == queryGeneration && answer.Visible &&
        answer.Status != "Cancelled";

    private static async Task<BitmapImage> DecodeClipboardBitmapAsync(byte[] bitmap)
    {
        using var stream = new InMemoryRandomAccessStream();
        using (var writer = new DataWriter(stream.GetOutputStreamAt(0)))
        {
            writer.WriteBytes(bitmap);
            await writer.StoreAsync();
            writer.DetachStream(); // keep the stream alive until BitmapImage has read it
        }
        stream.Seek(0);
        var source = new BitmapImage();
        await source.SetSourceAsync(stream);
        return source;
    }

    private static (int Width, int Height) ClipboardImageSize(byte[] bitmap)
    {
        int width = Math.Abs(BinaryPrimitives.ReadInt32LittleEndian(bitmap.AsSpan(18, 4)));
        int height = Math.Abs(BinaryPrimitives.ReadInt32LittleEndian(bitmap.AsSpan(22, 4)));
        return (width, height);
    }

    /// <summary>Local text-only answer source; it never performs I/O.</summary>
    private sealed class ClipboardPreviewProvider(string text) : IAiAnswerProvider
    {
        public async IAsyncEnumerable<AiChunk> StreamAsync(string question, [EnumeratorCancellation] CancellationToken token)
        {
            await Task.Yield();
            token.ThrowIfCancellationRequested();
            if (text.Length > 0) yield return new AiChunk(text);
        }
    }
}
