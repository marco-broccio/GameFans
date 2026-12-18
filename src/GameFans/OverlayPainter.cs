using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Text.RegularExpressions;
using GameFans.Core;

namespace GameFans;

/// <summary>Everything the overlay can show. Missing values are drawn as "—".</summary>
public sealed record OverlayData
{
    public double? GpuTemp { get; init; }
    public double? GpuLoad { get; init; }
    public double? GpuClock { get; init; }
    public double? GpuMemClock { get; init; }
    public double? VramUsedMb { get; init; }
    public double? GpuPowerW { get; init; }
    public double? GpuPowerPct { get; init; }
    public double? GpuFanPct { get; init; }
    public double? CpuTemp { get; init; }
    public double? CpuLoad { get; init; }
    public double? CpuClock { get; init; }
    public double? CpuPowerW { get; init; }
    public double? RamUsedGb { get; init; }
    public double? GameRamMb { get; init; }
    public double? Fps { get; init; }
    public double? FpsMin { get; init; }
    public double? FrameTimeMs { get; init; }
    public double[] FrameTimes { get; init; } = Array.Empty<double>();
    /// <summary>Presentation time of each frame (ms) and where the graph ends: the graph scrolls in real time.</summary>
    public double[] FrameStamps { get; init; } = Array.Empty<double>();
    public double GraphEndMs { get; init; }
    public string GpuName { get; init; } = "GPU";
    public string CpuName { get; init; } = "CPU";
}

/// <summary>
/// Draws the overlay in two layouts. Every value has a slot sized on its widest possible text
/// and the font size depends only on the settings, so nothing moves when numbers change.
/// </summary>
public static class OverlayPainter
{
    private sealed record Val(string Text, string Template, string Unit, Color Color, bool Glow = false);
    private sealed record Item(string Label, List<Val> Values, bool Bracket = false);
    private sealed record Section(string Short, string Title, Color Accent, List<Item> Items);

    private static readonly Color GpuAccent = Color.FromArgb(255, 70, 150);
    private static readonly Color CpuAccent = Color.FromArgb(0, 229, 255);
    private static readonly Color FpsAccent = Color.FromArgb(120, 255, 170);
    private static readonly Color White = Color.FromArgb(245, 248, 255);
    private static readonly Color Muted = Color.FromArgb(150, 160, 190);
    private static readonly Color Amber = Color.FromArgb(255, 200, 90);

