using System.Diagnostics;
using System.Management;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32;

namespace GameFans.Core;

/// <param name="Severity">"high", "medium", "low", "info" (a trade-off, the user decides) or "ok".</param>
/// <param name="Fix">Label of the button that fixes it from here, if GameFans can.</param>
/// <param name="CanUndo">GameFans changed this and still knows the previous value.</param>
public sealed record OptItem(string Id, string Area, string Severity, string Title, string Detail,
    string? Fix = null, List<FixAction>? Links = null, bool CanUndo = false);

public sealed record OptResult(bool Ok, string Message);

/// <summary>
/// Looks for the settings that cost frame rate or add input lag. Scanning only reads;
/// anything changed by <see cref="Apply"/> is remembered first, so <see cref="Undo"/> can put it back.
/// </summary>
public static class Optimizer
{
    private static readonly string UndoPath = Path.Combine(SettingsStore.Dir, "optimizer-undo.json");
    private static readonly object Gate = new();

    private const string GameBarKey = @"Software\Microsoft\GameBar";
    private const string CaptureKey = @"Software\Microsoft\Windows\CurrentVersion\GameDVR";
    private const string DirectXKey = @"Software\Microsoft\DirectX\UserGpuPreferences";
    private const string DirectXValue = "DirectXUserGlobalSettings";
    private const string GraphicsKey = @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers";

    private static readonly Guid PowerSaver = new("a1841308-3541-4fab-bc81-f71556f20b4a");
    private static readonly Guid Balanced = new("381b4222-f694-41f0-9685-ff5bb260df2e");
    private static readonly Guid UsbSubgroup = new("2a737441-1930-4402-8d77-b2bebba308a3");
    private static readonly Guid UsbSuspend = new("48e6b7a6-50f5-4782-a5d4-53bb8f07e226");

    public static List<OptItem> Scan(IReadOnlyList<string> gamePaths)
    {
        var items = new List<OptItem>();
        void Check(string name, Action check)
        {
            // One check failing (odd hardware, missing WMI class) must not hide the others.
            try { check(); }
            catch (Exception ex) { Log.Write($"Ottimizzazione, controllo {name}: {ex.Message}"); }
        }

        Check("schermo", () => CheckDisplays(items));
        Check("mouse", () => CheckMouse(items));
        Check("modalità gioco", () => CheckGameMode(items));
        Check("registrazione", () => CheckCapture(items));
        Check("pianificazione GPU", () => CheckGpuScheduling(items));
        Check("giochi in finestra", () => CheckWindowed(items));
        Check("risparmio energia", () => CheckPowerPlan(items));
        Check("USB", () => CheckUsb(items));
        Check("memoria", () => CheckMemory(items));
        Check("driver video", () => CheckGpuDriver(items));
        Check("dischi", () => CheckDisks(items, gamePaths));
        Check("programmi", () => CheckPrograms(items));
        Check("avvio", () => CheckStartup(items));
        Check("rete", () => CheckNetwork(items));
        Check("integrità memoria", () => CheckMemoryIntegrity(items));

        var undo = LoadUndo();
        return items.Select(i => i with { CanUndo = undo.ContainsKey(i.Id) }).ToList();
    }

    // ---------- fix and undo ----------

