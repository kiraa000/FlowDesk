namespace FlowDesk.Core.Palette;

/// <summary>Native boundary, replaceable in tests. Registry keys/values are always selected by the fixed backend.</summary>
public interface IWindowsAiSettingsPlatform
{
    int ReadSpi(uint action);
    void WriteSpi(uint action, uint parameter, nint value);
    int[] ReadMouse();
    void WriteMouse(int[] tuple);
    AiRegistryValue ReadRegistry(string key, string name);
    void WriteRegistry(string key, string name, AiRegistryValue value);
    void Broadcast(string section);
    void ReloadCursors();
    void RefreshExplorer();
    int GetTaskbarState();
    void SetTaskbarState(int state);
    int GetBlink();
    void SetBlink(int milliseconds);
    AiWallpaperSnapshot GetWallpaper();
    void SetSolidBackground(int colour);
    void RestoreWallpaper(AiWallpaperSnapshot state);
}
