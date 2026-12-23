using System.Text.Json;

namespace GameFans.Core;

public sealed class SettingsStore
{
    public static readonly string Dir = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GameFans");
    private static readonly string FilePath = System.IO.Path.Combine(Dir, "settings.json");

    public AppSettings Current { get; private set; } = AppSettings.CreateDefault();

    /// <summary>Last error writing the settings folder (null when writes work).</summary>
    public static string? WriteError { get; private set; }

    /// <summary>Writes and deletes a probe file to prove the data folder is writable.</summary>
    public static string? CheckWritable()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            var probe = System.IO.Path.Combine(Dir, ".write-test");
            File.WriteAllText(probe, DateTime.Now.ToString("O"));
            File.Delete(probe);
            WriteError = null;
        }
        catch (Exception ex)
        {
            WriteError = $"{ex.GetType().Name}: {ex.Message}";
        }
        return WriteError;
    }

    public void Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var loaded = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), Json.Options);
                if (loaded != null) Current = loaded;
            }
        }
        catch (Exception ex)
        {
            Log.Write("Impostazioni corrotte, ripristino default: " + ex.Message);
            try { File.Copy(FilePath, FilePath + ".bak", true); } catch { }
            Current = AppSettings.CreateDefault();
        }

        // The built-in BIOS profile must always exist.
        if (!Current.Profiles.Any(p => p.Id == "bios"))
            Current.Profiles.Insert(0, new Profile { Id = "bios", Name = AppSettings.BiosName, Color = "#8a94a6", BuiltIn = true });
        if (Current.Overlay.FpsOnly)
        {
            // Old "Solo FPS" switch → the new per-item choices.
            var o = Current.Overlay;
            o.ShowGpuTemp = o.ShowGpuLoad = o.ShowCpuTemp = o.ShowCpuLoad = o.ShowFpsMin = false;
            o.ShowFps = true;
            o.FpsOnly = false;
        }
        if (Current.Version < 2)
        {
            // Up to 0.8.0 "Solo in gioco" was on by default, so new users with no linked game
            // never saw the overlay. Now it works without a game.
            Current.Overlay.OnlyInGame = false;
            Current.Version = 2;
        }
        if (Current.Version < 3)
        {
            // Every game used to get "gaming" when added: now they follow the profile chosen for all games.
            foreach (var g in Current.Games.Where(g => g.ProfileId == "gaming")) g.ProfileId = "";
            // A count different from the initial one was chosen by the user.
            foreach (var z in Current.Rgb.Zones) z.LedCountSet = z.LedCount != 30;
            // Who already uses the app doesn't need the guided setup.
            Current.SetupDone = true;
            Current.Version = 3;
        }
        foreach (var p in Current.Profiles.Where(p => p is { Id: "bios", Name: "BIOS" })) p.Name = AppSettings.BiosName;
        if (!Current.Profiles.Any(p => p.Id == Current.DefaultProfileId))
            Current.DefaultProfileId = "bios";
        if (!Current.Profiles.Any(p => p.Id == Current.GameProfileId))
            Current.GameProfileId = Current.Profiles.Any(p => p.Id == "gaming") ? "gaming" : "bios";
        Save();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(Current, Json.Pretty));
            File.Move(tmp, FilePath, true);
            WriteError = null;
        }
        catch (Exception ex)
        {
            WriteError = $"{ex.GetType().Name}: {ex.Message}";
            Log.Write("Salvataggio impostazioni fallito: " + WriteError);
        }
    }
}

public static class Log
{
    private static readonly object Gate = new();
    private static readonly string FilePath = System.IO.Path.Combine(SettingsStore.Dir, "gamefans.log");

    public static void Write(string msg)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(SettingsStore.Dir);
                var fi = new FileInfo(FilePath);
                if (fi.Exists && fi.Length > 1_000_000) fi.Delete();
                File.AppendAllText(FilePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {msg}{Environment.NewLine}");
            }
        }
        catch (Exception ex)
        {
            // Fallback so problems with the data folder still leave a trace.
            try
            {
                File.AppendAllText(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "GameFans.log"),
                    $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [log principale non scrivibile: {ex.Message}] {msg}{Environment.NewLine}");
            }
            catch { }
        }
    }
}
