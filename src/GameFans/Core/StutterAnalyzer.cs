using System.Diagnostics;
using System.Text.Json;

namespace GameFans.Core;

/// <summary>Something the app can do for the user: "fans:gpu" / "fans:cpu" (curve +10%) or "uri:ms-settings:...".</summary>
public sealed record FixAction(string Label, string Code);

public sealed record StutterCause(string Title, string Detail, int Weight, List<string>? Fixes = null, List<FixAction>? Actions = null);

/// <summary>Sensor values around the event, shown in the log.</summary>
public sealed record StutterSnapshot(
    double? Fps, double? GpuLoad, double? CpuLoad, double? CpuMaxCore, double? GpuTemp, double? CpuTemp,
    double? GpuClock, double? CpuClock, double? GpuPowerPct, double? VramUsedMb, double? VramTotalMb,
    double? RamUsedGb, double? RamTotalGb, double? DiskActivity, string? Disk, string? TopProcess, double? TopProcessCpu);

public sealed record StutterEvent(
    string Id, DateTime When, string Game, string Kind, string Summary, int Count, double WorstMs, double TypicalMs,
    double? FpsBefore, double? FpsDuring, List<StutterCause> Causes, StutterSnapshot Snapshot);

/// <summary>
/// Watches the game's frame times and, when it stutters or the frame rate drops,
/// looks at what the system was doing around that moment to explain why.
/// </summary>
public sealed class StutterAnalyzer : IDisposable
{
    private sealed record Sample(DateTime At, EngineState? State, int ForegroundPid, double? Fps,
        List<(string Name, double Cpu)> TopProcs);

    private static readonly string FilePath = Path.Combine(SettingsStore.Dir, "stutters.json");
    private const int MaxEvents = 300;

    private readonly List<Sample> _samples = new();
    private readonly List<StutterEvent> _events = new();
    private readonly List<FrameSpike> _pendingSpikes = new();
    private readonly ProcessCpuSampler _procs = new();
    private readonly object _gate = new();
    private DateTime _measureSince = DateTime.MinValue;
    private int _measuredPid;
    private string? _gamePath;
    private DateTime _lastDrop = DateTime.MinValue;
    private DateTime _dropStart = DateTime.MinValue;

    public event Action<StutterEvent>? Detected;

    public StutterAnalyzer()
    {
        try
        {
            if (File.Exists(FilePath))
                _events.AddRange(JsonSerializer.Deserialize<List<StutterEvent>>(File.ReadAllText(FilePath), Json.Options) ?? new());
        }
        catch (Exception ex) { Log.Write("Registro scatti illeggibile: " + ex.Message); }
    }

    public bool Lite { set => _procs.Lite = value; }

    public List<StutterEvent> Events { get { lock (_gate) return _events.ToList(); } }

    /// <summary>Removes the events up to <paramref name="until"/>: what happened after the user pressed the button stays.</summary>
    public void Clear(DateTime? until = null)
    {
        lock (_gate) _events.RemoveAll(e => until == null || e.When <= until);
        Save();
    }

    /// <summary>Called twice a second with the latest system state and frame-rate reading.</summary>
    public void Tick(EngineState? state, FpsReading? reading, FpsMonitor fps, string? gameName, int foregroundPid)
    {
        var now = DateTime.Now;
        var gaming = reading != null && reading.Current >= 15;
        _procs.Active = gaming;
        if (reading?.Pid != _measuredPid)
        {
            // New game or new process: give it time to load before judging.
            _measuredPid = reading?.Pid ?? 0;
            _measureSince = now.AddSeconds(8);
            _pendingSpikes.Clear();
            _gamePath = null;
            try { if (_measuredPid != 0) { using var p = Process.GetProcessById(_measuredPid); _gamePath = p.MainModule?.FileName; } }
            catch { }
        }

        _samples.Add(new Sample(now, state, foregroundPid, reading?.Current, _procs.Top(_measuredPid, reading?.Process)));
        _samples.RemoveAll(s => (now - s.At).TotalSeconds > 40);

        // Collect spikes of the measured game that happened while it was in front.
        while (fps.TryTakeSpike(out var sp))
        {
            if (sp.Pid != _measuredPid || sp.When < _measureSince) continue;
            if (ForegroundAt(sp.When) is int fg && fg != sp.Pid) continue;
            _pendingSpikes.Add(sp);
        }

        // Spikes less than 1.5 s apart are one event. A group is closed (and analysed) 3.5 s after
        // its last spike: ETW delivers frames about a second late, and the sensors after the
        // spike must be available too.
        var groups = new List<List<FrameSpike>>();
        foreach (var s in _pendingSpikes.OrderBy(s => s.When))
        {
            if (groups.Count > 0 && (s.When - groups[^1][^1].When).TotalSeconds <= 1.5) groups[^1].Add(s);
            else groups.Add(new() { s });
        }
        _pendingSpikes.Clear();
        foreach (var g in groups)
        {
            if ((now - g[^1].When).TotalSeconds >= 3.5) Emit(Stutter(g, gameName));
            else _pendingSpikes.AddRange(g);
        }

        DetectDrop(now, reading, gameName);
    }