    public static OptResult Apply(string id)
    {
        lock (Gate)
        {
            try
            {
                if (id.StartsWith("display:")) return FixDisplay(id);
                switch (id)
                {
                    case "mouse":
                        var mouse = ReadMouse();
                        Remember(id, string.Join(',', mouse));
                        WriteMouse(new[] { 0, 0, 0 });
                        return new(true, "Precisione del puntatore disattivata.");
                    case "gamemode":
                        SetUserDword(id, GameBarKey, "AutoGameModeEnabled", 1);
                        return new(true, "Modalità gioco attivata.");
                    case "capture":
                        SetUserDword(id, CaptureKey, "HistoricalCaptureEnabled", 0);
                        return new(true, "Registrazione in background disattivata.");
                    case "hags":
                        using (var k = Registry.LocalMachine.OpenSubKey(GraphicsKey, true)!)
                        {
                            Remember(id, (k.GetValue("HwSchMode") as int?)?.ToString() ?? "");
                            k.SetValue("HwSchMode", 2, RegistryValueKind.DWord);
                        }
                        return new(true, "Attivata. Vale dal prossimo riavvio del PC.");
                    case "windowed":
                        using (var k = Registry.CurrentUser.CreateSubKey(DirectXKey))
                        {
                            var old = k.GetValue(DirectXValue) as string ?? "";
                            Remember(id, old);
                            k.SetValue(DirectXValue, WithToken(old, "SwapEffectUpgradeEnable", "1"));
                        }
                        return new(true, "Attivata. Riavvia i giochi aperti.");
                    case "power":
                        var scheme = ActiveScheme();
                        Remember(id, scheme.ToString());
                        Activate(Balanced);
                        return new(true, "Piano energetico \"Bilanciato\" attivato.");
                    case "usb":
                        var active = ActiveScheme();
                        Remember(id, $"{active}|{ReadUsbSuspend(active)}");
                        WriteUsbSuspend(active, 0);
                        return new(true, "Sospensione USB disattivata.");
                    default:
                        return new(false, "Questa voce non ha una correzione automatica.");
                }
            }
            catch (Exception ex)
            {
                Log.Write($"Ottimizzazione, correzione {id}: {ex}");
                return new(false, "Non ci sono riuscito: " + ex.Message);
            }
        }
    }

    public static OptResult Undo(string id)
    {
        lock (Gate)
        {
            var undo = LoadUndo();
            if (!undo.TryGetValue(id, out var old)) return new(false, "Non c'è niente da annullare.");
            try
            {
                if (id.StartsWith("display:"))
                {
                    if (!SetRefresh(id["display:".Length..], int.Parse(old)))
                        return new(false, "Windows ha rifiutato la frequenza precedente.");
                }
                else switch (id)
                {
                    case "mouse": WriteMouse(old.Split(',').Select(int.Parse).ToArray()); break;
                    case "gamemode": RestoreUserDword(GameBarKey, "AutoGameModeEnabled", old); break;
                    case "capture": RestoreUserDword(CaptureKey, "HistoricalCaptureEnabled", old); break;
                    case "hags":
                        using (var k = Registry.LocalMachine.OpenSubKey(GraphicsKey, true)!)
                        {
                            if (old.Length == 0) k.DeleteValue("HwSchMode", false);
                            else k.SetValue("HwSchMode", int.Parse(old), RegistryValueKind.DWord);
                        }
                        break;
                    case "windowed":
                        using (var k = Registry.CurrentUser.CreateSubKey(DirectXKey))
                        {
                            if (old.Length == 0) k.DeleteValue(DirectXValue, false);
                            else k.SetValue(DirectXValue, old);
                        }
                        break;
                    case "power": Activate(Guid.Parse(old)); break;
                    case "usb":
                        var parts = old.Split('|');
                        WriteUsbSuspend(Guid.Parse(parts[0]), uint.Parse(parts[1]));
                        break;
                    default: return new(false, "Non so annullare questa voce.");
                }
                undo.Remove(id);
                SaveUndo(undo);
                return new(true, "Rimesso com'era.");
            }
            catch (Exception ex)
            {
                Log.Write($"Ottimizzazione, annullamento {id}: {ex}");
                return new(false, "Non ci sono riuscito: " + ex.Message);
            }
        }
    }

