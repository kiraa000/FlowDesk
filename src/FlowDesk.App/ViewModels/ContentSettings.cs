using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using FlowDesk.Core.Palette;

namespace FlowDesk.App.ViewModels;

/// <summary>Snippets and the content settings owned by the content panel. Integration is wired by the palette owner.</summary>
public partial class SettingsViewModel
{
    public ObservableCollection<SnippetDefinition> Snippets { get; } = [];
    [ObservableProperty] public partial bool TextExpansionEnabled { get; set; }
    [ObservableProperty] public partial bool ClipboardPersistenceEnabled { get; set; }
    [ObservableProperty] public partial string SnippetsError { get; set; } = "";
    public bool HasSnippets => Snippets.Count > 0;
    public bool HasNoSnippets => !HasSnippets;
    public bool HasSnippetsError => SnippetsError.Length > 0;
    /// <summary>Raised after snippets or their toggles are saved so the palette owner can rebuild its source.</summary>
    internal Action? ContentSettingsChanged { get; set; }
    private bool contentLoading;

    internal void LoadContentSettings()
    {
        contentLoading = true;
        try
        {
            TextExpansionEnabled = owner.Services.Settings.TextExpansionEnabled;
            ClipboardPersistenceEnabled = owner.Services.Settings.ClipboardPersistenceEnabled;
            Snippets.Clear();
            foreach (var snippet in owner.Services.Settings.Snippets ?? [])
                if (SnippetRules.IsUsable(snippet)) Snippets.Add(snippet);
            SnippetsError = "";
        }
        finally { contentLoading = false; }
        NotifySnippetListChanged();
    }

    internal bool SaveSnippet(SnippetDefinition snippet)
    {
        string? error = SnippetRules.Validate(snippet, Snippets);
        if (error is not null) { SnippetsError = error; return false; }
        var list = (owner.Services.Settings.Snippets ?? []).Where(s => s is not null).ToList();
        int index = list.FindIndex(s => string.Equals(s.Id, snippet.Id, StringComparison.Ordinal));
        if (index >= 0) list[index] = snippet; else list.Add(snippet);
        owner.Services.Settings.Snippets = list;
        SnippetsError = "";
        RefreshSnippets();
        owner.Services.Changed();
        ContentSettingsChanged?.Invoke();
        return true;
    }

    internal void DeleteSnippet(string id)
    {
        var list = (owner.Services.Settings.Snippets ?? []).Where(s => s is not null).ToList();
        if (list.RemoveAll(s => string.Equals(s.Id, id, StringComparison.Ordinal)) == 0) return;
        owner.Services.Settings.Snippets = list;
        RefreshSnippets();
        owner.Services.Changed();
        ContentSettingsChanged?.Invoke();
    }

    private void RefreshSnippets()
    {
        Snippets.Clear();
        foreach (var snippet in owner.Services.Settings.Snippets ?? [])
            if (SnippetRules.IsUsable(snippet)) Snippets.Add(snippet);
        NotifySnippetListChanged();
    }

    private void NotifySnippetListChanged()
    {
        OnPropertyChanged(nameof(HasSnippets));
        OnPropertyChanged(nameof(HasNoSnippets));
    }

    partial void OnSnippetsErrorChanged(string value) => OnPropertyChanged(nameof(HasSnippetsError));
    partial void OnTextExpansionEnabledChanged(bool value) => SaveContentSettings();
    partial void OnClipboardPersistenceEnabledChanged(bool value) { SaveContentSettings(); RefreshClipboardStatus(); }

    private void SaveContentSettings()
    {
        if (contentLoading) return;
        var settings = owner.Services.Settings;
        settings.TextExpansionEnabled = TextExpansionEnabled;
        settings.ClipboardPersistenceEnabled = ClipboardPersistenceEnabled;
        owner.Services.Changed();
        ContentSettingsChanged?.Invoke();
    }
}
