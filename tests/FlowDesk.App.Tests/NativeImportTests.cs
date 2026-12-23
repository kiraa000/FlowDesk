using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace FlowDesk.App.Tests;

/// <summary>
/// A DllImport with the wrong DLL compiles and only fails when it is called. PostThreadMessageW was declared in
/// kernel32 and crashed FlowDesk on every Exit, so check each declaration against the real Windows exports.
/// </summary>
public sealed class NativeImportTests
{
    private static readonly Regex Declaration = new(
        @"\[(DllImport|LibraryImport)\(\s*""([^""]+)""([^)]*)\)\]([\s\S]*?)\b(?:extern|partial)\s+[^;(]*?(\w+)\s*\(", RegexOptions.CultureInvariant);

    [Fact]
    public void Every_native_import_exists_in_the_dll_it_names()
    {
        var missing = new List<string>();
        int found = 0;
        foreach (string file in Directory.EnumerateFiles(Path.Combine(AppContext.BaseDirectory, "AppSources"), "*.cs", SearchOption.AllDirectories))
        {
            foreach (Match match in Declaration.Matches(File.ReadAllText(file)))
            {
                string dll = match.Groups[2].Value, options = match.Groups[3].Value;
                string name = Regex.Match(options, @"EntryPoint\s*=\s*""([^""]+)""") is { Success: true } entry
                    ? entry.Groups[1].Value : match.Groups[5].Value;
                // Ordinals have no name, and a bundled DLL is not next to the tests.
                if (name.StartsWith('#') || !NativeLibrary.TryLoad(dll, typeof(NativeImportTests).Assembly, DllImportSearchPath.System32, out nint library)) continue;
                try
                {
                    found++;
                    bool exact = match.Groups[1].Value == "LibraryImport" || Regex.IsMatch(options, @"ExactSpelling\s*=\s*true");
                    if (!NativeLibrary.TryGetExport(library, name, out _) &&
                        (exact || !NativeLibrary.TryGetExport(library, name + "W", out _) && !NativeLibrary.TryGetExport(library, name + "A", out _)))
                        missing.Add($"{Path.GetFileName(file)}: {dll}!{name}");
                }
                finally { NativeLibrary.Free(library); }
            }
        }
        Assert.True(found > 200, $"Only {found} declarations were found; the pattern no longer matches the sources.");
        Assert.Empty(missing);
    }
}
