using System.Runtime.InteropServices;

namespace FlowDesk.App.Services;

internal static class PanelBrightness
{
    // Laptop panel only. Do not guess at DDC/CI devices or issue vendor-specific monitor commands.
    public static Task<bool> ChangeAsync(string value, CancellationToken token) => Task.Run(() =>
    {
        if (value is not ("up" or "down") && (!int.TryParse(value, out int n) || n is < 0 or > 100)) return false;
        object? locator = null, connection = null, readings = null, methods = null;
        try
        {
            token.ThrowIfCancellationRequested();
            locator = Activator.CreateInstance(Type.GetTypeFromProgID("WbemScripting.SWbemLocator", true)!);
            connection = ((dynamic)locator!).ConnectServer(".", "root\\WMI", "", "", "", "", 128);
            readings = ((dynamic)connection).ExecQuery("SELECT CurrentBrightness FROM WmiMonitorBrightness WHERE Active=TRUE", "WQL", 48);
            int? current = null;
            foreach (object reading in (System.Collections.IEnumerable)readings)
            {
                try { current = Convert.ToInt32(((dynamic)reading).CurrentBrightness); break; }
                finally { Marshal.ReleaseComObject(reading); }
            }
            if (current is null) return false;
            int target = value switch { "up" => Math.Min(100, current.Value + 10), "down" => Math.Max(0, current.Value - 10), _ => int.Parse(value, System.Globalization.CultureInfo.InvariantCulture) };
            methods = ((dynamic)connection).ExecQuery("SELECT * FROM WmiMonitorBrightnessMethods WHERE Active=TRUE", "WQL", 48);
            foreach (object method in (System.Collections.IEnumerable)methods)
            {
                try { token.ThrowIfCancellationRequested(); return (uint)Convert.ToUInt32(((dynamic)method).WmiSetBrightness(0u, (byte)target)) == 0; }
                finally { Marshal.ReleaseComObject(method); }
            }
            return false;
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception) { return false; }
        finally
        {
            foreach (object? item in new[] { methods, readings, connection, locator })
                if (item is not null && Marshal.IsComObject(item)) Marshal.ReleaseComObject(item);
        }
    }, token);
}
