namespace FlowDesk.Core.Storage;

/// <summary>What a persistence attempt managed to write. Workspace data and settings are independent files.</summary>
public readonly record struct AppStateSaveResult(bool DataSaved, bool SettingsSaved, string? SettingsError);

/// <summary>
/// Writes flowdesk.json and app-settings.json independently. A settings file that cannot be saved never blocks
/// workspace data: the data write happens first and its result is kept even when the settings write is skipped.
/// </summary>
public static class AppStateWriter
{
    public const string SettingsUnavailableMessage =
        "Your app settings could not be saved (app-settings.json). Your workspaces were saved.";

    public static async Task<AppStateSaveResult> SaveAsync(JsonStore store, FlowDeskData data, string settingsPath,
        string settingsJson, ISaveGuard? settingsGuard)
    {
        await store.SaveAsync(data).ConfigureAwait(false);
        try
        {
            settingsGuard?.EnsureCanSave();
            string tmp = settingsPath + ".tmp";
            await File.WriteAllTextAsync(tmp, settingsJson).ConfigureAwait(false);
            if (File.Exists(settingsPath)) File.Replace(tmp, settingsPath, settingsPath + ".bak", true);
            else File.Move(tmp, settingsPath);
            return new(true, true, null);
        }
        catch (Exception)
        {
            // Settings are a separate file: keep the workspace save and report only the settings failure.
            try { if (File.Exists(settingsPath + ".tmp")) File.Delete(settingsPath + ".tmp"); }
            catch (Exception) { /* Best-effort cleanup; the original settings file is untouched. */ }
            return new(true, false, SettingsUnavailableMessage);
        }
    }
}
