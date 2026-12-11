using System.Diagnostics;
using Microsoft.Diagnostics.Tracing.Parsers;
using Microsoft.Diagnostics.Tracing.Parsers.Kernel;
using Microsoft.Diagnostics.Tracing.Session;

namespace GameFans.Core;

/// <param name="MaxUs">Longest single DPC or interrupt, in microseconds.</param>
/// <param name="Slow">How many took 500 µs or more.</param>
/// <param name="VerySlow">How many took 1 ms or more.</param>
public sealed record DpcDriver(string File, string Name, string? Advice, double MaxUs, long Count, long Slow, long VerySlow, double TotalMs);

/// <param name="Verdict">"good", "warn" or "bad".</param>
public sealed record DpcReport(int Seconds, string Verdict, double MaxUs, List<DpcDriver> Drivers, string? Error = null);

/// <summary>
/// Times every DPC and interrupt through kernel ETW. While one runs, its processor core does
/// nothing else: a driver that takes too long causes stutters and crackling audio.
/// Needs admin rights. Only reads.
/// </summary>
public static class DpcMonitor
{
    private const string SessionName = "GameFans-DPC";
    private static int _running;

    private sealed class Stats
    {
        public long Count, Slow, VerySlow;
        public double MaxMs, TotalMs;

        public void Add(Stats o)
        {
            Count += o.Count;
            Slow += o.Slow;
            VerySlow += o.VerySlow;
            TotalMs += o.TotalMs;
            MaxMs = Math.Max(MaxMs, o.MaxMs);
        }
    }

    public static DpcReport Measure(int seconds)
    {
        if (Interlocked.Exchange(ref _running, 1) == 1) return Failed("Una misura è già in corso.");
        try
        {
            // Routine addresses are matched to drivers at the end, when every loaded driver is known.
            var routines = new Dictionary<ulong, Stats>();
            var images = new SortedDictionary<ulong, (ulong Size, string Path)>();

            using (var session = new TraceEventSession(SessionName))
            {
                session.BufferSizeMB = 64;
                session.EnableKernelProvider(KernelTraceEventParser.Keywords.DeferedProcedureCalls
                    | KernelTraceEventParser.Keywords.Interrupt | KernelTraceEventParser.Keywords.ImageLoad);

                void Image(ImageLoadTraceData d)
                {
                    // Kernel addresses only: programs' DLLs also show up here.
                    if (d.ImageBase >= 0xFFFF000000000000) images[d.ImageBase] = ((ulong)d.ImageSize, d.FileName);
                }
                void Time(ulong routine, double ms)
                {
                    if (!routines.TryGetValue(routine, out var s)) routines[routine] = s = new Stats();
                    s.Count++;
                    s.TotalMs += ms;
                    s.MaxMs = Math.Max(s.MaxMs, ms);
                    if (ms >= 0.5) s.Slow++;
                    if (ms >= 1) s.VerySlow++;
                }

                var kernel = session.Source.Kernel;
                kernel.ImageDCStart += Image;
                kernel.ImageLoad += Image;
                kernel.ImageDCStop += Image;
                kernel.PerfInfoDPC += d => Time(d.Routine, d.ElapsedTimeMSec);
                kernel.PerfInfoThreadedDPC += d => Time(d.Routine, d.ElapsedTimeMSec);
                kernel.PerfInfoTimerDPC += d => Time(d.Routine, d.ElapsedTimeMSec);
                kernel.PerfInfoISR += d => Time(d.Routine, d.ElapsedTimeMSec);

                using var stop = new System.Threading.Timer(_ => session.Stop(), null, seconds * 1000, Timeout.Infinite);
                session.Source.Process(); // returns when the timer stops the session
            }

            if (routines.Count == 0) return Failed("Windows non ha fornito dati. Riprova.");

            var bases = images.Keys.ToArray();
            var drivers = new Dictionary<string, (string Path, Stats Stats)>(StringComparer.OrdinalIgnoreCase);
            foreach (var (address, stats) in routines)
            {
                var path = "";
                var i = Array.BinarySearch(bases, address);
                if (i < 0) i = ~i - 1; // the driver that starts just below the address
                if (i >= 0 && address < bases[i] + images[bases[i]].Size) path = images[bases[i]].Path;
                var file = path.Length > 0 ? Path.GetFileName(path) : "sconosciuto";
                if (!drivers.TryGetValue(file, out var d)) drivers[file] = d = (path, new Stats());
                d.Stats.Add(stats);
            }

            var list = drivers.OrderByDescending(d => d.Value.Stats.MaxMs).Take(8)
                .Select(d => new DpcDriver(d.Key, Describe(d.Value.Path) ?? d.Key, Advice(d.Key),
                    Math.Round(d.Value.Stats.MaxMs * 1000), d.Value.Stats.Count, d.Value.Stats.Slow,
                    d.Value.Stats.VerySlow, Math.Round(d.Value.Stats.TotalMs, 1)))
                .ToList();

            // A single slow one happens on any PC; several, or a really long one, are felt.
            var max = list[0].MaxUs;
            var verdict = max >= 4000 || drivers.Values.Any(d => d.Stats.VerySlow >= 3) ? "bad"
                : max >= 500 ? "warn" : "good";
            return new DpcReport(seconds, verdict, max, list);
        }
        catch (Exception ex)
        {
            Log.Write("Latenza DPC: " + ex);
            return Failed("Misura non riuscita: " + ex.Message);
        }
        finally { Interlocked.Exchange(ref _running, 0); }
    }

