using System.Globalization;
using System.Windows;
using System.Windows.Media;
using PhoneFusion.Core.Concepts;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;
using FlowDirection = System.Windows.FlowDirection;
using Pen = System.Windows.Media.Pen;
using Point = System.Windows.Point;

namespace PhoneFusion.App;

/// <summary>
/// Colours, pens and text for the dashboard's panels.
///
/// The problem: the dashboard redraws its panels up to four times a second for as long as it is open.
/// Built from ordinary controls, every redraw would create and lay out hundreds of text blocks and
/// shapes. Here each panel paints itself in one pass, from brushes and pens made once and frozen, and
/// from pieces of text that are measured once and kept, so a redraw is little more than replaying a
/// list of drawing commands.
///
/// The dashboard is dark only. Its colours are chosen for one dark surface; it does not follow the
/// light/dark switch the other windows honour.
///
/// How colour is used:
///   - text is always one of the three inks, never a series or status colour;
///   - one accent (blue) draws every single-series chart;
///   - the five series colours mean "this file" in the transfer panels and nothing else, in this fixed
///     order, and a sixth file gets the neutral grey, not an invented hue. Every coloured mark also
///     carries the file's number, because two of the five are hard to tell apart for some viewers;
///   - green, amber and red mean ok, degraded and fault and nothing else, and each comes with its own
///     shape (circle, triangle, square) and a word.
/// </summary>
internal static class Con
{
    public static readonly Brush Bg = B("#070B12"), Surface = B("#0B111B"), Raised = B("#111A28"), Line = B("#1C2939"), LineHot = B("#2F4A6B"),
        Grid = B("#172231"), Axis = B("#33455C"), Track = B("#162233"),
        Ink = B("#DDE7F3"), Ink2 = B("#8D9EB3"), Ink3 = B("#5F7087"),
        Accent = B("#338CED"), AccentSoft = B("#33338CED"), AccentMid = B("#80338CED"), AccentFill = B("#1F338CED"),
        Neutral = B("#5F7087"), Ok = B("#0AAC23"), OkSoft = B("#380AAC23"), Warn = B("#FBB315"), Fault = B("#DC3C3D");

    /// <summary>The colours that stand for a file being sent. Fixed order; see the class comment.</summary>
    public static readonly Brush[] Series = [B("#338CED"), B("#E76624"), B("#00A888"), B("#9887EF"), B("#E24D8B")];

    public static Brush SeriesAt(int index) => index >= 0 && index < Series.Length ? Series[index] : Neutral;