    private static string Font1 => FontExists("Bahnschrift SemiBold") ? "Bahnschrift SemiBold" : "Segoe UI Semibold";
    private static readonly Dictionary<string, bool> FontCache = new();
    private static bool FontExists(string name)
    {
        lock (FontCache)
        {
            if (FontCache.TryGetValue(name, out var ok)) return ok;
            using var f = new Font(name, 10);
            return FontCache[name] = string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase);
        }
    }

    public static Color TempColor(double? t) => t switch
    {
        null => Muted,
        < 60 => Color.FromArgb(0, 229, 255),
        < 75 => Color.FromArgb(61, 220, 151),
        < 85 => Color.FromArgb(255, 176, 32),
        _ => Color.FromArgb(255, 77, 94),
    };

    private static string N(double? v, int decimals = 0) =>
        v is null ? "—" : decimals == 0 ? Math.Round(v.Value).ToString("0") : v.Value.ToString("0." + new string('0', decimals));

    public static string ShortGpu(string name) =>
        Regex.Replace(name, @"\b(NVIDIA|GeForce|AMD|Radeon|Intel\(R\)|Graphics)\b", "", RegexOptions.IgnoreCase).Trim();

    public static string ShortCpu(string name) =>
        Regex.Replace(name, @"\b(AMD|Intel\(R\)|Core\(TM\)|Processor|CPU|\d+-Core)\b|@.*$", "", RegexOptions.IgnoreCase).Replace("  ", " ").Trim();

    private static List<Section> Build(OverlaySettings c, OverlayData d)
    {
        var gpu = new List<Item>();
        if (c.ShowGpuLoad) gpu.Add(new("Utilizzo", new() { new(N(d.GpuLoad), "100", "%", White) }));
        if (c.ShowGpuTemp) gpu.Add(new("Temperatura", new() { new(N(d.GpuTemp), "88", "°", TempColor(d.GpuTemp), true) }));
        if (c.ShowVram) gpu.Add(new("VRAM", new() { new(N(d.VramUsedMb), "88888", "MB", White) }));
        if (c.ShowGpuClock) gpu.Add(new("Frequenza", new() { new(N(d.GpuClock), "8888", "MHz", White) }));
        if (c.ShowGpuMemClock) gpu.Add(new("Freq. memoria", new() { new(N(d.GpuMemClock), "88888", "MHz", White) }));
        if (c.ShowGpuPower)
        {
            var v = new List<Val>();
            if (d.GpuPowerPct != null) v.Add(new(N(d.GpuPowerPct), "100", "%", White));
            v.Add(new(N(d.GpuPowerW, 1), "888.8", "W", White));
            gpu.Add(new("Potenza", v));
        }
        if (c.ShowGpuFan) gpu.Add(new("Ventola", new() { new(N(d.GpuFanPct), "100", "%", White) }));

        var cpu = new List<Item>();
        if (c.ShowCpuLoad) cpu.Add(new("Utilizzo", new() { new(N(d.CpuLoad), "100", "%", White) }));
        if (c.ShowCpuTemp) cpu.Add(new("Temperatura", new() { new(N(d.CpuTemp), "88", "°", TempColor(d.CpuTemp), true) }));
        if (c.ShowCpuClock) cpu.Add(new("Frequenza", new() { new(N(d.CpuClock), "8888", "MHz", White) }));
        if (c.ShowCpuPower) cpu.Add(new("Potenza", new() { new(N(d.CpuPowerW, 1), "888.8", "W", White) }));
        if (c.ShowRam) cpu.Add(new("RAM", new() { new(N(d.RamUsedGb, 1), "88.8", "GB", White) }));
        if (c.ShowGameRam) cpu.Add(new("RAM gioco", new() { new(N(d.GameRamMb), "88888", "MB", White) }));

        var fps = new List<Item>();
        if (c.ShowFps)
            fps.Add(c.ShowFpsMin
                ? new("FPS", new() { new(N(d.Fps), "888", "", White, true), new(N(d.FpsMin), "888", "", Amber, true) }, Bracket: true)
                : new("FPS", new() { new(N(d.Fps), "888", "", White, true) }));
        if (c.ShowFrameTime) fps.Add(new("Frametime", new() { new(N(d.FrameTimeMs, 1), "88.8", "ms", White) }));

        var list = new List<Section>();
        if (gpu.Count > 0) list.Add(new("GPU", ShortGpu(d.GpuName), GpuAccent, gpu));
        if (cpu.Count > 0) list.Add(new("CPU", ShortCpu(d.CpuName), CpuAccent, cpu));
        if (fps.Count > 0) list.Add(new("FPS", "FPS", FpsAccent, fps));
        return list;
    }

    private static bool IsPanel(OverlaySettings c) => c.Layout == "panel";

    /// <summary>Window size for these settings. Depends only on the settings, never on the values.</summary>
    public static Size PreferredSize(OverlaySettings c)
    {
        var w = Math.Clamp(c.Width, 60, 1200);
        var h = Math.Clamp(c.Height, 16, 300);
        if (!IsPanel(c)) return new Size(w, c.ShowGraph ? (int)(h * 1.55f) : h);

        var sections = Build(c, new OverlayData());
        var rows = sections.Sum(s => s.Items.Count);
        var headers = c.ShowNames ? sections.Count(s => s.Short != "FPS") : 0;
        var total = h * 0.5f                              // top + bottom padding
                    + rows * h
                    + headers * h * 1.1f
                    + Math.Max(0, sections.Count - 1) * h * 0.35f
                    + (c.ShowGraph ? h * 2.1f : 0);
        if (rows == 0 && !c.ShowGraph) total = h * 1.5f;
        return new Size(w, (int)Math.Ceiling(total) + Shadow(c));
    }

    private static int Shadow(OverlaySettings c) => (int)Math.Round(Math.Clamp(c.Depth, 0, 100) / 100.0 * 6);

    /// <summary>Draws the overlay (global opacity is applied by the window).</summary>
    public static Bitmap Render(OverlaySettings c, OverlayData d, int width, int height)
    {
        var bmp = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        g.Clear(Color.Transparent);
        var body = DrawPanel(g, c, width, height);
        var sections = Build(c, d);
        if (IsPanel(c)) DrawPanelLayout(g, c, d, sections, body);
        else DrawRowLayout(g, c, d, sections, body);
        return bmp;
    }

    // ---------- background ----------

    private static RectangleF DrawPanel(Graphics g, OverlaySettings c, int width, int height)
    {
        var depth = Math.Clamp(c.Depth, 0, 100) / 100.0;
        var shadow = Shadow(c);
        var body = new RectangleF(1, 1, width - 2 - shadow, height - 2 - shadow);
        var radius = Math.Min(Math.Min(body.Height, body.Width) / 2f, 14f);

        if (depth <= 0.01)
        {
            // Almost invisible fill so the whole overlay can still be grabbed with the mouse.
            using var hit = new SolidBrush(Color.FromArgb(1, 0, 0, 0));
            g.FillRectangle(hit, 0, 0, width, height);
            return body;
        }

        for (var i = shadow; i >= 1; i--)
        {
            using var sp = RoundRect(new RectangleF(body.X + i, body.Y + i, body.Width, body.Height), radius);
            using var sb = new SolidBrush(Color.FromArgb((int)(18 * depth), 0, 0, 0));
            g.FillPath(sb, sp);
        }
        using var path = RoundRect(body, radius);
        using (var fill = new LinearGradientBrush(body, Color.FromArgb((int)(60 + 170 * depth), 26, 30, 48),
                   Color.FromArgb((int)(60 + 180 * depth), 10, 12, 22), LinearGradientMode.Vertical))
            g.FillPath(fill, path);
        using (var borderBrush = new LinearGradientBrush(body, Color.FromArgb((int)(60 + 170 * depth), 0, 229, 255),
                   Color.FromArgb((int)(60 + 170 * depth), 255, 46, 136), LinearGradientMode.Horizontal))
        using (var border = new Pen(borderBrush, 1.4f))
            g.DrawPath(border, path);
        using (var hl = new Pen(Color.FromArgb((int)(50 * depth), 255, 255, 255), 1f))
            g.DrawLine(hl, body.X + radius, body.Y + 1.5f, body.Right - radius, body.Y + 1.5f);
        return body;
    }

    // ---------- text helpers ----------

    private static readonly StringFormat Fmt = CreateFormat();
    private static StringFormat CreateFormat()
    {
        var f = (StringFormat)StringFormat.GenericTypographic.Clone();
        f.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces;
        return f;
    }

    private static float W(Graphics g, string s, Font f) => s.Length == 0 ? 0 : g.MeasureString(s, f, int.MaxValue, Fmt).Width;

    /// <summary>Top of the text box for a font so that its baseline sits at <paramref name="baseline"/>.</summary>
    private static float TopFor(Font f, float baseline) => baseline - f.Size * 0.87f;

    private static void Text(Graphics g, string s, Font f, Color color, float x, float y, bool glow, bool outline)
    {
        if (s.Length == 0) return;
        // Winding fill: Bahnschrift builds glyphs like "4" from overlapping strokes.
        using var gp = new GraphicsPath(FillMode.Winding);
        gp.AddString(s, f.FontFamily, (int)f.Style, f.Size, new PointF(x, y), Fmt);
        if (outline)
        {
            using var o = new Pen(Color.FromArgb(210, 0, 0, 0), Math.Max(2f, f.Size / 6f)) { LineJoin = LineJoin.Round };
            g.DrawPath(o, gp);
        }
        else if (glow && color != White)
        {
            foreach (var (w, a) in new[] { (f.Size * 0.32f, 28), (f.Size * 0.16f, 50) })
            {
                using var halo = new Pen(Color.FromArgb(a, color), w) { LineJoin = LineJoin.Round };
                g.DrawPath(halo, gp);
            }
        }
        using var b = new SolidBrush(color);
        g.FillPath(b, gp);
    }

    /// <summary>
    /// Font sets are cached by size: the overlay is drawn up to 60 times a second at the same size,
    /// and creating five GDI+ fonts per frame (several times while fitting the text) was pure waste.
    /// Everything is drawn on the UI thread; the lock only protects the preview.
    /// </summary>
    private sealed class Fonts
    {
        private static readonly Dictionary<float, Fonts> Cache = new();
        public static Fonts Get(float size)
        {
            size = MathF.Round(size, 2);
            lock (Cache)
            {
                if (Cache.TryGetValue(size, out var f)) return f;
                // Sizes change only when the settings do: keep a few, then start over.
                if (Cache.Count >= 24) { foreach (var old in Cache.Values) old.Dispose(); Cache.Clear(); }
                return Cache[size] = new Fonts(size);
            }
        }

        public readonly Font Big, Unit, Label, Title, Header;
        private Fonts(float size)
        {
            Big = new Font(Font1, size, FontStyle.Regular, GraphicsUnit.Pixel);
            Unit = new Font(Font1, size * 0.55f, FontStyle.Regular, GraphicsUnit.Pixel);
            Label = new Font(Font1, size * 0.5f, FontStyle.Regular, GraphicsUnit.Pixel);
            Title = new Font(Font1, size * 0.72f, FontStyle.Regular, GraphicsUnit.Pixel);
            Header = new Font(Font1, size * 0.88f, FontStyle.Regular, GraphicsUnit.Pixel);
        }
        private void Dispose() { Big.Dispose(); Unit.Dispose(); Label.Dispose(); Title.Dispose(); Header.Dispose(); }
    }

    /// <summary>Width of an item's values (number slots + units), from templates only.</summary>
    private static float ValuesWidth(Graphics g, Item it, Fonts f)
    {
        var gap = f.Big.Size * 0.22f;
        if (it.Bracket)
            return W(g, "(", f.Unit) + W(g, it.Values[0].Template, f.Big) + W(g, "-", f.Unit) + W(g, it.Values[1].Template, f.Big) + W(g, ")", f.Unit) + gap * 0.5f;
        float w = 0;
        foreach (var v in it.Values) w += W(g, v.Template, f.Big) + (v.Unit.Length > 0 ? gap * 0.25f + W(g, v.Unit, f.Unit) : 0) + gap;
        return w - gap;
    }

    /// <summary>Draws an item's values from x (slots right-aligned), on the given baseline.</summary>
    private static void DrawValues(Graphics g, Item it, Fonts f, float x, float baseline, bool outline)
    {
        var gap = f.Big.Size * 0.22f;
        var bigTop = TopFor(f.Big, baseline);
        var unitTop = TopFor(f.Unit, baseline);
        if (it.Bracket)
        {
            Text(g, "(", f.Unit, Muted, x, unitTop, false, outline); x += W(g, "(", f.Unit);
            var s0 = W(g, it.Values[0].Template, f.Big);
            Text(g, it.Values[0].Text, f.Big, it.Values[0].Color, x + s0 - W(g, it.Values[0].Text, f.Big), bigTop, true, outline); x += s0;
            Text(g, "-", f.Unit, Muted, x, unitTop, false, outline); x += W(g, "-", f.Unit);
            var minW = W(g, it.Values[1].Text, f.Big);
            Text(g, it.Values[1].Text, f.Big, it.Values[1].Color, x, bigTop, true, outline);
            // The closing bracket hugs the minimum; its slot stays reserved.
            Text(g, ")", f.Unit, Muted, x + minW + f.Big.Size * 0.04f, unitTop, false, outline);
            return;
        }
        foreach (var v in it.Values)
        {
            var slot = W(g, v.Template, f.Big);
            Text(g, v.Text, f.Big, v.Color, x + slot - W(g, v.Text, f.Big), bigTop, v.Glow, outline);
            x += slot;
            if (v.Unit.Length > 0)
            {
                x += gap * 0.25f;
                // ° sits high like a superscript, other units on the baseline.
                Text(g, v.Unit, f.Unit, v.Unit == "°" ? v.Color : Muted, x, v.Unit == "°" ? bigTop : unitTop, false, outline);
                x += W(g, v.Unit, f.Unit);
            }
            x += gap;
        }
    }

    // ---------- row layout ----------

    private static void DrawRowLayout(Graphics g, OverlaySettings c, OverlayData d, List<Section> sections, RectangleF body)
    {
        var outline = c.Depth < 40;
        var textH = c.ShowGraph ? body.Height / 1.55f : body.Height;
        var area = new RectangleF(body.X, body.Y, body.Width, textH);

        if (sections.Count == 0)
        {
            var ff = Fonts.Get(area.Height * 0.5f);
            Text(g, "GameFans", ff.Label, CpuAccent, area.X + area.Height * 0.4f, TopFor(ff.Label, area.Y + area.Height * 0.62f), false, outline);
        }
        else
        {
            float Total(Graphics gr, Fonts f)
            {
                var gap = f.Big.Size * 0.22f;
                float t = 0;
                for (var i = 0; i < sections.Count; i++)
                {
                    if (i > 0) t += f.Big.Size * 1.1f;   // separator
                    t += W(gr, sections[i].Short, f.Label) + gap;
                    t += sections[i].Items.Sum(it => ValuesWidth(gr, it, f) + gap * 1.2f) - gap * 1.2f;
                }
                return t;
            }

            var size = area.Height * 0.60f;
            float total;
            while (true)
            {
                var test = Fonts.Get(size);
                total = Total(g, test);
                if (total <= area.Width - area.Height * 0.45f || size <= 8) break;
                size *= 0.94f;
            }

            var f = Fonts.Get(size);
            var gapW = size * 0.22f;
            var x = area.X + (area.Width - total) / 2;
            var baseline = area.Y + area.Height / 2 + size * 0.35f;
            for (var i = 0; i < sections.Count; i++)
            {
                var s = sections[i];
                if (i > 0)
                {
                    DrawSeparator(g, x + size * 0.55f, area.Y + area.Height * 0.2f, area.Height * 0.6f);
                    x += size * 1.1f;
                }
                Text(g, s.Short, f.Label, s.Accent, x, TopFor(f.Label, baseline), !outline, outline);
                x += W(g, s.Short, f.Label) + gapW;
                foreach (var it in s.Items)
                {
                    DrawValues(g, it, f, x, baseline, outline);
                    x += ValuesWidth(g, it, f) + gapW * 1.2f;
                }
            }
        }

        if (c.ShowGraph)
        {
            var pad = body.Height * 0.06f + 4;
            DrawGraph(g, d, new RectangleF(body.X + pad * 2, body.Y + textH, body.Width - pad * 4, body.Height - textH - pad), outline, showLabel: false);
        }
    }

    private static void DrawSeparator(Graphics g, float x, float y, float h)
    {
        using var sep = new LinearGradientBrush(new RectangleF(x - 1, y, 2, h), Color.Transparent, Color.Transparent, LinearGradientMode.Vertical)
        {
            InterpolationColors = new ColorBlend
            {
                Colors = new[] { Color.FromArgb(0, 255, 255, 255), Color.FromArgb(90, 255, 255, 255), Color.FromArgb(0, 255, 255, 255) },
                Positions = new[] { 0f, 0.5f, 1f },
            },
        };
        g.FillRectangle(sep, x - 0.75f, y, 1.5f, h);
    }

    // ---------- panel layout ----------

    private static void DrawPanelLayout(Graphics g, OverlaySettings c, OverlayData d, List<Section> sections, RectangleF body)
    {
        var outline = c.Depth < 40;
        var rowH = (float)Math.Clamp(c.Height, 16, 300);
        var padX = rowH * 0.45f;
        var inner = body.Width - padX * 2;

        // Font size from templates only: widest label + widest values must fit.
        var size = rowH * 0.62f;
        while (true)
        {
            var test = Fonts.Get(size);
            var labelW = sections.SelectMany(s => s.Items.Select(it => W(g, c.ShowNames || s.Short == "FPS" ? it.Label : $"{s.Short} {it.Label}", test.Title))).DefaultIfEmpty(0).Max();
            var valuesW = sections.SelectMany(s => s.Items).Select(it => ValuesWidth(g, it, test)).DefaultIfEmpty(0).Max();
            var titleW = c.ShowNames ? sections.Where(s => s.Short != "FPS").Select(s => W(g, s.Title, test.Header)).DefaultIfEmpty(0).Max() : 0;
            if ((Math.Max(labelW + size * 0.8f + valuesW, titleW) <= inner) || size <= 7) break;
            size *= 0.94f;
        }

        var f = Fonts.Get(size);
        var y = body.Y + rowH * 0.25f;
        for (var si = 0; si < sections.Count; si++)
        {
            var s = sections[si];
            if (si > 0)
            {
                using var line = new Pen(Color.FromArgb(40, 255, 255, 255), 1);
                g.DrawLine(line, body.X + padX, y + rowH * 0.17f, body.Right - padX, y + rowH * 0.17f);
                y += rowH * 0.35f;
            }
            if (c.ShowNames && s.Short != "FPS")
            {
                var hb = y + rowH * 1.1f / 2 + f.Header.Size * 0.35f;
                Text(g, s.Title, f.Header, s.Accent, body.X + padX, TopFor(f.Header, hb), !outline, outline);
                y += rowH * 1.1f;
            }
            foreach (var it in s.Items)
            {
                var baseline = y + rowH / 2 + size * 0.35f;
                var isFps = it.Label == "FPS";
                var label = c.ShowNames || s.Short == "FPS" ? it.Label : $"{s.Short} {it.Label}";
                // Labels in the section color; FPS slightly brighter.
                var labelColor = isFps ? s.Accent : Color.FromArgb(225, s.Accent);
                Text(g, label, isFps ? f.Header : f.Title, labelColor, body.X + padX, TopFor(isFps ? f.Header : f.Title, baseline), isFps && !outline, outline);
                var vw = ValuesWidth(g, it, f);
                DrawValues(g, it, f, body.Right - padX - vw, baseline, outline);
                y += rowH;
            }
        }

        if (c.ShowGraph)
        {
            y += rowH * 0.1f;
            // With the Frametime row already shown, the graph doesn't repeat the number.
            DrawGraph(g, d, new RectangleF(body.X + padX, y, inner, rowH * 1.8f), outline, showLabel: !c.ShowFrameTime);
        }
    }

    // ---------- frame-time graph ----------

    /// <summary>
    /// Time between frames over the last seconds. A flat line means even frame pacing (smooth);
    /// spikes are frames that took much longer than the others (stutter).
    /// </summary>
    private static void DrawGraph(Graphics g, OverlayData d, RectangleF r, bool outline, bool showLabel)
    {
        if (r.Height < 4 || r.Width < 10) return;
        using var lblFont = new Font(Font1, Math.Max(8f, Math.Min(r.Height * 0.28f, 14f)), FontStyle.Regular, GraphicsUnit.Pixel);
        var plot = r;
        if (showLabel)
        {
            Text(g, "Frametime", lblFont, Muted, r.X, r.Y, false, outline);
            var ms = d.FrameTimeMs is > 0 ? $"{d.FrameTimeMs:0.0} ms" : "— ms";
            Text(g, ms, lblFont, Amber, r.Right - W(g, ms, lblFont), r.Y, false, outline);
            plot = new RectangleF(r.X, r.Y + lblFont.Size * 1.2f, r.Width, r.Height - lblFont.Size * 1.2f);
        }

        var ft = d.FrameTimes;
        var mid = plot.Y + plot.Height * 0.6f;
        if (ft.Length < 3)
        {
            using var idle = new Pen(Color.FromArgb(70, 255, 255, 255), 1.2f);
            g.DrawLine(idle, plot.X, mid, plot.Right, mid);
            return;
        }

        // All frames of the last seconds, grouped into ~1.5 px columns. Each column keeps its
        // slowest frame, so a single stutter is never averaged away.
        var columns = Math.Max(10, (int)(plot.Width / 1.5f));
        double[] samples;
        if (d.FrameStamps.Length >= 3 && d.GraphEndMs > 0)
        {
            // Columns are slices of time, so the graph scrolls smoothly at any refresh rate.
            samples = TimeColumns(d.FrameStamps, d.GraphEndMs, columns, GraphSpanMs);
        }
        else if (ft.Length <= columns) samples = ft;
        else
        {
            samples = new double[columns];
            for (var col = 0; col < columns; col++)
            {
                var from = (int)((long)col * ft.Length / columns);
                var to = (int)((long)(col + 1) * ft.Length / columns);
                var worst = 0.0;
                for (var i = from; i < Math.Max(to, from + 1); i++) worst = Math.Max(worst, ft[i]);
                samples[col] = worst;
            }
        }
        var n = samples.Length;
        if (samples.All(v => v <= 0))
        {
            using var idle = new Pen(Color.FromArgb(70, 255, 255, 255), 1.2f);
            g.DrawLine(idle, plot.X, mid, plot.Right, mid);
            return;
        }
        var sorted = ft.OrderBy(v => v).ToArray();
        var median = sorted[sorted.Length / 2];
        var top = Math.Max(median * 2.2, samples.Max() * 1.05);
        float Y(double v) => (float)(plot.Bottom - Math.Min(1, v / top) * plot.Height);

        using (var baseLine = new Pen(Color.FromArgb(45, 255, 255, 255), 1f) { DashStyle = DashStyle.Dot })
            g.DrawLine(baseLine, plot.X, Y(median), plot.Right, Y(median));

        var step = plot.Width / (n - 1);
        using var normal = new Pen(Color.FromArgb(235, 230, 240, 255), 1.4f) { LineJoin = LineJoin.Round };
        using var spike = new Pen(Color.FromArgb(255, 255, 77, 94), 1.8f) { LineJoin = LineJoin.Round };
        using var shadowPen = new Pen(Color.FromArgb(150, 0, 0, 0), 3f) { LineJoin = LineJoin.Round };
        var pts = samples.Select((v, i) => new PointF(plot.X + i * step, Y(v))).ToArray();
        // Columns without frames (0: before the history starts, after the game stops) are gaps.
        var run = new List<PointF>();
        void FlushRun()
        {
            if (run.Count >= 2)
            {
                var arr = run.ToArray();
                if (outline) g.DrawLines(shadowPen, arr);
                g.DrawLines(normal, arr);
            }
            run.Clear();
        }
        for (var i = 0; i < n; i++)
        {
            if (samples[i] > 0) run.Add(pts[i]);
            else FlushRun();
        }
        FlushRun();
        // A spike: a frame clearly slower than the typical one.
        for (var i = 1; i < pts.Length; i++)
        {
            if (samples[i] > median * 1.6 && samples[i] - median > 3)
            {
                if (samples[i - 1] > 0) g.DrawLine(spike, pts[i - 1], pts[i]);
                if (i + 1 < pts.Length && samples[i + 1] > 0) g.DrawLine(spike, pts[i], pts[i + 1]);
            }
        }
    }

    /// <summary>Seconds of frame history in the graph.</summary>
    private const double GraphSpanMs = 3500;

    /// <summary>
    /// Splits [end - span, end] into columns. Each column holds the slowest frame that ended in it,
    /// or, if none did, the frame still in progress across it (a long stutter spans several columns).
    /// 0 = no data.
    /// </summary>
    private static double[] TimeColumns(double[] t, double end, int columns, double span)
    {
        var res = new double[columns];
        var start = end - span;
        var width = span / columns;
        var j = 1;
        for (var col = 0; col < columns; col++)
        {
            var a = start + col * width;
            var b = a + width;
            if (b <= t[0]) continue;
            while (j < t.Length && t[j] <= a) j++;
            var worst = 0.0;
            var k = j;
            while (k < t.Length && t[k] <= b) { worst = Math.Max(worst, t[k] - t[k - 1]); k++; }
            if (worst == 0 && k < t.Length) worst = t[k] - t[k - 1];
            res[col] = worst;
        }
        return res;
    }

    private static GraphicsPath RoundRect(RectangleF r, float radius)
    {
        var dd = radius * 2;
        var p = new GraphicsPath();
        p.AddArc(r.X, r.Y, dd, dd, 180, 90);
        p.AddArc(r.Right - dd, r.Y, dd, dd, 270, 90);
        p.AddArc(r.Right - dd, r.Bottom - dd, dd, dd, 0, 90);
        p.AddArc(r.X, r.Bottom - dd, dd, dd, 90, 90);
        p.CloseFigure();
        return p;
    }
}