    private static DpcReport Failed(string message) => new(0, "good", 0, new(), message);

    /// <summary>The driver's own description, e.g. "NVIDIA Windows Kernel Mode Driver".</summary>
    private static string? Describe(string path)
    {
        if (path.Length == 0) return null;
        try
        {
            var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            if (path.StartsWith(@"\SystemRoot\", StringComparison.OrdinalIgnoreCase)) path = Path.Combine(windows, path[12..]);
            else if (path.StartsWith(@"\??\")) path = path[4..];
            if (!File.Exists(path)) return null;
            var text = FileVersionInfo.GetVersionInfo(path).FileDescription;
            return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        }
        catch { return null; }
    }

    private static string? Advice(string file)
    {
        var f = file.ToLowerInvariant();
        bool Is(params string[] starts) => starts.Any(f.StartsWith);

        if (Is("nvlddmkm", "amdkmdag", "atikmdag", "igdkmd", "dxgkrnl", "dxgmms"))
            return "È la scheda video: installa l'ultimo driver (meglio con un'installazione pulita) e prova il piano energetico della GPU su \"Prestazioni massime\".";
        if (Is("ndis", "tcpip", "netio", "netwtw", "netwbw", "rt640", "rtwlan", "e1d", "e1i", "e2f", "mtkw", "killer"))
            return "È la rete: aggiorna il driver della scheda di rete o Wi-Fi dal sito del produttore e disattiva il suo risparmio energetico.";
        if (Is("storport", "stornvme", "storahci", "iastor"))
            return "È il disco: aggiorna i driver del chipset e il firmware dell'SSD.";
        if (Is("usbport", "usbxhci", "usbhub", "ucx01000", "hidusb", "hidclass"))
            return "È l'USB: prova a scollegare una periferica alla volta e aggiorna i driver del chipset.";
        if (Is("portcls", "hdaudbus", "rtkvhd", "usbaudio", "nvhda", "ks.sys"))
            return "È l'audio: aggiorna il driver audio dal sito della scheda madre.";
        if (Is("acpi.sys", "intelppm", "amdppm"))
            return "Riguarda l'alimentazione: aggiorna il BIOS e i driver del chipset.";
        if (Is("wdf01000"))
            return "È un componente di Windows usato da altri driver, spesso di periferiche o software del produttore: chiudi quelli che non ti servono.";
        if (Is("ntoskrnl", "hal.dll", "win32k"))
            return "È Windows stesso: di solito dipende da un altro driver. Aggiorna BIOS, chipset e Windows.";
        return "Cerca un aggiornamento del programma o del dispositivo a cui appartiene questo driver.";
    }
}