    public static readonly Typeface Sans = new(new System.Windows.Media.FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    public static readonly Typeface SansBold = new(new System.Windows.Media.FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    public static readonly Typeface Mono = new(new System.Windows.Media.FontFamily("Cascadia Mono, Consolas, Courier New"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    public static readonly Typeface MonoBold = new(new System.Windows.Media.FontFamily("Cascadia Mono, Consolas, Courier New"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    /// <summary>Set by the window from its monitor; text is laid out for this many pixels per unit.</summary>
    public static double PixelsPerDip { get; set; } = 1;

    private static Brush B(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }

    private static readonly Dictionary<(Brush, double, bool), Pen> Pens = [];

    public static Pen Pen(Brush brush, double thickness = 1, bool dashed = false)
    {
        if (Pens.TryGetValue((brush, thickness, dashed), out var pen)) return pen;
        pen = new Pen(brush, thickness) { StartLineCap = PenLineCap.Flat, EndLineCap = PenLineCap.Flat, LineJoin = PenLineJoin.Round };
        if (dashed) pen.DashStyle = new DashStyle([2, 3], 0);
        pen.Freeze();
        return Pens[(brush, thickness, dashed)] = pen;
    }

    [Flags] public enum T { None = 0, Mono = 1, Bold = 2, Right = 4, Centre = 8 }

    /// <summary>A piece of text laid out once: the glyphs to draw and how wide they are.</summary>
    private sealed record Laid(GlyphRun? Glyphs, double Width, FormattedText? Whole);
    private readonly record struct TextKey(string Text, double Size, T Style, double MaxWidth);
    private static readonly Dictionary<TextKey, Laid> Texts = [];
    private static readonly GlyphTypeface?[] Faces = new GlyphTypeface?[4];
    private static readonly bool[] FaceAsked = new bool[4];

    private static GlyphTypeface? Face(T style)
    {
        var index = ((style & T.Mono) != 0 ? 1 : 0) + ((style & T.Bold) != 0 ? 2 : 0);
        if (FaceAsked[index]) return Faces[index];
        FaceAsked[index] = true;
        var typeface = index switch { 0 => Sans, 1 => Mono, 2 => SansBold, _ => MonoBold };
        return Faces[index] = typeface.TryGetGlyphTypeface(out var face) ? face : null;
    }

    /// <summary>
    /// Lays out one line of text, or fetches it if it has been laid out before.
    ///
    /// The problem: WPF's ready-made text object works out its line breaks again every time it is drawn,
    /// and the dashboard draws several hundred pieces of text a second. Measured with the same panels
    /// and sample data, that way of drawing text cost about 9% of one processor core and this one
    /// about 5%. A run of glyphs is positioned once and can be drawn any number of times, so
    /// the text is turned into one here: each character looked up in the font, its width added up.
    /// That is enough for the single lines of Latin text and figures the panels use. A piece of text
    /// with a character the font lacks falls back to the ready-made object, so nothing is ever missing.
    /// Labels repeat for ever and stay stored; figures change, so the store is emptied when it has grown.
    /// </summary>
    private static Laid Lay(string text, double size, T style, double maxWidth)
    {
        style &= T.Mono | T.Bold;
        var key = new TextKey(text, size, style, maxWidth);
        if (Texts.TryGetValue(key, out var laid)) return laid;
        if (Texts.Count > 6000) Texts.Clear();

        if (Face(style) is { } face)
        {
            var map = face.CharacterToGlyphMap;
            var glyphs = new List<ushort>(text.Length + 1);
            var advances = new List<double>(text.Length + 1);
            double width = 0;
            var complete = true;
            foreach (var c in text)
            {
                if (!map.TryGetValue(c, out var glyph)) { complete = false; break; }
                glyphs.Add(glyph);
                var advance = face.AdvanceWidths[glyph] * size;
                advances.Add(advance);
                width += advance;
            }
            if (complete && maxWidth > 0 && width > maxWidth && map.TryGetValue('…', out var dots))
            {
                // Too long for its place: cut from the end until it fits with "…" after it.
                var dotsWidth = face.AdvanceWidths[dots] * size;
                while (glyphs.Count > 0 && width + dotsWidth > maxWidth)
                {
                    width -= advances[^1];
                    glyphs.RemoveAt(glyphs.Count - 1); advances.RemoveAt(advances.Count - 1);
                }
                glyphs.Add(dots); advances.Add(dotsWidth); width += dotsWidth;
            }
            if (complete && glyphs.Count > 0)
            {
                var run = new GlyphRun(face, 0, false, size, (float)PixelsPerDip, glyphs, new Point(0, Math.Round(face.Baseline * size)), advances,
                    null, null, null, null, null, null);
                return Texts[key] = new Laid(run, width, null);
            }
        }
        var typeface = (style & T.Mono) != 0 ? ((style & T.Bold) != 0 ? MonoBold : Mono) : (style & T.Bold) != 0 ? SansBold : Sans;
        var whole = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, size, Ink, PixelsPerDip);
        if (maxWidth > 0) { whole.MaxTextWidth = maxWidth; whole.MaxLineCount = 1; whole.Trimming = TextTrimming.CharacterEllipsis; }
        return Texts[key] = new Laid(null, whole.WidthIncludingTrailingWhitespace, whole);
    }

    public static void ForgetText() => Texts.Clear();

    /// <summary>Draws one line of text with its top-left corner (or top-right, or top-centre) at the point. Returns its width.</summary>
    public static double Text(DrawingContext dc, string text, double x, double y, double size, Brush brush, T style = T.None, double maxWidth = 0)
    {
        if (string.IsNullOrEmpty(text) || maxWidth < 0) return 0;
        var laid = Lay(text, size, style, maxWidth > 0 ? Math.Max(8, Math.Round(maxWidth)) : 0);
        var left = (style & T.Right) != 0 ? x - laid.Width : (style & T.Centre) != 0 ? x - laid.Width / 2 : x;
        if (laid.Glyphs is { } glyphs)
        {
            dc.PushTransform(new TranslateTransform(Math.Round(left), Math.Round(y)));
            dc.DrawGlyphRun(brush, glyphs);
            dc.Pop();
        }
        else if (laid.Whole is { } whole)
        {
            whole.SetForegroundBrush(brush);
            dc.DrawText(whole, new Point(left, y));
        }
        return laid.Width;
    }

    public static double Width(string text, double size, T style = T.None) => Lay(text, size, style, 0).Width;

    /// <summary>A hairline that lands on whole pixels, so it is one crisp pixel and not two grey ones.</summary>
    public static void HLine(DrawingContext dc, Brush brush, double x1, double x2, double y) =>
        dc.DrawRectangle(brush, null, new Rect(x1, Math.Round(y), Math.Max(0, x2 - x1), 1));

    public static void VLine(DrawingContext dc, Brush brush, double x, double y1, double y2) =>
        dc.DrawRectangle(brush, null, new Rect(Math.Round(x), y1, 1, Math.Max(0, y2 - y1)));

    /// <summary>
    /// The mark that goes with a status word: a filled circle for ok, a triangle for degraded, a square
    /// for a fault, a hollow circle for "nothing there". The shape differs as well as the colour.
    /// </summary>
    public static void StatusMark(DrawingContext dc, HealthLevel level, double cx, double cy, double r = 4)
    {
        switch (level)
        {
            case HealthLevel.Ok:
                dc.DrawEllipse(OkSoft, null, new Point(cx, cy), r + 2.5, r + 2.5);
                dc.DrawEllipse(Ok, null, new Point(cx, cy), r, r);
                break;
            case HealthLevel.Degraded:
                var triangle = new StreamGeometry();
                using (var g = triangle.Open())
                {
                    g.BeginFigure(new Point(cx, cy - r - 1), true, true);
                    g.LineTo(new Point(cx + r + 1, cy + r), true, false);
                    g.LineTo(new Point(cx - r - 1, cy + r), true, false);
                }
                triangle.Freeze();
                dc.DrawGeometry(Warn, null, triangle);
                break;
            case HealthLevel.Fault:
                dc.DrawRectangle(Fault, null, new Rect(cx - r, cy - r, 2 * r, 2 * r));
                break;
            default:
                dc.DrawEllipse(null, Pen(Ink3, 1.5), new Point(cx, cy), r - 0.5, r - 0.5);
                break;
        }
    }

    /// <summary>
    /// One series against one axis that starts at zero: a thin line, a faint fill under it and a wider,
    /// fainter line behind it for the glow. The newest reading is at the right edge; a series that has
    /// not filled the chart yet starts part-way along, it is not stretched.
    /// </summary>
    public static void Sparkline(DrawingContext dc, History history, Rect plot, double max, bool fill = true, bool glow = true, double thickness = 1.5)
    {
        if (history.Count < 2 || plot.Width < 4 || plot.Height < 4 || max <= 0) return;
        var step = plot.Width / (history.Capacity - 1);
        var line = new StreamGeometry();
        var area = fill ? new StreamGeometry() : null;
        using (var g = line.Open())
        {
            for (var i = 0; i < history.Count; i++)
            {
                var point = new Point(plot.Right - (history.Count - 1 - i) * step, plot.Bottom - Math.Clamp(history[i] / max, 0, 1) * plot.Height);
                if (i == 0) g.BeginFigure(point, false, false); else g.LineTo(point, true, true);
            }
        }
        line.Freeze();
        if (area is not null)
        {
            using (var g = area.Open())
            {
                var first = plot.Right - (history.Count - 1) * step;
                g.BeginFigure(new Point(first, plot.Bottom), true, true);
                for (var i = 0; i < history.Count; i++)
                    g.LineTo(new Point(plot.Right - (history.Count - 1 - i) * step, plot.Bottom - Math.Clamp(history[i] / max, 0, 1) * plot.Height), false, false);
                g.LineTo(new Point(plot.Right, plot.Bottom), false, false);
            }
            area.Freeze();
            dc.DrawGeometry(AccentFill, null, area);
        }
        if (glow) dc.DrawGeometry(null, Pen(AccentSoft, thickness + 3), line);
        dc.DrawGeometry(null, Pen(Accent, thickness), line);
    }

    /// <summary>A meter: how much of a fixed capacity is in use, on a track.</summary>
    public static void Meter(DrawingContext dc, Rect track, double fraction, Brush fill)
    {
        dc.DrawRoundedRectangle(Track, null, track, 2, 2);
        var width = Math.Clamp(fraction, 0, 1) * track.Width;
        if (width >= 1) dc.DrawRoundedRectangle(fill, null, new Rect(track.X, track.Y, width, track.Height), 2, 2);
    }

    /// <summary>The small numbered square that stands for one file wherever that file appears.</summary>
    public static void Chip(DrawingContext dc, int seriesIndex, int number, double x, double y, double size = 14)
    {
        dc.DrawRoundedRectangle(SeriesAt(seriesIndex), null, new Rect(x, y, size, size), 2, 2);
        Text(dc, number.ToString(CultureInfo.InvariantCulture), x + size / 2, y + (size - 12.5) / 2, 9.5, System.Windows.Media.Brushes.White, T.Mono | T.Bold | T.Centre);
    }
}

/// <summary>
/// One panel of the dashboard: a thin frame, a header naming the operating-system idea it shows and
/// where its figures come from, and a body that the subclass paints from the shared state.
/// A panel that leads somewhere (a live view or a concept page) answers a click.
/// </summary>
internal abstract class ConsolePanel : FrameworkElement
{
    public const double HeaderHeight = 26, Pad = 10;

    /// <summary>The operating-systems idea, in capitals at the left of the header ("PROCESS CONTROL").</summary>
    public string Idea { get; init; } = "";
    public string Title { get; init; } = "";
    /// <summary>Where the figures are read from, at the right of the header ("/proc/stat").</summary>
    public string Source { get; set; } = "";
    /// <summary>What a click opens, and the words for it in the tooltip.</summary>
    public Action? Open { get; set; }
    public DashState? State { get; set; }

    /// <summary>The pointer's place inside the panel while it is over it; null otherwise. Only kept for panels that ask.</summary>
    protected Point? Hover { get; private set; }
    protected virtual bool TracksPointer => false;
    /// <summary>True while the panel has something moving to show; the header's dot is filled then, hollow when idle.</summary>
    protected virtual bool Active => true;

    protected ConsolePanel()
    {
        SnapsToDevicePixels = true;
        UseLayoutRounding = true;
        Margin = new Thickness(4);
    }

    protected override void OnRender(DrawingContext dc)
    {
        var w = ActualWidth; var h = ActualHeight;
        if (w < 40 || h < 30) return;
        var hot = IsMouseOver && Open is not null;
        dc.DrawRoundedRectangle(Con.Surface, Con.Pen(hot ? Con.LineHot : Con.Line), new Rect(0.5, 0.5, w - 1, h - 1), 3, 3);

        // Header: a dot that is filled while the panel is live, the idea, the title, and the source at the right.
        if (Active) { dc.DrawEllipse(Con.AccentSoft, null, new Point(Pad + 3, 13), 5, 5); dc.DrawEllipse(Con.Accent, null, new Point(Pad + 3, 13), 2.5, 2.5); }
        else dc.DrawEllipse(null, Con.Pen(Con.Ink3, 1), new Point(Pad + 3, 13), 2.5, 2.5);
        var x = Pad + 12;
        x += Con.Text(dc, Idea, x, 6.5, 10, Con.Ink, Con.T.Mono | Con.T.Bold) + 8;
        var source = hot ? "open" : Source;
        var sourceWidth = source.Length == 0 ? 0 : Con.Width(source, 10, Con.T.Mono);
        Con.Text(dc, Title, x, 5.5, 11.5, Con.Ink2, maxWidth: w - x - sourceWidth - Pad - 8);
        if (w - x > sourceWidth + 60) Con.Text(dc, source, w - Pad, 6.5, 10, hot ? Con.Ink : Con.Ink3, Con.T.Mono | Con.T.Right);
        Con.HLine(dc, Con.Line, 1, w - 1, HeaderHeight);

        var body = new Rect(Pad, HeaderHeight + 7, w - 2 * Pad, h - HeaderHeight - 7 - Pad + 2);
        if (body.Width < 20 || body.Height < 10) return;
        dc.PushClip(new RectangleGeometry(new Rect(1, HeaderHeight + 1, w - 2, h - HeaderHeight - 2)));
        if (State is { } state) Draw(dc, body, state);
        dc.Pop();
    }

    protected abstract void Draw(DrawingContext dc, Rect r, DashState s);

    /// <summary>The line a panel shows when it has nothing to report. It says so; it never fills the space with stand-in activity.</summary>
    protected static void Idle(DrawingContext dc, Rect r, string text, double y = -1)
    {
        var top = y >= 0 ? y : r.Top + Math.Max(0, (r.Height - 16) / 2 - 4);
        dc.DrawEllipse(null, Con.Pen(Con.Ink3, 1.2), new Point(r.Left + 4, top + 8), 3, 3);
        Con.Text(dc, text, r.Left + 14, top, 12, Con.Ink2, maxWidth: r.Width - 14);
    }

    protected override void OnMouseEnter(System.Windows.Input.MouseEventArgs e) { base.OnMouseEnter(e); if (Open is not null) { Cursor = System.Windows.Input.Cursors.Hand; InvalidateVisual(); } }
    protected override void OnMouseLeave(System.Windows.Input.MouseEventArgs e) { base.OnMouseLeave(e); Hover = null; if (Open is not null || TracksPointer) InvalidateVisual(); }
    protected override void OnMouseMove(System.Windows.Input.MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!TracksPointer) return;
        var at = e.GetPosition(this);
        if (Hover is { } old && Math.Abs(old.X - at.X) < 2 && Math.Abs(old.Y - at.Y) < 2) return;
        Hover = at;
        InvalidateVisual();
    }
    protected override void OnMouseLeftButtonUp(System.Windows.Input.MouseButtonEventArgs e) { base.OnMouseLeftButtonUp(e); Open?.Invoke(); }
}