    private int? ForegroundAt(DateTime t) =>
        _samples.Where(s => Math.Abs((s.At - t).TotalSeconds) < 1.5).OrderBy(s => Math.Abs((s.At - t).TotalMilliseconds)).FirstOrDefault()?.ForegroundPid;

    private void DetectDrop(DateTime now, FpsReading? reading, string? gameName)
    {
        if (reading == null || now < _measureSince) return;
        // Baseline: typical frame rate of the previous 20 seconds (excluding the last 2).
        var base_ = _samples.Where(s => s.Fps > 0 && (now - s.At).TotalSeconds is > 2 and < 22).Select(s => s.Fps!.Value).OrderBy(v => v).ToList();
        if (base_.Count < 10) return;
        var baseline = base_[base_.Count / 2];
        if (baseline < 30) return;

        var low = reading.Current < baseline * 0.75;
        if (!low) { _dropStart = DateTime.MinValue; return; }
        if (_dropStart == DateTime.MinValue) { _dropStart = now; return; }
        // At least one second below 75%, and not more than one report every 10 s.
        if ((now - _dropStart).TotalSeconds < 1 || (now - _lastDrop).TotalSeconds < 10) return;
        if (_samples.LastOrDefault()?.ForegroundPid is int fg && fg != reading.Pid) return;
        _lastDrop = now;

        var during = _samples.Where(s => s.At >= _dropStart && s.Fps > 0).Select(s => s.Fps!.Value).DefaultIfEmpty(reading.Current).Min();
        var causes = Diagnose(_dropStart, now, isDrop: true);
        Emit(new StutterEvent(Guid.NewGuid().ToString("N")[..10], _dropStart, gameName ?? reading.Process, "drop",
            $"FPS da {baseline:0} a {during:0}", 1, 0, 0, baseline, during, causes, Snapshot(_dropStart, now)));
    }

    private StutterEvent Stutter(List<FrameSpike> group, string? gameName)
    {
        var worst = group.Max(s => s.FrameMs);
        var typical = group.Average(s => s.TypicalMs);
        var from = group[0].When; var to = group[^1].When;
        var summary = group.Count == 1
            ? $"Fotogramma da {worst:0} ms (di solito {typical:0.0} ms)"
            : $"{group.Count} scatti in {(to - from).TotalSeconds + 0.1:0.0} s, il peggiore da {worst:0} ms";
        return new StutterEvent(Guid.NewGuid().ToString("N")[..10], from, gameName ?? "Gioco", "stutter", summary,
            group.Count, Math.Round(worst, 1), Math.Round(typical, 1), 1000 / typical, null,
            Diagnose(from, to, isDrop: false), Snapshot(from, to));
    }

    // ---------- diagnosis ----------

    private List<Sample> Window(DateTime from, DateTime to) =>
        _samples.Where(s => s.At >= from.AddSeconds(-2) && s.At <= to.AddSeconds(1.2)).ToList();

    private static double? Max(IEnumerable<double?> v) { var l = v.Where(x => x.HasValue).Select(x => x!.Value).ToList(); return l.Count > 0 ? l.Max() : null; }
    private static double? Min(IEnumerable<double?> v) { var l = v.Where(x => x.HasValue).Select(x => x!.Value).ToList(); return l.Count > 0 ? l.Min() : null; }
    private static double? Median(IEnumerable<double?> v) { var l = v.Where(x => x.HasValue).Select(x => x!.Value).OrderBy(x => x).ToList(); return l.Count > 0 ? l[l.Count / 2] : null; }

