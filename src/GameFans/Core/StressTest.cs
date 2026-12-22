using System.Diagnostics;
using System.Numerics;
using Vortice.D3DCompiler;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using PrimitiveTopology = Vortice.Direct3D.PrimitiveTopology;

namespace GameFans.Core;

/// <summary>One reading over the test: latest value, first, average and peak.</summary>
public sealed class StressMetric
{
    private double _sum;
    private int _count;
    public double? Now { get; private set; }
    public double? Start { get; private set; }
    public double? Max { get; private set; }
    public double? Avg => _count > 0 ? _sum / _count : null;

    public void Add(double? v)
    {
        Now = v;
        if (v is not > 0) return;   // 0 = sensor not readable
        Start ??= v;
        Max = Math.Max(Max ?? 0, v.Value);
        _sum += v.Value; _count++;
    }

    public StressMetric Copy() => (StressMetric)MemberwiseClone();
}

public sealed record StressPart(
    StressMetric Temp, StressMetric Power, StressMetric Load, StressMetric Clock, StressMetric Hotspot)
{
    public static StressPart New() => new(new(), new(), new(), new(), new());
    public StressPart Copy() => new(Temp.Copy(), Power.Copy(), Load.Copy(), Clock.Copy(), Hotspot.Copy());
}

public sealed record StressFan(string Name, double? Percent, double? Rpm);

public sealed record StressStatus(
    bool Running, bool Cpu, bool Gpu, int ElapsedSec, int DurationSec,
    StressPart CpuStats, StressPart GpuStats, List<StressFan> Fans, List<double?[]> History,
    int CpuThreads, int CpuErrors, string GpuAdapter, string? Message,
    string? ProfileName, bool AutoStop, bool FailsafeHit, double EnergyWh);

/// <summary>
/// Full load on CPU and/or GPU for a limited time. Stops by itself when a temperature can't be read
/// or when the time is up, and, if asked, at the thermal limits set in the app.
/// </summary>
public sealed class StressTest : IDisposable
{
    private readonly object _lock = new();
    private CancellationTokenSource? _cts;
    private readonly List<Thread> _threads = new();
    private readonly Stopwatch _clock = new();
    private bool _cpu, _gpu;
    private int _duration, _cpuErrors, _missingTemp;
    private StressPart _cpuStats = StressPart.New(), _gpuStats = StressPart.New();
    private List<StressFan> _fans = new();
    private readonly List<double?[]> _history = new();   // [seconds, CPU °C, GPU °C]
    private string _adapter = "";
    private string? _message;
    private volatile string? _profileId;
    private string? _profileName;
    private bool _autoStop, _failsafeHit;
    private double _energyWh, _energyAt;   // Wh used so far, and the second of the last reading

    public bool Running => _cts is { IsCancellationRequested: false };

    /// <summary>Profile to apply while the test runs, or null to leave the active one.</summary>
    public string? ProfileOverride => Running ? _profileId : null;

    public StressStatus Status
    {
        get
        {
            lock (_lock)
                return new StressStatus(Running, _cpu, _gpu, (int)_clock.Elapsed.TotalSeconds, _duration,
                    _cpuStats.Copy(), _gpuStats.Copy(), _fans,
                    // At most ~240 points: enough for the chart, light to send every second.
                    _history.Where((_, i) => i % (_history.Count / 240 + 1) == 0).ToList(),
                    Environment.ProcessorCount, _cpuErrors, _adapter, _message,
                    _profileName, _autoStop, _failsafeHit, Math.Round(_energyWh, 2));
        }
    }

    /// <summary>Returns why the test can't start, or null when it started.</summary>
    public string? Start(bool cpu, bool gpu, int minutes, double? cpuTemp, double? gpuTemp,
        Profile? profile, bool autoStop)
    {
        lock (_lock)
        {
            if (Running) return "Un test è già in corso.";
            if (!cpu && !gpu) return "Scegli CPU, GPU o entrambe.";
            // Without a temperature there is no protection: don't load that part.
            if (cpu && cpuTemp is not > 0) return "La temperatura della CPU non è leggibile: senza non posso proteggerla.";
            if (gpu && gpuTemp is not > 0) return "La temperatura della GPU non è leggibile: senza non posso proteggerla.";
            Join();
            _cpu = cpu; _gpu = gpu;
            _duration = Math.Clamp(minutes, 1, 60) * 60;
            _cpuErrors = _missingTemp = 0;
            _cpuStats = StressPart.New(); _gpuStats = StressPart.New();
            _fans = new(); _history.Clear();
            // Starting temperatures: read before the load begins.
            _cpuStats.Temp.Add(cpuTemp); _gpuStats.Temp.Add(gpuTemp);
            _history.Add(new[] { 0, cpuTemp, gpuTemp });
            _adapter = ""; _message = null;
            _profileId = profile?.Id; _profileName = profile?.Name;
            _autoStop = autoStop; _failsafeHit = false;
            _energyWh = _energyAt = 0;
            _cts = new CancellationTokenSource();
            _clock.Restart();
            var token = _cts.Token;
            if (cpu)
                for (var i = 0; i < Environment.ProcessorCount; i++)
                    Run(() => CpuLoad(token), "StressCpu" + i);
            if (gpu) Run(() => GpuLoad(token), "StressGpu");
            Log.Write($"Stress test avviato (CPU={cpu}, GPU={gpu}, {_duration / 60} min, profilo={_profileName ?? "attivo"}, stop a soglia={autoStop})");
            return null;
        }
    }

