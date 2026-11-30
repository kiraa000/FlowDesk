using System.Runtime.InteropServices;
using FlowDesk.Core.Apps;

namespace FlowDesk.App.Services;

/// <summary>Called only on the catalog STA. Resolve shortcuts, not the executable-looking AppsFolder IDs
/// assigned to unpackaged programs (which can discard shortcut arguments).</summary>
internal sealed class ShellInstalledAppSource : IInstalledAppSource
{
    /// <summary>True when Explorer did not expose shell:AppsFolder yet, so store apps may be missing.</summary>
    public bool AppsFolderUnavailable { get; private set; }
    public IReadOnlyList<AppShortcut> Read()
    {
        var result = new List<AppShortcut>();
        object? script = null, shell = null, folder = null, entries = null;
        try
        {
            script = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!);
            foreach (string start in new[] { Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu) })
            {
                if (!Directory.Exists(start)) continue;
                foreach (string path in Directory.EnumerateFiles(start, "*.lnk", new EnumerationOptions
                    { RecurseSubdirectories = true, IgnoreInaccessible = true }))
                {
                    object? link = null;
                    try
                    {
                        link = ((dynamic)script!).CreateShortcut(path);
                        result.Add(new(Path.GetFileNameWithoutExtension(path), ((dynamic)link).TargetPath ?? "",
                            ((dynamic)link).Arguments as string, ((dynamic)link).WorkingDirectory as string,
                            IconPath: path));
                    }
                    catch (Exception ex) { Log(ex); }
                    finally { Release(link); }
                }
            }
            shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!);
            folder = ((dynamic)shell!).NameSpace("shell:AppsFolder");
            if (folder is null) { AppsFolderUnavailable = true; return result; }
            entries = ((dynamic)folder).Items();
            int count = (int)((dynamic)entries).Count;
            if (count == 0) AppsFolderUnavailable = true;
            for (int i = 0; i < count; i++)
            {
                object? entry = null;
                try
                {
                    entry = ((dynamic)entries).Item(i);
                    string? aumid = ((dynamic)entry).ExtendedProperty("System.AppUserModel.ID") as string;
                    // Only packaged AUMIDs use the family!application form. Classic apps come from .lnk above.
                    if (aumid?.Contains('!') != true) continue;
                    result.Add(new((string)((dynamic)entry).Name, "", Aumid: aumid));
                }
                catch (Exception ex) { Log(ex); }
                finally { Release(entry); }
            }
            return result;
        }
        finally { Release(entries); Release(folder); Release(shell); Release(script); }
    }
    private static void Release(object? value) { if (value is not null && Marshal.IsComObject(value)) Marshal.ReleaseComObject(value); }
    private static void Log(Exception ex) => new CrashLog().TryWrite(CrashSource.Activation, ex);
}
