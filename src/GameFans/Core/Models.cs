using System.Text.Json;
using System.Text.Json.Serialization;

namespace GameFans.Core;

public enum FanMode { Bios, Fixed, Curve }

public sealed class CurvePoint
{
    public double T { get; set; }
    public double P { get; set; }
    public CurvePoint() { }
    public CurvePoint(double t, double p) { T = t; P = p; }
}

public sealed class FanRule
{
    public FanMode Mode { get; set; } = FanMode.Bios;
    public double Fixed { get; set; } = 50;
    /// <summary>Sensor identifier or virtual source (virtual/cpu, virtual/gpu, virtual/max).</summary>
    public string Source { get; set; } = "virtual/cpu";
    public List<CurvePoint> Points { get; set; } = new();

    public static FanRule Curve(string source, params (double t, double p)[] pts) => new()
    {
        Mode = FanMode.Curve,
        Source = source,
        Points = pts.Select(x => new CurvePoint(x.t, x.p)).ToList()
    };

    public static FanRule FixedAt(double pct) => new() { Mode = FanMode.Fixed, Fixed = pct };
}

public sealed class Profile
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Name { get; set; } = "Nuovo profilo";
    public string Color { get; set; } = "#00e5ff";
    public bool BuiltIn { get; set; }
    /// <summary>Rules for fan groups: cpu, case, gpu.</summary>
    public Dictionary<string, FanRule> Groups { get; set; } = new();
    /// <summary>Per-fan overrides keyed by control identifier.</summary>
    public Dictionary<string, FanRule> Fans { get; set; } = new();
}