    private void Run(ThreadStart work, string name)
    {
        // Below normal: the fan control and the window stay responsive.
        var t = new Thread(work) { IsBackground = true, Name = name, Priority = ThreadPriority.BelowNormal };
        _threads.Add(t);
        t.Start();
    }

    public void Stop(string reason)
    {
        lock (_lock)
        {
            if (!Running) return;
            _cts!.Cancel();
            _clock.Stop();
            _message = reason;
            Log.Write($"Stress test fermato: {reason} (max CPU {_cpuStats.Temp.Max:0}°, GPU {_gpuStats.Temp.Max:0}°, errori CPU {_cpuErrors})");
        }
    }

    /// <summary>Called at every sensor reading: records the peaks and applies the stop conditions.</summary>
    public void Check(EngineState s, double cpuLimit, double gpuLimit)
    {
        string? stop = null;
        lock (_lock)
        {
            if (!Running) return;
            _cpuStats.Temp.Add(s.CpuTemp); _gpuStats.Temp.Add(s.GpuTemp);
            _cpuStats.Power.Add(s.CpuPower); _gpuStats.Power.Add(s.GpuPower);
            _cpuStats.Load.Add(s.CpuLoad); _gpuStats.Load.Add(s.GpuLoad);
            _cpuStats.Clock.Add(s.Extra?.CpuClock); _gpuStats.Clock.Add(s.Extra?.GpuClock);
            _gpuStats.Hotspot.Add(s.GpuHotspot);
            _fans = s.Fans.Where(f => !f.Hidden && f.HasTach && (f.Rpm > 0 || f.Percent > 0))
                .Select(f => new StressFan(f.Name, f.Percent, f.Rpm)).ToList();
            _history.Add(new[] { Math.Round(_clock.Elapsed.TotalSeconds), s.CpuTemp, s.GpuTemp });
            var at = _clock.Elapsed.TotalSeconds;
            _energyWh += (s.Power?.WallEstimate ?? 0) * (at - _energyAt) / 3600;
            _energyAt = at;
            _missingTemp = (_cpu && s.CpuTemp is not > 0) || (_gpu && s.GpuTemp is not > 0) ? _missingTemp + 1 : 0;

            _failsafeHit |= s.Failsafe;

            if (_autoStop && _cpu && s.CpuTemp >= cpuLimit) stop = $"CPU a {s.CpuTemp:0}°: raggiunta la soglia critica di {cpuLimit:0}°.";
            else if (_autoStop && _gpu && s.GpuTemp >= gpuLimit) stop = $"GPU a {s.GpuTemp:0}°: raggiunta la soglia critica di {gpuLimit:0}°.";
            else if (_missingTemp >= 5) stop = "Temperatura non più leggibile.";
            else if (_clock.Elapsed.TotalSeconds >= _duration) stop = "Test completato.";
        }
        if (stop != null) Stop(stop);
    }

    // ---------- CPU ----------

    private static float CpuBlock()
    {
        // Vector multiply-add chains: they keep the SIMD units, the hottest part of a core, busy.
        var a = new Vector<float>(1.0001f); var b = new Vector<float>(0.9999f);
        var x0 = Vector<float>.One; var x1 = x0 * 1.1f; var x2 = x0 * 1.2f; var x3 = x0 * 1.3f;
        var x4 = x0 * 1.4f; var x5 = x0 * 1.5f; var x6 = x0 * 1.6f; var x7 = x0 * 1.7f;
        for (var i = 0; i < 200_000; i++)
        {
            x0 = x0 * a * b + b - b; x1 = x1 * a * b + a - a; x2 = x2 * b * a + b - b; x3 = x3 * b * a + a - a;
            x4 = x4 * a * b + b - b; x5 = x5 * a * b + a - a; x6 = x6 * b * a + b - b; x7 = x7 * b * a + a - a;
        }
        return Vector.Sum(x0 + x1 + x2 + x3 + x4 + x5 + x6 + x7);
    }

    private void CpuLoad(CancellationToken token)
    {
        // The same calculation must always give the same result: a difference means an unstable CPU or RAM.
        var expected = BitConverter.SingleToInt32Bits(CpuBlock());
        while (!token.IsCancellationRequested)
            if (BitConverter.SingleToInt32Bits(CpuBlock()) != expected) Interlocked.Increment(ref _cpuErrors);
    }

    // ---------- GPU ----------

    // A graphics load draws far more power than a compute one (measured on an RTX 5070 Ti, 300 W limit:
    // ~290 W against ~205 W): full-screen passes with heavy maths, texture reads and blending.
    private const string VertexCode = """
        float4 main(uint i : SV_VertexID) : SV_Position
        {
            return float4(float2((i << 1) & 2, i & 2) * float2(2, -2) + float2(-1, 1), 0, 1);
        }
        """;

