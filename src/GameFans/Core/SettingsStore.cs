using System.Text.Json;

namespace GameFans.Core;

public sealed class SettingsStore
{
    public static readonly string Dir = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GameFans");
    private static readonly string FilePath = System.IO.Path.Combine(Dir, "settings.json");

    public AppSettings Current { get; private set; } = AppSettings.CreateDefault();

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
            Current.Profiles.Insert(0, new Profile { Id = "bios", Name = "BIOS", Color = "#8a94a6", BuiltIn = true });
        if (!Current.Profiles.Any(p => p.Id == Current.DefaultProfileId))
            Current.DefaultProfileId = "bios";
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
        }
        catch (Exception ex) { Log.Write("Salvataggio impostazioni fallito: " + ex.Message); }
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
        catch { }
    }
}