public sealed class GameBinding
{
    public string Exe { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>Profile of this game. Empty = the one chosen for all games (<see cref="AppSettings.GameProfileId"/>).</summary>
    public string ProfileId { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public string? Path { get; set; }
}

public sealed class AppSettings
{
    /// <summary>Settings schema. 2 = overlay no longer limited to linked games by default (0.8.1).
    /// 3 = one profile for all games, guided setup (0.19.0).</summary>
    public int Version { get; set; } = CurrentVersion;
    public const int CurrentVersion = 3;
    /// <summary>The guided setup was completed or skipped.</summary>
    public bool SetupDone { get; set; }
    public List<Profile> Profiles { get; set; } = new();
    public List<GameBinding> Games { get; set; } = new();
    public Dictionary<string, string> FanLabels { get; set; } = new();
    public Dictionary<string, string> FanGroups { get; set; } = new();
    public List<string> HiddenFans { get; set; } = new();
    /// <summary>Profile used when no game is running. "bios" = leave fans to the BIOS.</summary>
    public string DefaultProfileId { get; set; } = "bios";
    /// <summary>Profile used by the games that don't have one of their own.</summary>
    public string GameProfileId { get; set; } = "gaming";
    /// <summary>Executables the user said not to suggest again.</summary>
    public List<string> IgnoredGames { get; set; } = new();
    public const string BiosName = "Automatico (BIOS)";
    public bool StartWithWindows { get; set; }
    public bool MinimizeToTray { get; set; } = true;
    public bool AutoUpdate { get; set; } = true;
    /// <summary>Update version Windows (Smart App Control) refused to install: not retried automatically while SAC is on.</summary>
    public string? UpdateBlockedVersion { get; set; }
    public bool Notifications { get; set; } = true;
    public double RampUpPerSec { get; set; } = 10;
    public double RampDownPerSec { get; set; } = 3;
    public double FailsafeCpu { get; set; } = 95;
    public double FailsafeGpu { get; set; } = 87;
    public int GameExitDelaySec { get; set; } = 15;
    /// <summary>Power supply efficiency in % used to estimate the power drawn from the wall.</summary>
    public int PsuEfficiency { get; set; } = 90;
    /// <summary>Electricity price in €/kWh, for the cost of the energy used.</summary>
    public double EnergyPrice { get; set; } = 0.30;
    /// <summary>Hours a day the PC is on, for the monthly cost estimate.</summary>
    public double HoursPerDay { get; set; } = 4;
    /// <summary>Detect stutters and FPS drops during games and log their likely cause.</summary>
    public bool StutterLog { get; set; } = true;
    /// <summary>While a game runs, GameFans polls less often and the window drops animations and blur, to leave the frames to the game.</summary>
    public bool GameSaver { get; set; } = true;
    public OverlaySettings Overlay { get; set; } = new();
    public RgbSettings Rgb { get; set; } = new();
    public OledSettings Oled { get; set; } = new();
    public BrightnessSettings Brightness { get; set; } = new();

    /// <summary>The profile a linked game uses: its own, or the one chosen for all games.</summary>
    public Profile? ProfileOf(GameBinding game) =>
        Profiles.FirstOrDefault(p => p.Id == game.ProfileId) ?? Profiles.FirstOrDefault(p => p.Id == GameProfileId);

    public static AppSettings CreateDefault()
    {
        var s = new AppSettings();
        s.Profiles.Add(new Profile { Id = "bios", Name = BiosName, Color = "#8a94a6", BuiltIn = true });
        s.Profiles.Add(new Profile
        {
            Id = "gaming", Name = "Gaming", Color = "#ff2e88",
            Groups =
            {
                ["cpu"] = FanRule.Curve("virtual/cpu", (40, 35), (60, 50), (72, 70), (82, 90), (90, 100)),
                ["case"] = FanRule.Curve("virtual/max", (40, 40), (60, 55), (72, 75), (82, 100)),
                ["gpu"] = FanRule.Curve("virtual/gpu", (40, 30), (55, 45), (65, 60), (75, 80), (83, 100)),
            }
        });
        s.Profiles.Add(new Profile
        {
            Id = "silent", Name = "Silenzioso", Color = "#3ddc97",
            Groups =
            {
                ["cpu"] = FanRule.Curve("virtual/cpu", (45, 25), (65, 35), (78, 55), (88, 85), (93, 100)),
                ["case"] = FanRule.Curve("virtual/max", (45, 25), (65, 35), (80, 60), (88, 100)),
                ["gpu"] = FanRule.Curve("virtual/gpu", (50, 30), (65, 40), (75, 60), (83, 100)),
            }
        });
        s.Profiles.Add(new Profile
        {
            Id = "max", Name = "Massima potenza", Color = "#ffb020",
            Groups =
            {
                ["cpu"] = FanRule.FixedAt(100),
                ["case"] = FanRule.FixedAt(100),
                ["gpu"] = FanRule.FixedAt(100),
            }
        });
        return s;
    }
}

public sealed class RgbZoneSettings
{
    public string Id { get; set; } = "";
    /// <summary>Name given by the user. Empty = a generic one.</summary>
    public string Name { get; set; } = "";
    /// <summary>off, static, breathing, flash, doubleflash, cycle (controller) · rainbow, wave, gradient, comet, temperature, profile (animated by the app).</summary>
    public string Mode { get; set; } = "static";
    public string Color { get; set; } = "#00E5FF";
    public string Color2 { get; set; } = "#FF2E88";
    public int Brightness { get; set; } = 100;
    /// <summary>1 (slow) – 10 (fast).</summary>
    public int Speed { get; set; } = 5;
    public int LedCount { get; set; } = 30;
    /// <summary>The user confirmed how many LEDs the strip has.</summary>
    public bool LedCountSet { get; set; }
    public string TempSource { get; set; } = "cpu";
}

public sealed class RgbSettings
{
    /// <summary>Off = GameFans never touches the lighting (BIOS / saved lighting stays).</summary>
    public bool Enabled { get; set; }
    public bool Sync { get; set; } = true;
    public List<RgbZoneSettings> Zones { get; set; } = new();
}

/// <summary>Burn-in protection for OLED screens while the user is away. Delays are in minutes without input.</summary>
public sealed class OledSettings
{
    public bool Enabled { get; set; }
    public int DimAfterMin { get; set; } = 2;
    public int BlackAfterMin { get; set; } = 5;
    /// <summary>Monitor standby. 0 = never.</summary>
    public int OffAfterMin { get; set; } = 15;
    /// <summary>While a game is running the screen is never touched.</summary>
    public bool NeverInGame { get; set; } = true;
    /// <summary>Only without <see cref="NeverInGame"/>: with a game in the foreground nothing happens before this.</summary>
    public int InGameAfterMin { get; set; } = 5;
    /// <summary>How dark the first stage is, 20–90 %.</summary>
    public int DimPercent { get; set; } = 60;
    /// <summary>Monitors left alone (Windows device names). New monitors are protected.</summary>
    public List<string> ExcludedScreens { get; set; } = new();
}

/// <summary>Monitor brightness that follows the time of day.</summary>
public sealed class BrightnessSettings
{
    public bool Enabled { get; set; }
    /// <summary>"HH:mm".</summary>
    public string DayFrom { get; set; } = "08:00";
    public string NightFrom { get; set; } = "20:00";
    /// <summary>Minutes the change takes.</summary>
    public int FadeMin { get; set; } = 30;
    /// <summary>Follow a USB light sensor instead of the clock. Without the sensor the clock is used.</summary>
    public bool UseSensor { get; set; }
    /// <summary>Room light (lux) at or below which the night values apply.</summary>
    public int DarkLux { get; set; } = 20;
    /// <summary>Room light (lux) at or above which the day values apply.</summary>
    public int BrightLux { get; set; } = 300;
    /// <summary>Per monitor (Windows device name): every monitor has its own scale and taste.</summary>
    public Dictionary<string, ScreenBrightness> Screens { get; set; } = new();
}

public sealed class ScreenBrightness
{
    /// <summary>0–100 % of what the monitor allows.</summary>
    public int Day { get; set; } = 70;
    public int Night { get; set; } = 40;
}

public sealed class OverlaySettings
{
    public bool Enabled { get; set; } = true;
    /// <summary>Show only while a bound game is running. Off by default: the overlay works without any game.</summary>
    public bool OnlyInGame { get; set; }
    /// <summary>Legacy (≤0.5.0): "only current FPS". Migrated to the Show* flags on load.</summary>
    public bool FpsOnly { get; set; }
    public bool ShowGpuTemp { get; set; } = true;
    public bool ShowGpuLoad { get; set; }
    public bool ShowCpuTemp { get; set; } = true;
    public bool ShowCpuLoad { get; set; }
    public bool ShowFps { get; set; } = true;
    public bool ShowFpsMin { get; set; } = true;
    public bool ShowGpuClock { get; set; }
    public bool ShowGpuMemClock { get; set; }
    public bool ShowVram { get; set; }
    public bool ShowGpuPower { get; set; }
    public bool ShowGpuFan { get; set; }
    public bool ShowCpuClock { get; set; }
    public bool ShowCpuPower { get; set; }
    public bool ShowRam { get; set; }
    public bool ShowGameRam { get; set; }
    public bool ShowFrameTime { get; set; }
    /// <summary>Frame-time graph: a flat line means smooth frame pacing, spikes are stutters.</summary>
    public bool ShowGraph { get; set; }
    /// <summary>How many times a second the frame-time graph and value are redrawn (2–60). Higher = smoother, a little more CPU.</summary>
    public int GraphHz { get; set; } = 2;
    /// <summary>Panel layout: show the GPU / CPU model as section titles.</summary>
    public bool ShowNames { get; set; } = true;
    /// <summary>"row" = one horizontal line, "panel" = vertical list. In panel mode Height is the height of one row.</summary>
    public string Layout { get; set; } = "row";
    /// <summary>Locked overlays let mouse clicks through and can't be dragged.</summary>
    public bool Locked { get; set; }
    public int X { get; set; } = 24;
    public int Y { get; set; } = 24;
    public int Width { get; set; } = 300;
    public int Height { get; set; } = 46;
    /// <summary>0–100: from flat text to a solid panel with shadow.</summary>
    public int Depth { get; set; } = 60;
    /// <summary>20–100 %.</summary>
    public int Opacity { get; set; } = 90;
}

public static class Json
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DictionaryKeyPolicy = null,
        WriteIndented = false,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    public static readonly JsonSerializerOptions Pretty = new(Options) { WriteIndented = true };

    public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Options);
    public static T? Deserialize<T>(JsonElement el) => el.Deserialize<T>(Options);
}
