using System.Diagnostics;
using System.Numerics;
using Vortice.D3DCompiler;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace GameFans.Core;

public sealed record StressStatus(
    bool Running, bool Cpu, bool Gpu, int ElapsedSec, int DurationSec,
    double? CpuTemp, double? GpuTemp, double CpuTempMax, double GpuTempMax, double CpuPowerMax, double GpuPowerMax,
    int CpuThreads, int CpuErrors, string GpuAdapter, string? Message,
    string? ProfileName, bool AutoStop, bool FailsafeHit);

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
    private double _cpuTempMax, _gpuTempMax, _cpuPowerMax, _gpuPowerMax;
    private double? _cpuTemp, _gpuTemp;
    private string _adapter = "";
    private string? _message;
    private volatile string? _profileId;
    private string? _profileName;
    private bool _autoStop, _failsafeHit;

    public bool Running => _cts is { IsCancellationRequested: false };

    /// <summary>Profile to apply while the test runs, or null to leave the active one.</summary>
    public string? ProfileOverride => Running ? _profileId : null;

    public StressStatus Status
    {
        get
        {
            lock (_lock)
                return new StressStatus(Running, _cpu, _gpu, (int)_clock.Elapsed.TotalSeconds, _duration,
                    _cpuTemp, _gpuTemp, _cpuTempMax, _gpuTempMax, _cpuPowerMax, _gpuPowerMax,
                    Environment.ProcessorCount, _cpuErrors, _adapter, _message,
                    _profileName, _autoStop, _failsafeHit);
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
            _cpuTemp = cpuTemp; _gpuTemp = gpuTemp;
            _cpuTempMax = _gpuTempMax = _cpuPowerMax = _gpuPowerMax = 0;
            _adapter = ""; _message = null;
            _profileId = profile?.Id; _profileName = profile?.Name;
            _autoStop = autoStop; _failsafeHit = false;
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
            Log.Write($"Stress test fermato: {reason} (max CPU {_cpuTempMax:0}°, GPU {_gpuTempMax:0}°, errori CPU {_cpuErrors})");
        }
    }

    /// <summary>Called at every sensor reading: records the peaks and applies the stop conditions.</summary>
    public void Check(EngineState s, double cpuLimit, double gpuLimit)
    {
        string? stop = null;
        lock (_lock)
        {
            if (!Running) return;
            _cpuTemp = s.CpuTemp; _gpuTemp = s.GpuTemp;
            _cpuTempMax = Math.Max(_cpuTempMax, s.CpuTemp ?? 0);
            _gpuTempMax = Math.Max(_gpuTempMax, s.GpuTemp ?? 0);
            _cpuPowerMax = Math.Max(_cpuPowerMax, s.CpuPower ?? 0);
            _gpuPowerMax = Math.Max(_gpuPowerMax, s.GpuPower ?? 0);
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

    private const string Shader = """
        cbuffer P : register(b0) { uint Iterations; uint3 pad; };
        RWStructuredBuffer<float4> Data : register(u0);
        [numthreads(64, 1, 1)]
        void main(uint3 id : SV_DispatchThreadID)
        {
            float4 v = float4(id.x * 1e-6, 0.3, 0.7, 1.1);
            [loop] for (uint i = 0; i < Iterations; i++)
            {
                v = mad(v, 0.9999, v.yzwx * 0.0001);
                v = mad(v.wxyz, 1.0001, -v * 0.0001);
                v = frac(v) + 0.5;
            }
            Data[id.x] = v;
        }
        """;

    private const int Groups = 4096, Elements = Groups * 64;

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

            var code = Compiler.Compile(Shader, "main", "stress.hlsl", "cs_5_0");
            using var shader = device.CreateComputeShader(code.Span);
            using var data = device.CreateBuffer(new BufferDescription(Elements * 16, BindFlags.UnorderedAccess,
                ResourceUsage.Default, CpuAccessFlags.None, ResourceOptionFlags.BufferStructured, 16));
            using var uav = device.CreateUnorderedAccessView(data);
            using var constants = device.CreateBuffer(new BufferDescription(16, BindFlags.ConstantBuffer));
            // A tiny readback after each batch makes the CPU wait for the GPU, so work never piles up.
            using var probe = device.CreateBuffer(new BufferDescription(16, BindFlags.None, ResourceUsage.Staging, CpuAccessFlags.Read));

            ctx.CSSetShader(shader);
            ctx.CSSetUnorderedAccessView(0, uav);
            ctx.CSSetConstantBuffer(0, constants);

            uint iterations = 64;
            var watch = new Stopwatch();
            while (!token.IsCancellationRequested)
            {
                var p = new[] { iterations, 0u, 0u, 0u };
                ctx.UpdateSubresource(p, constants);
                watch.Restart();
                ctx.Dispatch(Groups, 1, 1);
                ctx.CopySubresourceRegion(probe, 0, 0, 0, 0, data, 0, new Vortice.Mathematics.Box(0, 0, 0, 16, 1, 1));
                ctx.Map(probe, 0, MapMode.Read);
                ctx.Unmap(probe, 0);
                device.DeviceRemovedReason.CheckError();
                // Aim for ~15 ms per batch: full load, far from the driver's 2 s timeout.
                var ms = Math.Max(0.2, watch.Elapsed.TotalMilliseconds);
                iterations = (uint)Math.Clamp(iterations * Math.Clamp(15 / ms, 0.5, 1.5), 16, 200_000);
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