    private List<StutterCause> Diagnose(DateTime from, DateTime to, bool isDrop)
    {
        var w = Window(from, to);
        var before = _samples.Where(s => s.At < from.AddSeconds(-2) && s.At > from.AddSeconds(-32)).ToList();
        var causes = new List<StutterCause>();
        if (w.Count == 0) return new() { new("Dati insufficienti", "Nessun campione dei sensori intorno all'evento.", 0) };

        var cap = SuggestedCap();
        var capTip = cap != null
            ? $"Imposta un limite FPS a circa {cap} (NVIDIA App → Gestisci impostazioni 3D → Frequenza fotogrammi massima, oppure nel gioco): sotto il tuo minimo tipico i fotogrammi diventano regolari e gli scatti si notano molto meno."
            : "Imposta un limite FPS un po' sotto il minimo che vedi di solito: fotogrammi regolari rendono gli scatti molto meno evidenti.";

        // ---- disk ----
        var disk = Max(w.Select(s => s.State?.Extra?.DiskActivity));
        var diskName = w.Where(s => s.State?.Extra?.DiskActivity == disk).Select(s => s.State?.Extra?.BusiestDisk).FirstOrDefault();
        if (disk >= 60)
        {
            var busy = DiskMap.ByModel(diskName);
            var gameDisk = DiskMap.ByPath(_gamePath);
            var busyLetters = busy?.Letters.Count > 0 ? string.Join(", ", busy.Letters) : null;
            var fixes = new List<string>();
            var actions = new List<FixAction>();
            if (busy?.IsHdd == true && gameDisk != null && gameDisk == busy)
            {
                fixes.Add($"Il gioco è installato su un hard disk meccanico ({busyLetters}): è la causa più probabile. Spostalo sull'SSD: su Steam → clic destro sul gioco → Proprietà → File installati → Sposta la cartella di installazione.");
                fixes.Add("Fino ad allora, chiudere altri programmi che usano lo stesso disco (download, backup) riduce gli scatti.");
            }
            else if (busy?.IsHdd == true)
            {
                fixes.Add($"Il disco occupato è un hard disk ({busyLetters ?? diskName}) dove il gioco non è installato: lo stava usando un altro programma (antivirus, backup, download, Windows Update).");
                fixes.Add("Metti in pausa download e backup mentre giochi e aggiungi quel disco o la cartella interessata alle esclusioni dell'antivirus se lo scansiona spesso.");
                actions.Add(new("Esclusioni di Defender", "uri:windowsdefender://threatsettings"));
            }
            else
            {
                fixes.Add("Il disco è un SSD: a questi livelli di attività è quasi sempre il gioco che carica zone o compila shader. Se succede nei primi giri e poi sparisce, è la compilazione degli shader: è normale.");
                fixes.Add("Pannello di controllo NVIDIA → Gestisci impostazioni 3D → Dimensione della cache shader → \"Illimitata\" (o 10 GB): gli shader vengono ricompilati meno spesso.");
                fixes.Add("Lascia almeno il 15% di spazio libero sull'SSD: quando è quasi pieno rallenta.");
                actions.Add(new("Spazio di archiviazione", "uri:ms-settings:storagesense"));
            }
            causes.Add(new("Disco molto attivo", $"{diskName ?? "Un disco"}{(busyLetters != null ? $" ({busyLetters})" : "")} era al {disk:0}% di attività: tipico quando il gioco carica zone o texture o compila shader, oppure quando un altro programma usa il disco.",
                disk >= 90 ? 90 : 70, fixes, actions));
        }

        // ---- background program ----
        var procs = w.SelectMany(s => s.TopProcs).GroupBy(p => p.Name).Select(gr => (Name: gr.Key, Cpu: gr.Max(p => p.Cpu))).OrderByDescending(p => p.Cpu).FirstOrDefault();
        if (procs.Name != null && procs.Cpu >= 8)
        {
            var (fixes, actions) = BackgroundAdvice(procs.Name);
            causes.Add(new("Programma in background", $"{procs.Name} usava il {procs.Cpu:0}% della CPU in quel momento, togliendo tempo al gioco.", procs.Cpu >= 20 ? 85 : 60, fixes, actions));
        }

        // ---- CPU-bound ----
        var maxCore = Max(w.Select(s => s.State?.Extra?.CpuMaxCoreLoad));
        var gpuLoad = Max(w.Select(s => s.State?.GpuLoad));
        if (maxCore >= 95 && (gpuLoad ?? 100) < 85)
            causes.Add(new("CPU al limite su un core", $"Un core era al {maxCore:0}% mentre la GPU era al {gpuLoad:0}%: il thread principale del gioco non riesce a preparare i fotogrammi in tempo e la GPU aspetta.", 75,
                new()
                {
                    "Abbassa le impostazioni che pesano sulla CPU: numero di avversari/IA visibili, distanza di visibilità, ombre dinamiche e riflessi in tempo reale.",
                    capTip,
                    "Se il gioco lo supporta, attiva NVIDIA Reflex: riduce la coda di fotogrammi quando la CPU è al limite.",
                    "Chiudi browser, Discord con video e altri programmi aperti durante la gara.",
                },
                new() { new("Modalità gioco di Windows", "uri:ms-settings:gaming-gamemode") }));

        // ---- GPU-bound (drops) ----
        if (isDrop && gpuLoad >= 97)
            causes.Add(new("GPU al massimo", $"La GPU era al {gpuLoad:0}%: la scena è più pesante e la scheda video non riesce a fare di più. È normale in zone complesse (partenza, pioggia, notte).", 65,
                new()
                {
                    capTip,
                    "Attiva DLSS in modalità Qualità se il gioco lo supporta: guadagni FPS quasi senza perdita visiva.",
                    "Le impostazioni che pesano di più sulla GPU sono ombre, riflessi, antialiasing MSAA e la qualità dei fari/luci notturne: abbassale di un livello.",
                }));

        // ---- GPU clocks ----
        var gpuClock = Min(w.Select(s => s.State?.Extra?.GpuClock));
        var gpuClockBase = Median(before.Where(s => s.State?.GpuLoad > 50).Select(s => s.State?.Extra?.GpuClock));
        var gpuTemp = Max(w.Select(s => s.State?.GpuTemp));
        var gpuPower = Max(w.Select(s => s.State?.Extra?.GpuPowerPercent));
        if (gpuClock != null && gpuClockBase > 0 && gpuClock < gpuClockBase * 0.88 && (gpuLoad ?? 0) > 60)
        {
            var hot = gpuTemp >= 80;
            var power = !hot && gpuPower >= 95;
            var why = hot ? $"temperatura alta ({gpuTemp:0}°)" : power ? $"limite di potenza ({gpuPower:0}%)" : "limite del driver";
            var fixes = hot
                ? new List<string>
                {
                    "Alza le ventole della GPU nel profilo del gioco (pulsante qui sotto) o scegli una velocità maggiore nella pagina Ventole.",
                    "Migliora il flusso d'aria nel case: ventole frontali in aspirazione e posteriore/superiori in espulsione, filtri puliti.",
                    capTip,
                }
                : power
                    ? new List<string> { capTip, "Il limite di potenza a pieno carico è normale; un limite FPS riduce consumo e oscillazioni di frequenza.", "Verifica che i cavi di alimentazione della scheda video siano ben inseriti." }
                    : new List<string> { "Aggiorna il driver NVIDIA dall'app NVIDIA.", "Nel Pannello di controllo NVIDIA imposta \"Modalità di gestione energetica\" su \"Prediligi prestazioni massime\" per questo gioco." };
            causes.Add(new("La GPU ha ridotto la frequenza", $"Da circa {gpuClockBase:0} a {gpuClock:0} MHz per {why}.", 70,
                fixes, hot ? new() { new("Ventole GPU +10%", "fans:gpu") } : null));
        }

        // ---- CPU heat / clocks ----
        var cpuTemp = Max(w.Select(s => s.State?.CpuTemp));
        if (cpuTemp >= 90)
            causes.Add(new("CPU molto calda", $"La CPU ha raggiunto {cpuTemp:0}°: vicino a questa soglia riduce la frequenza.", 65,
                new()
                {
                    "Alza le ventole della CPU nel profilo del gioco (pulsante qui sotto).",
                    "Controlla che il dissipatore sia ben fissato e che la pasta termica non sia secca.",
                    "Sui Ryzen X3D le temperature alte sono comuni: nel BIOS, PBO con Curve Optimizer negativo abbassa la temperatura senza perdere prestazioni (da fare con cautela).",
                },
                new() { new("Ventole CPU +10%", "fans:cpu") }));
        var cpuClock = Min(w.Select(s => s.State?.Extra?.CpuClock));
        var cpuClockBase = Median(before.Select(s => s.State?.Extra?.CpuClock));
        if (cpuClock > 0 && cpuClockBase > 0 && cpuClock < cpuClockBase * 0.85)
            causes.Add(new("La CPU ha ridotto la frequenza", $"Da circa {cpuClockBase:0} a {cpuClock:0} MHz.", 55,
                new()
                {
                    "Usa la combinazione di risparmio energia \"Bilanciato\" o \"Prestazioni elevate\" (evita \"Risparmio energia\").",
                    cpuTemp >= 85 ? "La temperatura è alta: alza le ventole della CPU." : "Se succede spesso, aggiorna i driver chipset AMD.",
                },
                new() { new("Risparmio energia", "uri:ms-settings:powersleep") }));

        // ---- memory ----
        var vram = Max(w.Select(s => s.State?.Extra?.VramUsedMb));
        var vramTot = Max(w.Select(s => s.State?.Extra?.VramTotalMb));
        if (vram > 0 && vramTot > 0 && vram >= vramTot * 0.95)
            causes.Add(new("VRAM quasi piena", $"{vram:0} MB su {vramTot:0} MB: il gioco deve spostare dati tra memoria video e RAM.", 75,
                new()
                {
                    "Abbassa la qualità delle texture di un livello: è l'impostazione che usa più VRAM.",
                    "Riduci la risoluzione o attiva DLSS.",
                    "Chiudi browser e app con accelerazione hardware (usano VRAM anche in background).",
                }));

        var ramUsed = Max(w.Select(s => s.State?.Extra?.RamUsedGb));
        var ramTot = Max(w.Select(s => s.State?.Extra?.RamTotalGb));
        if (ramUsed > 0 && ramTot > 0 && (ramTot - ramUsed < 1.5 || ramUsed >= ramTot * 0.92))
            causes.Add(new("RAM quasi esaurita", $"{ramUsed:0.0} GB su {ramTot:0.0} GB: Windows sposta dati su disco.", 75,
                new()
                {
                    "Chiudi i programmi aperti, soprattutto browser con molte schede.",
                    "Disattiva l'avvio automatico dei programmi che non usi.",
                    "Se capita spesso, valuta più RAM.",
                },
                new() { new("App all'avvio", "uri:ms-settings:startupapps") }));

        // ---- focus ----
        var game = _measuredPid;
        if (w.Any(s => s.ForegroundPid != 0 && s.ForegroundPid != game))
            causes.Add(new("Cambio di finestra", "Un'altra finestra o una notifica è passata in primo piano in quel momento.", 50,
                new()
                {
                    "Attiva \"Non disturbare\" durante i giochi (Windows lo può fare in automatico quando un gioco è a schermo intero).",
                    "Disattiva le notifiche a comparsa di Discord, Steam e degli overlay che non usi.",
                },
                new() { new("Notifiche e Non disturbare", "uri:ms-settings:notifications") }));

        if (causes.Count == 0)
            causes.Add(new("Nessuna causa evidente dai sensori",
                isDrop
                    ? "Sistema tranquillo: il calo dipende probabilmente dalla scena (più auto, effetti o meteo) o dal motore del gioco."
                    : "Sistema tranquillo: probabile caricamento interno del gioco (shader, risorse) o un limite del motore. Se succede sempre nello stesso punto è il gioco.",
                10,
                new()
                {
                    capTip,
                    "Pannello di controllo NVIDIA → Dimensione della cache shader → \"Illimitata\".",
                    "Su Steam: Proprietà del gioco → File installati → Verifica integrità dei file.",
                    "Aggiorna il driver NVIDIA e il gioco all'ultima versione.",
                }));
        return causes.OrderByDescending(c => c.Weight).ToList();
    }

