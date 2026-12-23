using FlowDesk.App.Services;
using FlowDesk.Core.Palette;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.System;

namespace FlowDesk.App.Views;

internal sealed partial class CommandPaletteWindow
{
    private readonly List<AiAttachment> attachments = [];
    private bool attachmentPickerOpen;
    private AiAttachment[] renderedAttachments = [];
    private void RenderAttachments()
    {
        AttachFileButton.Visibility = Mode == PaletteMode.Ai || answer.Visible && !localContentPreview ? Visibility.Visible : Visibility.Collapsed;
        AttachFileButton.IsEnabled = attachments.Count < AiAttachments.MaxCount && !answer.Streaming;
        if (renderedAttachments.SequenceEqual(attachments)) return;
        renderedAttachments = attachments.ToArray();
        AttachmentChips.Children.Clear();
        foreach (var item in attachments)
        {
            var remove = new Button { Tag = item, MinHeight = 32, HorizontalAlignment = HorizontalAlignment.Left };
            var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            content.Children.Add(new SymbolIcon(item.Kind == AiAttachmentKind.Image ? Symbol.Pictures : Symbol.Document));
            content.Children.Add(new TextBlock { Text = item.Label, Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"], MaxWidth = 320, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
            content.Children.Add(new SymbolIcon(Symbol.Cancel)); remove.Content = content;
            AutomationProperties.SetName(remove, "Remove attachment " + item.Name);
            ToolTipService.SetToolTip(remove, "Remove " + item.Name + " (Delete)");
            remove.Click += (_, _) => RemoveAttachment(item);
            remove.KeyDown += (_, e) => { if (e.Key == VirtualKey.Delete) { e.Handled = true; RemoveAttachment(item); } };
            AttachmentChips.Children.Add(remove);
        }
        AttachmentChips.Visibility = attachments.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }
    private void RemoveAttachment(AiAttachment item)
    {
        attachments.Remove(item); RenderAttachments();
        if (answer.Visible) ResizeForAnswer(); else ResizeForResults(Results.Items.Count);
        SearchBox.Focus(FocusState.Programmatic);
    }
    private void ClearAttachments() { attachments.Clear(); RenderAttachments(); }
    private void AddAttachment(AiAttachment item)
    {
        if (AiAttachments.Validate(attachments.Append(item).ToArray()) is { } error) { SetStatus(error); return; }
        attachments.Add(item); RenderAttachments();
        if (answer.Visible) ResizeForAnswer(); else ResizeForResults(Results.Items.Count);
        SetStatus("Attached · Press Enter to send with your question");
    }
    public async Task AttachPathAsync(string path)
    {
        try
        {
            if (Mode != PaletteMode.Ai) { if (answer.Visible) ReturnFromAnswer(); SetMode(PaletteMode.Ai); }
            long size = await Task.Run(() => new FileInfo(path).Length);
            if (IsOpen) AddAttachment(new(Path.GetFileName(path), size, AiAttachmentSource.File(path)));
        }
        catch (Exception) { SetStatus("This file could not be attached. Choose a different file."); }
    }
    public Task AttachClipboardEntryAsync(ClipboardEntry entry)
    {
        if (answer.Visible) ReturnFromAnswer(); SetMode(PaletteMode.Ai);
        if (entry.Kind == ClipboardContentKind.Files) return AttachPathsAsync(entry.Files ?? []);
        if (entry.Image is { } dib)
            AddAttachment(new("Clipboard image.png", dib.Length, new AiAttachmentSource(_ => Task.FromResult<Stream>(new MemoryStream(ClipboardImageRules.ToBitmap(dib) ?? [])))));
        return Task.CompletedTask;
    }
    private async Task AttachPathsAsync(IEnumerable<string> paths) { foreach (string path in paths.Take(6)) await AttachPathAsync(path); }
    private async void AttachFile_Click(object sender, RoutedEventArgs e)
    {
        if (attachmentPickerOpen) return;
        attachmentPickerOpen = true;
        try
        {
            var picker = new FileOpenPicker();
            WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);
            picker.FileTypeFilter.Add("*");
            var files = await picker.PickMultipleFilesAsync();
            if (IsOpen) await AttachPathsAsync(files.Select(f => f.Path));
        }
        catch (Exception) { SetStatus("The file picker could not open. Try dragging a file here."); }
        finally { attachmentPickerOpen = false; if (IsOpen) { Activate(); SearchBox.Focus(FocusState.Programmatic); } }
    }
    private void Attachments_DragOver(object sender, DragEventArgs e)
    {
        if ((Mode == PaletteMode.Ai || answer.Visible && !localContentPreview) && e.DataView.Contains(StandardDataFormats.StorageItems))
        { e.AcceptedOperation = DataPackageOperation.Copy; e.Handled = true; }
    }
    private async void Attachments_Drop(object sender, DragEventArgs e)
    {
        if (Mode != PaletteMode.Ai && (!answer.Visible || localContentPreview)) return;
        var deferral = e.GetDeferral();
        try { var files = await e.DataView.GetStorageItemsAsync(); await AttachPathsAsync(files.OfType<StorageFile>().Select(f => f.Path)); }
        catch (Exception) { SetStatus("These files could not be attached."); }
        finally { deferral.Complete(); }
    }
    private bool HandleAttachmentKey(KeyRoutedEventArgs e, bool ctrl)
    {
        if (Mode != PaletteMode.Ai && (!answer.Visible || localContentPreview) || contentPreview is not null || panel is not null) return false;
        if (ctrl && e.Key == VirtualKey.O) { e.Handled = true; if (!e.KeyStatus.WasKeyDown) AfterKey(() => { AttachFile_Click(this, new()); return Task.CompletedTask; }); return true; }
        return false;
    }
    private async void AiInput_Paste(object sender, TextControlPasteEventArgs e)
    {
        if (Mode != PaletteMode.Ai && (!answer.Visible || localContentPreview) || contentPreview is not null) return;
        try
        {
            var data = Clipboard.GetContent();
            if (!data.Contains(StandardDataFormats.Bitmap)) return;
            e.Handled = true;
            var reference = await data.GetBitmapAsync();
            long size = 0;
            try { using var opened = await reference.OpenReadAsync(); size = (long)opened.Size; }
            catch (Exception) { SetStatus("The clipboard image could not be read. Try copying it again."); return; }
            if (IsOpen) AddAttachment(new("Clipboard image.png", size, new AiAttachmentSource(async token => (await reference.OpenReadAsync().AsTask(token)).AsStreamForRead())));
        }
        catch (Exception) { SetStatus("The clipboard image could not be attached. Try again."); }
    }
}
