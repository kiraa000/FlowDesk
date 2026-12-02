using FlowDesk.Core.Palette;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Markup;
using Windows.System;

namespace FlowDesk.App.Views;

internal sealed partial class CommandPaletteWindow
{
    private AiTurn[] renderedTurns = [];
    private string? renderedQuestion;
    private string renderedAnswer = "";
    private StackPanel? streamingAnswerBlocks;

    private void ClearAnswerThread()
    {
        AnswerThread.Children.Clear(); renderedTurns = []; renderedQuestion = null;
        renderedAnswer = ""; streamingAnswerBlocks = null;
    }

    private void RenderThread()
    {
        // Keep earlier replies (and their selection/focused links) stable while this turn streams.
        if (streamingAnswerBlocks is null || AnswerThread.Children.Count == 0 || renderedQuestion != answer.ShownQuestion ||
            !renderedTurns.SequenceEqual(answer.Turns))
        {
            AnswerThread.Children.Clear();
            foreach (var turn in answer.Turns) AnswerThread.Children.Add(RenderTurn(turn));
            var current = RenderTurn(new(answer.Question, "", AttachmentNote: answer.AttachmentNote, DisplayQuestion: answer.ShownQuestion));
            streamingAnswerBlocks = (StackPanel)current.Children[1];
            AnswerThread.Children.Add(current);
            renderedTurns = answer.Turns.ToArray(); renderedQuestion = answer.ShownQuestion; renderedAnswer = "";
        }
        if (renderedAnswer == answer.Answer) return;
        streamingAnswerBlocks.Children.Clear();
        foreach (var block in AiMarkdown.Parse(answer.Answer)) streamingAnswerBlocks.Children.Add(RenderMarkdownBlock(block));
        renderedAnswer = answer.Answer;
    }

    private StackPanel RenderTurn(AiTurn turn)
    {
        var group = new StackPanel { Spacing = 8 };
        group.Children.Add(new TextBlock { Text = turn.ShownQuestion, TextWrapping = TextWrapping.Wrap,
            Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"] });
        var body = new StackPanel();
        foreach (var block in AiMarkdown.Parse(turn.Answer)) body.Children.Add(RenderMarkdownBlock(block));
        group.Children.Add(body);
        if (turn.AttachmentNote.Length > 0)
            group.Children.Add(new TextBlock { Text = "Attachments: " + string.Join(", ", AiConversationTurn.FromTurn(turn).AttachmentNames), TextWrapping = TextWrapping.Wrap,
                Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"] });
        if (turn.Status.Length > 0)
            group.Children.Add(new TextBlock { Text = turn.Status, TextWrapping = TextWrapping.Wrap,
                Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"] });
        return group;
    }

    private FrameworkElement RenderMarkdownBlock(AiTextBlock block)
    {
        if (block.Kind == AiBlockKind.Rule)
            return (Border)XamlReader.Load("<Border xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' Height='1' Background='{ThemeResource DividerStrokeColorDefaultBrush}' Margin='0,12,0,12' />");
        if (block.Kind == AiBlockKind.Table && block.Rows is { Count: > 0 } rows)
        {
            var grid = new Grid();
            int columns = rows.Max(r => r.Count);
            for (int col = 0; col < columns; col++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            for (int row = 0; row < rows.Count; row++)
            {
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                for (int col = 0; col < columns; col++)
                {
                    var cell = MarkdownText(col < rows[row].Count ? rows[row][col] : []);
                    if (row == 0) cell.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
                    var border = MarkdownBorder();
                    border.Child = cell; border.Padding = new Thickness(8); border.BorderThickness = new Thickness(0, 0, 1, 1); border.MinWidth = 80;
                    Grid.SetColumn(border, col); Grid.SetRow(border, row); grid.Children.Add(border);
                }
            }
            return new ScrollViewer { Content = grid, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Margin = new Thickness(0, 8, 0, 12) };
        }
        var text = MarkdownText(block.Spans);
        if (block.Kind == AiBlockKind.Heading)
        {
            string ramp = block.Level == 1 ? "TitleTextBlockStyle" : block.Level == 2 ? "SubtitleTextBlockStyle" : "BodyLargeTextBlockStyle";
            // RichTextBlock cannot use a TextBlock style; read the native type ramp's size instead.
            var sample = new TextBlock { Style = (Style)Application.Current.Resources[ramp] };
            text.FontSize = sample.FontSize;
            text.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
        }
        text.Margin = new Thickness(0, block.Kind == AiBlockKind.Heading ? block.Level == 1 ? 16 : block.Level == 2 ? 12 : 8 : 0,
            0, block.Kind == AiBlockKind.ListItem ? 4 : 12);
        if (block.Kind == AiBlockKind.ListItem)
        {
            var row = new Grid { Margin = new Thickness(block.Level * 16, 0, 0, 0), ColumnSpacing = 8 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.Children.Add(new TextBlock { Text = block.Marker, MinWidth = 20, Style = (Style)Application.Current.Resources["BodyTextBlockStyle"] });
            Grid.SetColumn(text, 1); row.Children.Add(text); return row;
        }
        if (block.Code || block.Kind == AiBlockKind.Quote)
        {
            text.Margin = new Thickness(0);
            var border = MarkdownBorder(block.Code);
            border.Child = text; border.Padding = new Thickness(12, 8, 12, 8); border.Margin = new Thickness(0, 0, 0, 12);
            border.BorderThickness = block.Code ? new Thickness(0) : new Thickness(2, 0, 0, 0);
            return border;
        }
        return text;
    }

    // Static markup only: provider text is always placed in Runs, never parsed as XAML.
    // ThemeResource expressions keep responding to palette Light/Dark/High Contrast changes.
    private static Border MarkdownBorder(bool code = false) => (Border)XamlReader.Load(
        "<Border xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' BorderBrush='{ThemeResource DividerStrokeColorDefaultBrush}' " +
        (code ? "Background='{ThemeResource ControlFillColorSecondaryBrush}' " : "") + "/>");
    private RichTextBlock MarkdownText(IReadOnlyList<AiTextSpan> spans)
    {
        var body = (RichTextBlock)XamlReader.Load("<RichTextBlock xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' IsTextSelectionEnabled='True' TextWrapping='Wrap' Foreground='{ThemeResource TextFillColorPrimaryBrush}' FontSize='14' />");
        var paragraph = new Paragraph();
        foreach (var span in spans)
        {
            var run = new Run { Text = span.Text };
            if (span.Code) run.FontFamily = new FontFamily("Cascadia Mono");
            if (span.Bold) run.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
            if (span.Italic) run.FontStyle = Windows.UI.Text.FontStyle.Italic;
            if (span.Link is { } url && AiMarkdown.SafeLink(url))
            {
                var link = new Hyperlink(); link.Inlines.Add(run);
                link.Click += async (_, _) => { try { await Launcher.LaunchUriAsync(new Uri(url)); } catch (Exception) { SetStatus("Could not open the link. Try copying it to your browser."); } };
                paragraph.Inlines.Add(link);
            }
            else paragraph.Inlines.Add(run);
        }
        body.Blocks.Add(paragraph); return body;
    }
}