    /// <summary>Frame-rate cap a bit below the typical minimum of the last ~40 s, rounded to 5.</summary>
    private int? SuggestedCap()
    {
        var f = _samples.Where(s => s.Fps > 20).Select(s => s.Fps!.Value).OrderBy(v => v).ToList();
        if (f.Count < 20) return null;
        var p10 = f[(int)(f.Count * 0.1)];
        var cap = (int)(Math.Floor(p10 * 0.95 / 5) * 5);
        return cap >= 30 ? cap : null;
    }

    /// <summary>Practical advice for the programs that most often steal CPU from games.</summary>
    private static (List<string>, List<FixAction>) BackgroundAdvice(string name)
    {
        var n = name.ToLowerInvariant();
        if (n is "msmpeng" or "mpdefendercoreservice" or "nissrv")
            return (new() { "È Microsoft Defender che scansiona i file. Aggiungi la cartella del gioco (e quella di Steam) alle esclusioni: Sicurezza di Windows → Protezione da virus e minacce → Gestisci impostazioni → Esclusioni." },
                new() { new("Apri le esclusioni di Defender", "uri:windowsdefender://threatsettings") });
        if (n is "tiworker" or "trustedinstaller" or "wuauserv" or "usocoreworker" or "musnotification" or "mousocoreworker")
            return (new() { "È Windows Update che installa aggiornamenti. Imposta l'orario di attività per non farlo lavorare mentre giochi, o mettilo in pausa per qualche giorno." },
                new() { new("Windows Update", "uri:ms-settings:windowsupdate") });
        if (n is "searchindexer" or "searchprotocolhost" or "searchfilterhost")
            return (new() { "È l'indicizzazione di Windows. Escludi dalla ricerca le cartelle dei giochi e i dischi di archivio." },
                new() { new("Impostazioni di ricerca", "uri:ms-settings:cortana-windowssearch") });
        if (n is "onedrive" or "dropbox" or "googledrivefs")
            return (new() { $"È {name} che sincronizza file. Sospendi la sincronizzazione mentre giochi (clic sull'icona nell'area di notifica → Sospendi)." }, new());
        if (n is "steam" or "steamwebhelper" or "steamservice")
            return (new() { "È Steam: probabilmente sta scaricando o aggiornando. Impostazioni di Steam → Download → disattiva \"Consenti download durante il gioco\"." }, new());
        if (n.StartsWith("nvcontainer") || n.Contains("nvidia share") || n == "nvidia overlay" || n.StartsWith("nvidia"))
            return (new() { "È un componente NVIDIA (overlay o registrazione istantanea). Se non registri le partite, disattiva l'overlay e la registrazione istantanea nell'app NVIDIA." }, new());
        if (n is "chrome" or "msedge" or "firefox" or "opera" or "brave")
            return (new() { $"È il browser ({name}): video e schede aperte usano CPU anche in background. Chiudilo durante la gara o disattiva l'accelerazione hardware se lasci video aperti." }, new());
        if (n is "discord")
            return (new() { "È Discord: disattiva l'overlay in gioco e, se non serve, l'accelerazione hardware (Impostazioni → Avanzate)." }, new());
        if (n is "gcc" or "gigabyteupdateservice" or "rgbfusion" or "easytune")
            return (new() { "È il software Gigabyte: GameFans fa già il suo lavoro, puoi chiuderlo e toglierlo dall'avvio automatico." },
                new() { new("App all'avvio", "uri:ms-settings:startupapps") });
        if (n is "simhub" or "crewchief" or "lmu companion" or "lmucompanion")
            return (new() { $"È {name}, un programma per il simracing: se non ti serve in questa sessione chiudilo; altrimenti riduci la frequenza di aggiornamento dei dati nelle sue impostazioni." }, new());
        return (new() { $"Chiudi {name} mentre giochi, o impediscigli di partire con Windows se non ti serve." },
            new() { new("App all'avvio", "uri:ms-settings:startupapps") });
    }