    private static Dictionary<string, string> LoadUndo()
    {
        try
        {
            if (File.Exists(UndoPath))
                return JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(UndoPath)) ?? new();
        }
        catch (Exception ex) { Log.Write("Ottimizzazione, valori precedenti illeggibili: " + ex.Message); }
        return new();
    }

    private static void SaveUndo(Dictionary<string, string> undo)
    {
        Directory.CreateDirectory(SettingsStore.Dir);
        File.WriteAllText(UndoPath, JsonSerializer.Serialize(undo));
    }

    /// <summary>Saved before changing anything: if it can't be saved, nothing changes. The oldest value wins.</summary>
    private static void Remember(string id, string value)
    {
        var undo = LoadUndo();
        if (undo.TryAdd(id, value)) SaveUndo(undo);
    }

    private static void SetUserDword(string id, string key, string name, int value)
    {
        using var k = Registry.CurrentUser.CreateSubKey(key);
        Remember(id, (k.GetValue(name) as int?)?.ToString() ?? "");
        k.SetValue(name, value, RegistryValueKind.DWord);
    }

    private static void RestoreUserDword(string key, string name, string old)
    {
        using var k = Registry.CurrentUser.CreateSubKey(key);
        if (old.Length == 0) k.DeleteValue(name, false);
        else k.SetValue(name, int.Parse(old), RegistryValueKind.DWord);
    }

    private static int? UserDword(string key, string name)
    {
        using var k = Registry.CurrentUser.OpenSubKey(key);
        return k?.GetValue(name) as int?;
    }

    private static List<FixAction> Link(string label, string uri) => new() { new(label, "uri:" + uri) };

    // ---------- screen ----------

    private static void CheckDisplays(List<OptItem> items)
    {
        var number = 0;
        foreach (var device in DisplayNames())
        {
            var current = NewMode();
            if (!EnumDisplaySettings(device, CurrentSettings, ref current)) continue;
            number++;
            var max = MaxRefresh(device, current);
            var id = "display:" + device;
            var name = $"Monitor {number} ({current.dmPelsWidth} × {current.dmPelsHeight})";
            // 59 vs 60 or 143 vs 144 are the same mode rounded differently.
            if (max > current.dmDisplayFrequency + 2)
                items.Add(new(id, "Schermo", "high", $"{name}: {current.dmDisplayFrequency} Hz invece di {max} Hz",
                    "Il monitor può mostrare più immagini al secondo di quante gliene mandi Windows: meno fluidità e più ritardo.",
                    $"Passa a {max} Hz", Link("Impostazioni schermo", "ms-settings:display-advanced")));
            else
                items.Add(new(id, "Schermo", "ok", $"{name} a {current.dmDisplayFrequency} Hz", "È la frequenza massima a questa risoluzione."));
        }
    }

    private static OptResult FixDisplay(string id)
    {
        var device = id["display:".Length..];
        var current = NewMode();
        if (!DisplayNames().Contains(device) || !EnumDisplaySettings(device, CurrentSettings, ref current))
            return new(false, "Il monitor non è più collegato.");
        var max = MaxRefresh(device, current);
        Remember(id, current.dmDisplayFrequency.ToString());
        return SetRefresh(device, max)
            ? new(true, $"Frequenza impostata a {max} Hz.")
            : new(false, "Windows ha rifiutato questa frequenza.");
    }

    private static List<string> DisplayNames()
    {
        var list = new List<string>();
        var d = new DisplayDevice { cb = Marshal.SizeOf<DisplayDevice>() };
        for (uint i = 0; EnumDisplayDevices(null, i, ref d, 0); i++)
        {
            if ((d.StateFlags & 1) != 0) list.Add(d.DeviceName); // 1 = part of the desktop
            d.cb = Marshal.SizeOf<DisplayDevice>();
        }
        return list;
    }

    private static int MaxRefresh(string device, DevMode current)
    {
        var max = current.dmDisplayFrequency;
        var mode = NewMode();
        for (var i = 0; EnumDisplaySettings(device, i, ref mode); i++)
            if (mode.dmPelsWidth == current.dmPelsWidth && mode.dmPelsHeight == current.dmPelsHeight
                && mode.dmBitsPerPel == current.dmBitsPerPel && (mode.dmDisplayFlags & 2) == 0) // not interlaced
                max = Math.Max(max, mode.dmDisplayFrequency);
        return max;
    }

    private static bool SetRefresh(string device, int hz)
    {
        var mode = NewMode();
        if (!EnumDisplaySettings(device, CurrentSettings, ref mode)) return false;
        mode.dmDisplayFrequency = hz;
        mode.dmFields = 0x80000 | 0x100000 | 0x400000; // width, height, frequency
        const uint updateRegistry = 0x1, test = 0x2;
        return ChangeDisplaySettingsEx(device, ref mode, IntPtr.Zero, test, IntPtr.Zero) == 0
            && ChangeDisplaySettingsEx(device, ref mode, IntPtr.Zero, updateRegistry, IntPtr.Zero) == 0;
    }

    // ---------- input ----------

    private static void CheckMouse(List<OptItem> items)
    {
        var accelerated = ReadMouse()[2] != 0;
        items.Add(accelerated
            ? new("mouse", "Input", "medium", "Il mouse ha l'accelerazione attiva",
                "\"Aumenta precisione puntatore\" fa muovere il puntatore in modo diverso secondo la velocità della mano: la mira diventa meno costante.",
                "Disattiva")
            : new("mouse", "Input", "ok", "Accelerazione del mouse disattivata", "Il puntatore segue la mano in modo costante."));
    }

    private static int[] ReadMouse()
    {
        var values = new int[3];
        if (!SystemParametersInfo(0x0003, 0, values, 0)) throw new InvalidOperationException("lettura del mouse fallita");
        return values;
    }

    private static void WriteMouse(int[] values)
    {
        // 3 = save to the user profile and tell running programs.
        if (!SystemParametersInfo(0x0004, 0, values, 3)) throw new InvalidOperationException("scrittura del mouse fallita");
    }

    private static void CheckUsb(List<OptItem> items)
    {
        var on = ReadUsbSuspend(ActiveScheme()) != 0;
        items.Add(on
            ? new("usb", "Input", "low", "Windows può sospendere i dispositivi USB",
                "Per risparmiare energia può addormentare mouse, controller, volante o pedali: al risveglio rispondono in ritardo o si scollegano.",
                "Disattiva")
            : new("usb", "Input", "ok", "Sospensione USB disattivata", "Le periferiche restano sempre sveglie."));
    }

    // ---------- Windows ----------

    private static void CheckGameMode(List<OptItem> items)
    {
        var off = UserDword(GameBarKey, "AutoGameModeEnabled") == 0;
        items.Add(off
            ? new("gamemode", "Windows", "medium", "Modalità gioco spenta",
                "Con la Modalità gioco Windows dà la precedenza al gioco e rimanda aggiornamenti e notifiche di riavvio.", "Attiva")
            : new("gamemode", "Windows", "ok", "Modalità gioco attiva", "Windows dà la precedenza al gioco."));
    }

    private static void CheckCapture(List<OptItem> items)
    {
        var on = UserDword(CaptureKey, "HistoricalCaptureEnabled") == 1;
        items.Add(on
            ? new("capture", "Windows", "medium", "La Xbox Game Bar registra sempre in background",
                "Tiene in memoria gli ultimi minuti di gioco: costa FPS anche se non salvi mai un video.",
                "Disattiva", Link("Impostazioni acquisizione", "ms-settings:gaming-gamedvr"))
            : new("capture", "Windows", "ok", "Nessuna registrazione in background", "La Game Bar non registra di continuo."));
    }

    private static void CheckGpuScheduling(List<OptItem> items)
    {
        using var k = Registry.LocalMachine.OpenSubKey(GraphicsKey);
        // No value: the driver or this Windows version doesn't offer the choice.
        if (k?.GetValue("HwSchMode") is not int mode) return;
        items.Add(mode == 1
            ? new("hags", "Windows", "low", "Pianificazione GPU con accelerazione hardware spenta",
                "Riduce un po' la latenza ed è necessaria per la generazione dei fotogrammi (DLSS e simili). Serve un riavvio.",
                "Attiva", Link("Impostazioni grafica", "ms-settings:display-advancedgraphics"))
            : new("hags", "Windows", "ok", "Pianificazione GPU hardware attiva", "La scheda video gestisce da sola la sua coda di lavoro."));
    }

    private static void CheckWindowed(List<OptItem> items)
    {
        using var k = Registry.CurrentUser.OpenSubKey(DirectXKey);
        var settings = k?.GetValue(DirectXValue) as string ?? "";
        // Only when it was explicitly turned off: without a value, Windows decides.
        if (settings.Contains("SwapEffectUpgradeEnable=0"))
            items.Add(new("windowed", "Windows", "low", "Ottimizzazioni per i giochi in finestra spente",
                "Senza, i giochi in finestra o a schermo intero senza bordi hanno più ritardo.",
                "Attiva", Link("Impostazioni grafica", "ms-settings:display-advancedgraphics")));
        else if (settings.Contains("SwapEffectUpgradeEnable=1"))
            items.Add(new("windowed", "Windows", "ok", "Ottimizzazioni per i giochi in finestra attive", "Meno ritardo anche senza schermo intero."));
    }

    /// <summary>Sets one "name=value;" pair in the DirectX settings string, keeping the others.</summary>
    private static string WithToken(string settings, string name, string value)
    {
        var parts = settings.Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Where(p => !p.StartsWith(name + "=", StringComparison.OrdinalIgnoreCase)).ToList();
        parts.Add($"{name}={value}");
        return string.Join(';', parts) + ";";
    }

    private static void CheckPowerPlan(List<OptItem> items)
    {
        // "Balanced" is fine, and is what AMD recommends for X3D processors: only the saver plan is a problem.
        items.Add(ActiveScheme() == PowerSaver
            ? new("power", "Windows", "high", "Piano energetico \"Risparmio di energia\"",
                "Il processore viene tenuto lento di proposito: FPS più bassi e scatti.",
                "Passa a Bilanciato", Link("Alimentazione", "ms-settings:powersleep"))
            : new("power", "Windows", "ok", "Piano energetico adatto", "Il processore non è limitato dal risparmio energetico."));
    }

    private static void CheckMemoryIntegrity(List<OptItem> items)
    {
        using var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity");
        if (k?.GetValue("Enabled") is not 1) return;
        items.Add(new("integrity", "Windows", "info", "Integrità della memoria attiva",
            "È una protezione di Windows contro i driver malevoli. In alcuni giochi costa qualche FPS. Consiglio di lasciarla attiva: GameFans non la tocca.",
            Links: Link("Isolamento core", "windowsdefender://coreisolation")));
    }

    // ---------- hardware ----------

    private static void CheckMemory(List<OptItem> items)
    {
        var sticks = new List<(int Rated, int Actual, int Type, long Bytes)>();
        using (var q = new ManagementObjectSearcher("SELECT Speed, ConfiguredClockSpeed, SMBIOSMemoryType, Capacity FROM Win32_PhysicalMemory"))
            foreach (ManagementObject o in q.Get())
                sticks.Add((Convert.ToInt32(o["Speed"] ?? 0), Convert.ToInt32(o["ConfiguredClockSpeed"] ?? 0),
                    Convert.ToInt32(o["SMBIOSMemoryType"] ?? 0), Convert.ToInt64(o["Capacity"] ?? 0L)));
        if (sticks.Count == 0) return;

        var actual = sticks.Min(s => s.Actual);
        var rated = sticks.Max(s => s.Rated);
        var type = sticks[0].Type; // 26 = DDR4, 34 = DDR5
        var gb = sticks.Sum(s => s.Bytes) / (1024.0 * 1024 * 1024);
        const string bios = "Si attiva dal BIOS: riavvia, premi Canc, cerca il profilo XMP (Intel) o EXPO (AMD), attivalo e salva.";

        if (actual > 0 && rated > actual + 50)
            items.Add(new("ramspeed", "Hardware", "high", $"La RAM va a {actual} MT/s invece di {rated}", bios));
        // Many boards report the current speed as the rated one, so also look for the speeds memory starts at without a profile.
        else if (actual > 0 && ((type == 26 && actual <= 2400) || (type == 34 && actual <= 4800)))
            items.Add(new("ramspeed", "Hardware", "medium", $"La RAM va a {actual} MT/s, probabilmente senza profilo XMP/EXPO",
                "È la velocità di base. Se sulla confezione ne è indicata una più alta, stai perdendo FPS. " + bios));
        else if (actual > 0)
            items.Add(new("ramspeed", "Hardware", "ok", $"RAM a {actual} MT/s", "La velocità è in linea con quella dei moduli."));

        if (sticks.Count == 1)
            items.Add(new("ramchannel", "Hardware", "medium", "Un solo modulo di RAM",
                "Con due moduli uguali la memoria lavora su due canali: in molti giochi sono parecchi FPS in più, soprattutto nei cali."));
        if (gb < 15)
            items.Add(new("ramsize", "Hardware", "medium", $"Solo {gb:0} GB di RAM",
                "Molti giochi recenti ne vogliono 16: con meno, Windows usa il disco e il gioco scatta."));
    }

    private static void CheckGpuDriver(List<OptItem> items)
    {
        using var q = new ManagementObjectSearcher("SELECT Name, DriverDate, PNPDeviceID FROM Win32_VideoController");
        foreach (ManagementObject o in q.Get())
        {
            // PCI only: leaves out virtual and remote-desktop screens.
            if (o["PNPDeviceID"]?.ToString()?.StartsWith("PCI", StringComparison.OrdinalIgnoreCase) != true) continue;
            if (o["DriverDate"]?.ToString() is not { Length: >= 8 } text) continue;
            var date = ManagementDateTimeConverter.ToDateTime(text);
            var name = o["Name"]?.ToString() ?? "Scheda video";
            // Windows' own basic driver is dated 2006: its age says nothing.
            if (name.Contains("Microsoft", StringComparison.OrdinalIgnoreCase)) continue;
            var months = (int)((DateTime.Now - date).TotalDays / 30);
            var id = "driver:" + name;
            items.Add(months >= 6
                ? new(id, "Hardware", "low", $"Driver di {name} vecchio di {months} mesi",
                    $"È del {date:dd/MM/yyyy}. I driver nuovi correggono scatti e migliorano i giochi appena usciti: scaricalo dal sito del produttore.",
                    Links: Link("Windows Update", "ms-settings:windowsupdate"))
                : new(id, "Hardware", "ok", $"Driver di {name} recente", $"È del {date:dd/MM/yyyy}."));
        }
    }

    private static void CheckDisks(List<OptItem> items, IReadOnlyList<string> gamePaths)
    {
        var paths = gamePaths.Concat(GameDiscovery.SteamLibraries()).Where(p => p.Length > 1 && p[1] == ':').ToList();
        var onHdd = paths.Where(p => DiskMap.ByPath(p)?.IsHdd == true
                // An empty Steam library left on a hard disk is not a problem.
                && (File.Exists(p) || HasSteamGames(p)))
            .Select(p => p[..2].ToUpperInvariant()).Distinct().ToList();
        if (onHdd.Count > 0)
            items.Add(new("hdd", "Dischi", "medium", $"Hai giochi su un hard disk ({string.Join(", ", onHdd)})",
                "Caricamenti lunghi e scatti quando il gioco legge nuove zone. Spostali su un SSD (in Steam: Proprietà › File installati › Sposta)."));

        var letters = paths.Select(p => p[..2].ToUpperInvariant())
            .Append(Path.GetPathRoot(Environment.SystemDirectory)![..2].ToUpperInvariant()).Distinct();
        var full = new List<string>();
        foreach (var letter in letters)
        {
            var d = new DriveInfo(letter);
            if (d.IsReady && d.AvailableFreeSpace < d.TotalSize * 0.10 && d.AvailableFreeSpace < 50L << 30)
                full.Add($"{letter} ({d.AvailableFreeSpace >> 30} GB liberi)");
        }
        items.Add(full.Count > 0
            ? new("space", "Dischi", "medium", "Disco quasi pieno: " + string.Join(", ", full),
                "Un SSD quasi pieno rallenta, e Windows e i giochi non hanno posto per aggiornamenti e shader.",
                Links: Link("Spazio di archiviazione", "ms-settings:storagesense"))
            : new("space", "Dischi", "ok", "Spazio libero sufficiente", "I dischi di Windows e dei giochi hanno margine."));
    }

    private static bool HasSteamGames(string library)
    {
        var apps = Path.Combine(library, "steamapps");
        return Directory.Exists(apps) && Directory.EnumerateFiles(apps, "appmanifest_*.acf").Any();
    }

    // ---------- programs ----------

    private static readonly (string Id, string[] Processes, string Name, string Detail)[] Programs =
    {
        ("overlay-discord", new[] { "Discord" }, "Discord è aperto", "Il suo overlay può causare scatti: se non lo usi, spegnilo in Impostazioni utente › Overlay di gioco."),
        ("overlay-overwolf", new[] { "Overwolf" }, "Overwolf è aperto", "Aggiunge un overlay dentro il gioco: chiudilo se non ti serve."),
        ("rtss", new[] { "RTSS" }, "RivaTuner Statistics Server è aperto", "Si inserisce nei giochi per mostrare gli FPS: GameFans ha già il suo overlay, due insieme possono dare scatti."),
        ("wallpaper", new[] { "wallpaper32", "wallpaper64" }, "Wallpaper Engine è aperto", "Imposta \"Metti in pausa\" quando un'altra applicazione è a schermo intero."),
        ("sync", new[] { "OneDrive", "Dropbox", "GoogleDriveFS" }, "Sincronizzazione cloud attiva", "Mentre carica o scarica file occupa disco e rete: mettila in pausa durante le sessioni importanti."),
        ("vendor", new[] { "GCC", "iCUE", "ArmouryCrate", "ArmouryCrate.UserSessionHelper", "MSI Center", "MSI.CentralServer", "NZXT CAM", "SignalRgb", "LightingService" },
            "Software del produttore aperto", "Questi programmi leggono di continuo i sensori: possono causare microscatti e contendersi ventole e luci con GameFans."),
        ("download", new[] { "qbittorrent", "uTorrent", "transmission-qt" }, "Un programma di download è aperto", "Consuma rete e disco: chiudilo prima di giocare online."),
    };

    private static void CheckPrograms(List<OptItem> items)
    {
        var running = GameWatcher.RunningExeNames();
        var found = false;
        foreach (var p in Programs)
        {
            var names = p.Processes.Where(n => running.Contains(n + ".exe")).ToList();
            if (names.Count == 0) continue;
            found = true;
            items.Add(new(p.Id, "Programmi", "low", p.Id is "sync" or "vendor" ? $"{p.Name}: {string.Join(", ", names)}" : p.Name, p.Detail));
        }
        if (!found)
            items.Add(new("programs", "Programmi", "ok", "Nessun programma noto che disturbi", "Non vedo overlay, sincronizzazioni o download aperti."));
    }

    private static void CheckStartup(List<OptItem> items)
    {
        var names = new List<string>();
        foreach (var root in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            using var run = root.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
            using var approved = root.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run");
            foreach (var name in run?.GetValueNames() ?? Array.Empty<string>())
                // Turned off from Task Manager: the first byte is odd.
                if (approved?.GetValue(name) is not byte[] { Length: > 0 } state || (state[0] & 1) == 0) names.Add(name);
        }
        items.Add(names.Count > 8
            ? new("startup", "Programmi", "low", $"{names.Count} programmi si avviano con Windows",
                "Restano in background a consumare memoria e CPU. Disattiva quelli che non ti servono sempre.",
                Links: Link("App all'avvio", "ms-settings:startupapps"))
            : new("startup", "Programmi", "ok", "Pochi programmi all'avvio", $"Si avviano con Windows: {names.Count}."));
    }

    // ---------- network ----------

    private static void CheckNetwork(List<OptItem> items)
    {
        // The adapter that reaches the internet; a cable wins when both are connected.
        var connected = NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up
                && n.GetIPProperties().GatewayAddresses.Any(g => !g.Address.Equals(System.Net.IPAddress.Any)))
            .ToList();
        if (connected.Count == 0) return;
        var wifiOnly = connected.All(n => n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211);
        items.Add(wifiOnly
            ? new("network", "Rete", "low", "Sei collegato in Wi-Fi",
                "Online il Wi-Fi ha sbalzi di ping che il cavo di rete non ha.")
            : new("network", "Rete", "ok", "Collegamento via cavo", "È il più stabile per giocare online."));
    }

    // ---------- Windows API ----------

    private static Guid ActiveScheme()
    {
        if (PowerGetActiveScheme(IntPtr.Zero, out var p) != 0) throw new InvalidOperationException("piano energetico illeggibile");
        try { return Marshal.PtrToStructure<Guid>(p); }
        finally { LocalFree(p); }
    }

    private static void Activate(Guid scheme)
    {
        if (PowerSetActiveScheme(IntPtr.Zero, ref scheme) != 0) throw new InvalidOperationException("Windows non ha cambiato piano energetico");
    }

    private static uint ReadUsbSuspend(Guid scheme)
    {
        var sub = UsbSubgroup;
        var setting = UsbSuspend;
        if (PowerReadACValueIndex(IntPtr.Zero, ref scheme, ref sub, ref setting, out var value) != 0)
            throw new InvalidOperationException("impostazione USB non disponibile");
        return value;
    }

    private static void WriteUsbSuspend(Guid scheme, uint value)
    {
        var sub = UsbSubgroup;
        var setting = UsbSuspend;
        if (PowerWriteACValueIndex(IntPtr.Zero, ref scheme, ref sub, ref setting, value) != 0)
            throw new InvalidOperationException("Windows non ha salvato l'impostazione USB");
        // Re-activating the current plan makes the change take effect now.
        var active = ActiveScheme();
        if (active == scheme) Activate(active);
    }

    private const int CurrentSettings = -1;

    private static DevMode NewMode() => new() { dmSize = (short)Marshal.SizeOf<DevMode>() };

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DisplayDevice
    {
        public int cb;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString;
        public int StateFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceID;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DevMode
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
        public short dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra;
        public int dmFields, dmPositionX, dmPositionY, dmDisplayOrientation, dmDisplayFixedOutput;
        public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
        public short dmLogPixels;
        public int dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency;
        public int dmICMMethod, dmICMIntent, dmMediaType, dmDitherType, dmReserved1, dmReserved2, dmPanningWidth, dmPanningHeight;
    }

    [DllImport("user32.dll", EntryPoint = "EnumDisplayDevicesW", CharSet = CharSet.Unicode)] private static extern bool EnumDisplayDevices(string? device, uint index, ref DisplayDevice info, uint flags);
    [DllImport("user32.dll", EntryPoint = "EnumDisplaySettingsW", CharSet = CharSet.Unicode)] private static extern bool EnumDisplaySettings(string device, int mode, ref DevMode info);
    [DllImport("user32.dll", EntryPoint = "ChangeDisplaySettingsExW", CharSet = CharSet.Unicode)] private static extern int ChangeDisplaySettingsEx(string device, ref DevMode mode, IntPtr hwnd, uint flags, IntPtr param);
    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")] private static extern bool SystemParametersInfo(uint action, uint param, [In, Out] int[] values, uint winIni);
    [DllImport("powrprof.dll")] private static extern uint PowerGetActiveScheme(IntPtr root, out IntPtr scheme);
    [DllImport("powrprof.dll")] private static extern uint PowerSetActiveScheme(IntPtr root, ref Guid scheme);
    [DllImport("powrprof.dll")] private static extern uint PowerReadACValueIndex(IntPtr root, ref Guid scheme, ref Guid subgroup, ref Guid setting, out uint value);
    [DllImport("powrprof.dll")] private static extern uint PowerWriteACValueIndex(IntPtr root, ref Guid scheme, ref Guid subgroup, ref Guid setting, uint value);
    [DllImport("kernel32.dll")] private static extern IntPtr LocalFree(IntPtr memory);
}
