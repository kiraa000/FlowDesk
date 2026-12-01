using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;

namespace FlowDesk.App;

// The window frame follows FlowDesk's theme: without DWMWA_USE_IMMERSIVE_DARK_MODE Windows draws the
// light 1 px frame border on top of the dark Mica window, which shows as a bright line at the top edge.
public sealed partial class MainWindow
{
    private const int DwmUseImmersiveDarkMode = 20;

    private void UpdateFrameTheme()
    {
        try
        {
            int dark = Root.ActualTheme == ElementTheme.Dark ? 1 : 0;
            _ = DwmSetWindowAttribute(WinRT.Interop.WindowNative.GetWindowHandle(this), DwmUseImmersiveDarkMode, ref dark, sizeof(int));
        }
        catch (Exception) { /* cosmetic only: never break theme changes */ }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);
}