    private StutterSnapshot Snapshot(DateTime from, DateTime to)
    {
        var w = Window(from, to);
        var top = w.SelectMany(s => s.TopProcs).OrderByDescending(p => p.Cpu).FirstOrDefault();
        var disk = Max(w.Select(s => s.State?.Extra?.DiskActivity));
        return new StutterSnapshot(
            Min(w.Select(s => s.Fps)), Max(w.Select(s => s.State?.GpuLoad)), Max(w.Select(s => s.State?.CpuLoad)),
            Max(w.Select(s => s.State?.Extra?.CpuMaxCoreLoad)), Max(w.Select(s => s.State?.GpuTemp)), Max(w.Select(s => s.State?.CpuTemp)),
            Min(w.Select(s => s.State?.Extra?.GpuClock)), Min(w.Select(s => s.State?.Extra?.CpuClock)), Max(w.Select(s => s.State?.Extra?.GpuPowerPercent)),
            Max(w.Select(s => s.State?.Extra?.VramUsedMb)), Max(w.Select(s => s.State?.Extra?.VramTotalMb)),
            Max(w.Select(s => s.State?.Extra?.RamUsedGb)), Max(w.Select(s => s.State?.Extra?.RamTotalGb)),
            disk, w.Where(s => s.State?.Extra?.DiskActivity == disk).Select(s => s.State?.Extra?.BusiestDisk).FirstOrDefault(),
            top.Name, top.Name != null ? Math.Round(top.Cpu, 1) : null);
    }

