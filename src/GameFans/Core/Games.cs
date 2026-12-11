using System.Diagnostics;
using System.Drawing.Imaging;
using System.Text.RegularExpressions;

namespace GameFans.Core;

/// <summary>Detects which bound games are currently running.</summary>
public static class GameWatcher
{
    public static HashSet<string> RunningExeNames()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in Process.GetProcesses())
        {
            try { set.Add(p.ProcessName + ".exe"); }
            catch { }
            finally { p.Dispose(); }
        }
        return set;
    }
}

public sealed record ExeCandidate(string Exe, string Path, long Size);
public sealed record SteamGame(string AppId, string Name, string Dir, List<ExeCandidate> Exes, string? Icon);
public sealed record RunningApp(string Exe, string Title, string? Path, string? Icon);

public static class GameDiscovery
{
    private static readonly Regex Junk = new(
        @"unins|crash|redist|setup|vc_?redist|dxsetup|dotnet|directx|easyanticheat|eac_|beservice|battleye|launcherhelper|helper|report|updater|install|prereq|cefprocess|webhelper|ue4prereq|unitycrash|7z|python|java|node|nvidia|vulkan|benchmark|config|settings|server|dedicated",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly string[] IgnoredApps = { "Steamworks Shared", "Steam Linux Runtime", "Proton", "SteamVR", "Wallpaper Engine" };

    public static List<SteamGame> ScanSteam()
    {
        var result = new List<SteamGame>();
        foreach (var lib in SteamLibraries())
        {
            var apps = System.IO.Path.Combine(lib, "steamapps");
            if (!Directory.Exists(apps)) continue;
            foreach (var acf in Directory.EnumerateFiles(apps, "appmanifest_*.acf"))
            {
                try
                {
                    var text = File.ReadAllText(acf);
                    var name = Field(text, "name");
                    var dir = Field(text, "installdir");
                    var appId = Field(text, "appid") ?? "";
                    if (name == null || dir == null || IgnoredApps.Any(i => name.StartsWith(i, StringComparison.OrdinalIgnoreCase))) continue;
                    var full = System.IO.Path.Combine(apps, "common", dir);
                    if (!Directory.Exists(full)) continue;
                    var exes = FindExes(full);
                    if (exes.Count == 0) continue;
                    result.Add(new SteamGame(appId, name, full, exes, IconCache.Get(exes[0].Path)));
                }
                catch (Exception ex) { Log.Write($"Steam scan {acf}: {ex.Message}"); }
            }
        }
        return result.OrderBy(g => g.Name).ToList();
    }

    private static List<ExeCandidate> FindExes(string root)
    {
        var list = new List<ExeCandidate>();
        void Walk(string dir, int depth)
        {
            if (depth > 3) return;
            try
            {
                foreach (var f in Directory.EnumerateFiles(dir, "*.exe"))
                {
                    var n = System.IO.Path.GetFileName(f);
                    if (Junk.IsMatch(n)) continue;
                    list.Add(new ExeCandidate(n, f, new FileInfo(f).Length));
                }
                foreach (var d in Directory.EnumerateDirectories(dir))
                {
                    var dn = System.IO.Path.GetFileName(d);
                    if (Junk.IsMatch(dn) || dn.StartsWith("_")) continue;
                    Walk(d, depth + 1);
                }
            }
            catch { }
        }
        Walk(root, 0);
        return list.OrderByDescending(e => e.Size).Take(5).ToList();
    }

    private static string? Field(string text, string key)
    {
        var m = Regex.Match(text, "\"" + key + "\"\\s+\"([^\"]*)\"", RegexOptions.IgnoreCase);
        return m.Success ? m.Groups[1].Value.Replace("\\\\", "\\") : null;
    }

    internal static IEnumerable<string> SteamLibraries()
    {
        var roots = new List<string>();
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            if (key?.GetValue("SteamPath") is string sp) roots.Add(sp.Replace('/', '\\'));
        }
        catch { }
        roots.Add(@"C:\Program Files (x86)\Steam");

        var libs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in roots.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!Directory.Exists(r)) continue;
            libs.Add(r);
            var vdf = System.IO.Path.Combine(r, "steamapps", "libraryfolders.vdf");
            if (!File.Exists(vdf)) continue;
            foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\""))
                libs.Add(m.Groups[1].Value.Replace("\\\\", "\\"));
        }
        // Common extra libraries not registered in the vdf.
        foreach (var d in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady))
        {
            var p = System.IO.Path.Combine(d.RootDirectory.FullName, "SteamLibrary");
            if (Directory.Exists(p)) libs.Add(p);
        }
        return libs;
    }

    private static readonly HashSet<string> SystemProcs = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer", "GameFans", "msedgewebview2", "ApplicationFrameHost", "SystemSettings", "TextInputHost",
        "ShellExperienceHost", "StartMenuExperienceHost", "SearchHost", "Taskmgr", "LockApp", "claude",
    };

    public static List<RunningApp> RunningApps()
    {
        var list = new List<RunningApp>();
        var self = Environment.ProcessId;
        foreach (var p in Process.GetProcesses())
        {
            try
            {
                if (p.Id == self || p.MainWindowHandle == IntPtr.Zero || SystemProcs.Contains(p.ProcessName)) continue;
                string? path = null;
                try { path = p.MainModule?.FileName; } catch { }
                if (path != null && path.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows), StringComparison.OrdinalIgnoreCase)) continue;
                list.Add(new RunningApp(p.ProcessName + ".exe", string.IsNullOrWhiteSpace(p.MainWindowTitle) ? p.ProcessName : p.MainWindowTitle, path, path != null ? IconCache.Get(path) : null));
            }
            catch { }
            finally { p.Dispose(); }
        }
        return list.DistinctBy(a => a.Exe.ToLowerInvariant()).OrderBy(a => a.Title).ToList();
    }
}

public static class IconCache
{
    private static readonly Dictionary<string, string?> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static string? Get(string? path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        lock (Cache)
        {
            if (Cache.TryGetValue(path, out var c)) return c;
        }
        string? data = null;
        try
        {
            if (File.Exists(path))
            {
                using var icon = System.Drawing.Icon.ExtractAssociatedIcon(path);
                if (icon != null)
                {
                    using var bmp = icon.ToBitmap();
                    using var ms = new MemoryStream();
                    bmp.Save(ms, ImageFormat.Png);
                    data = "data:image/png;base64," + Convert.ToBase64String(ms.ToArray());
                }
            }
        }
        catch { }
        lock (Cache) Cache[path] = data;
        return data;
    }
}