    private const string PixelCode = """
        Texture2D<float4> Source : register(t0);
        SamplerState Wrap : register(s0);
        float4 main(float4 p : SV_Position) : SV_Target
        {
            float4 a = p * 1e-4, b = a + 0.1, c = a + 0.2, d = a + 0.3;
            [unroll] for (uint i = 0; i < 64; i++)
            {
                if ((i & 7) == 0) a += Source.SampleLevel(Wrap, frac(b.xy + p.xy * 0.013), 0) * 0.01;
                a = mad(a, b, c) * 0.5; b = mad(b, c, d) * 0.5; c = mad(c, d, a) + 0.1; d = mad(d, a, b) + 0.1;
            }
            return frac(a + b + c + d) * 0.1;
        }
        """;

    private const int Target = 2048, Source = 4096, InFlight = 3;

    private void GpuLoad(CancellationToken token)
    {
        try
        {
            using var factory = DXGI.CreateDXGIFactory1<IDXGIFactory1>();
            // The card with the most dedicated memory is the gaming GPU, not the integrated one.
            IDXGIAdapter1? best = null;
            for (uint i = 0; factory.EnumAdapters1(i, out var a).Success; i++)
            {
                if ((a.Description1.Flags & AdapterFlags.Software) == 0 &&
                    (best == null || (ulong)a.Description1.DedicatedVideoMemory > (ulong)best.Description1.DedicatedVideoMemory))
                { best?.Dispose(); best = a; }
                else a.Dispose();
            }
            if (best == null) throw new InvalidOperationException("Nessuna scheda video trovata.");
            using var adapter = best;
            lock (_lock) _adapter = adapter.Description1.Description;

            D3D11.D3D11CreateDevice(adapter, DriverType.Unknown, DeviceCreationFlags.None,
                new[] { FeatureLevel.Level_11_0 }, out ID3D11Device? dev).CheckError();
            using var device = dev!;
            using var ctx = device.ImmediateContext;

            using var vertex = device.CreateVertexShader(Compiler.Compile(VertexCode, "main", "stress.hlsl", "vs_5_0").Span);
            using var pixel = device.CreatePixelShader(Compiler.Compile(PixelCode, "main", "stress.hlsl", "ps_5_0").Span);
            // Everything stays off screen: nothing is shown in a window.
            using var target = device.CreateTexture2D(new Texture2DDescription(Format.R16G16B16A16_Float, Target, Target, 1, 1, BindFlags.RenderTarget));
            using var targetView = device.CreateRenderTargetView(target);
            using var source = device.CreateTexture2D(new Texture2DDescription(Format.R8G8B8A8_UNorm, Source, Source, 1, 1, BindFlags.ShaderResource));
            using var sourceView = device.CreateShaderResourceView(source);
            using var sampler = device.CreateSamplerState(SamplerDescription.LinearWrap);
            using var blend = device.CreateBlendState(BlendDescription.Additive);
            var done = new ID3D11Query[InFlight];
            for (var i = 0; i < InFlight; i++) done[i] = device.CreateQuery(new QueryDescription(QueryType.Event));

            ctx.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
            ctx.VSSetShader(vertex);
            ctx.PSSetShader(pixel);
            ctx.PSSetShaderResource(0, sourceView);
            ctx.PSSetSampler(0, sampler);
            ctx.OMSetRenderTargets(targetView);
            ctx.OMSetBlendState(blend);
            ctx.RSSetViewport(0, 0, Target, Target);

            try
            {
                double passes = 1;
                long batch = 0;
                var watch = Stopwatch.StartNew();
                while (!token.IsCancellationRequested)
                {
                    for (var i = 0; i < (int)passes; i++) ctx.Draw(3, 0);
                    ctx.End(done[batch % InFlight]);
                    ctx.Flush();
                    // A few batches stay queued so the GPU never waits; the CPU waits for the oldest one.
                    if (++batch < InFlight) continue;
                    while (!ctx.IsDataAvailable(done[batch % InFlight]) && !token.IsCancellationRequested)
                    {
                        device.DeviceRemovedReason.CheckError();
                        Thread.Sleep(1);
                    }
                    device.DeviceRemovedReason.CheckError();
                    // Aim for ~15 ms per batch: full load, far from the driver's 2 s timeout.
                    var ms = Math.Max(0.2, watch.Elapsed.TotalMilliseconds);
                    watch.Restart();
                    passes = Math.Clamp(passes * Math.Clamp(15 / ms, 0.8, 1.2), 1, 5000);
                }
            }
            finally
            {
                foreach (var q in done) q.Dispose();
            }
        }
        catch (Exception ex)
        {
            Log.Write("Stress GPU: " + ex);
            Stop("Il test della GPU si è interrotto: " + ex.Message);
        }
    }

    private void Join()
    {
        foreach (var t in _threads) t.Join(3000);
        _threads.Clear();
        _cts?.Dispose();
        _cts = null;
    }

    public void Dispose()
    {
        Stop("GameFans chiuso.");
        foreach (var t in _threads.ToArray()) t.Join(1000);
    }
}