    private void Emit(StutterEvent e)
    {
        lock (_gate)
        {
            _events.Add(e);
            if (_events.Count > MaxEvents) _events.RemoveRange(0, _events.Count - MaxEvents);
        }
        Log.Write($"{(e.Kind == "drop" ? "Calo FPS" : "Scatto")} in {e.Game}: {e.Summary} · {string.Join(", ", e.Causes.Select(c => c.Title))}");
        Save();
        Detected?.Invoke(e);
    }

    private void Save()
    {
        try
        {
            List<StutterEvent> copy;
            lock (_gate) copy = _events.ToList();
            Directory.CreateDirectory(SettingsStore.Dir);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(copy, Json.Options));
        }
        catch (Exception ex) { Log.Write("Salvataggio registro scatti: " + ex.Message); }
    }

    public void Dispose() => _procs.Dispose();
}

/// <summary>
/// CPU use of every process, sampled once a second on a low-priority thread,
/// only while a game is being measured.
/// </summary>
public sealed class ProcessCpuSampler : IDisposable
{
    private readonly Thread _thread;
    private volatile bool _running = true;
    private volatile List<(int Pid, string Name, double Cpu)> _last = new();
    private readonly Dictionary<int, (TimeSpan Cpu, DateTime At)> _prev = new();

    public volatile bool Active;
    /// <summary>Sample every 3 s instead of every second.</summary>
    public volatile bool Lite;

    public ProcessCpuSampler()
    {
        _thread = new Thread(Loop) { IsBackground = true, Name = "ProcessCpu", Priority = ThreadPriority.BelowNormal };
        _thread.Start();
    }

    private static readonly HashSet<string> Ignore = new(StringComparer.OrdinalIgnoreCase) { "Idle", "System", "GameFans", "msedgewebview2" };

    private void Loop()
    {
        var cores = Environment.ProcessorCount;
        while (_running)
        {
            Thread.Sleep(Lite ? 3000 : 1000);
            if (!Active) { _prev.Clear(); _last = new(); continue; }
            var now = DateTime.UtcNow;
            var list = new List<(int, string, double)>();
            var seen = new HashSet<int>();
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    if (Ignore.Contains(p.ProcessName)) continue;
                    var cpu = p.TotalProcessorTime;
                    seen.Add(p.Id);
                    if (_prev.TryGetValue(p.Id, out var prev))
                    {
                        var pct = (cpu - prev.Cpu).TotalMilliseconds / (now - prev.At).TotalMilliseconds / cores * 100;
                        if (pct >= 1) list.Add((p.Id, p.ProcessName, pct));
                    }
                    _prev[p.Id] = (cpu, now);
                }
                catch { }
                finally { p.Dispose(); }
            }
            foreach (var gone in _prev.Keys.Where(k => !seen.Contains(k)).ToList()) _prev.Remove(gone);
            _last = list.OrderByDescending(x => x.Item3).Take(5).ToList();
        }
    }

    /// <summary>Busiest processes of the last second, excluding the game (all its processes with the same name).</summary>
    public List<(string Name, double Cpu)> Top(int excludePid, string? excludeName) =>
        _last.Where(p => p.Pid != excludePid && !string.Equals(p.Name, excludeName, StringComparison.OrdinalIgnoreCase))
             .Select(p => (p.Name, p.Cpu)).ToList();

    public void Dispose() => _running = false;
}
