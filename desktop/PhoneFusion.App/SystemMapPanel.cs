using System.Globalization;
using System.Windows;
using System.Windows.Media;
using PhoneFusion.Core.Concepts;
using PhoneFusion.Core.Supervision;
using Brush = System.Windows.Media.Brush;
using Point = System.Windows.Point;
using T = PhoneFusion.App.Con.T;

namespace PhoneFusion.App;

/// <summary>
/// The architecture, drawn from what is running now. Read it left to right, one row for each child:
///
///   PhoneFusion (the parent) == pipe == child process .. socket .. ADB server || cable or Wi-Fi || ADB daemon .. the far end on the phone
///
/// What is measured and what is not:
///   - the pipes are PhoneFusion's own, and every byte through them is counted, so each shows its rate
///     and marks travel along it while bytes are moving, in the direction they move;
///   - the sockets between a child and the ADB server, and the cable, are not PhoneFusion's to count.
///     They are drawn dotted and carry no rate; the cable carries the measured round trip instead;
///   - a far end on the phone is known from the child that started it. It is shown as the child's
///     other end and dimmed when that child is not running; its process ID on the phone is not known
///     here and is not shown.
/// </summary>
internal sealed class SystemMapPanel : ConsolePanel
{
    protected override bool Active => State?.AnyPipeMoving == true;

    /// <summary>The pipes that carried bytes in the last second, as the last drawing placed them: left, right, height, direction.</summary>
    public List<(double Left, double Right, double Y, bool TowardsParent)> Moving { get; } = [];

    private sealed record Row(ChildRow? Child, string FarEnd, string FarDetail);

    private static (string Name, string Detail) FarEndOf(string child) => child switch
    {
        "touch" => ("touch injector", "app_process · input"),
        "agent" => ("statistics agent", "app_process · /proc"),
        "call" => ("call audio agent", "app_process · sound"),
        "camera" => ("camera server", "app_process · video"),
        _ when child.StartsWith("send ", StringComparison.Ordinal) => ("file writer", "sh · cat > file"),
        // The phone window: "mirror", or the package name of one app opened in a window of its own.
        _ when child == "mirror" || child.Contains('.') => ("screen server", "app_process · video"),
        _ => ("far end", "started by this child"),
    };

    protected override void Draw(DrawingContext dc, Rect r, DashState s)
    {
        Moving.Clear();
        var adb = s.Children.FirstOrDefault(c => c.Name == s.Live.AdbServerName);
        var others = s.Children.Where(c => !ReferenceEquals(c, adb)).ToList();
        var phone = s.Phone;

        // ---- where everything goes ----
        const double zoneLabel = 20, legend = 17;
        var top = r.Top + zoneLabel; var bottom = r.Bottom - legend;
        var laptopWidth = Math.Floor(r.Width * 0.655);
        var gap = Math.Max(44, Math.Floor(r.Width * 0.085));
        var laptop = new Rect(r.Left, r.Top - 2, laptopWidth, bottom - r.Top + 4);
        var phoneZone = new Rect(laptop.Right + gap, r.Top - 2, r.Right - laptop.Right - gap, laptop.Height);
        var contentTop = top + 6; var contentBottom = bottom - 8;

        var rowCount = (adb is null ? 0 : 1) + others.Count + (s.LinkKnown ? 1 : 0);
        var roomFor = Math.Max(2, (int)((contentBottom - contentTop) / 30));
        var hidden = Math.Max(0, rowCount - roomFor);
        if (hidden > 0) others = others.Take(Math.Max(0, others.Count - hidden)).ToList();
        var rows = new List<Row>();
        if (adb is not null) rows.Add(new Row(adb, "", ""));
        foreach (var child in others) { var far = FarEndOf(child.Name); rows.Add(new Row(child, far.Name, far.Detail)); }
        if (s.LinkKnown) rows.Add(new Row(null, "companion app", "service · heartbeat"));
        var rowHeight = rows.Count == 0 ? 0 : Math.Min(52, (contentBottom - contentTop) / rows.Count);
        var blockTop = contentTop + Math.Max(0, (contentBottom - contentTop - rowHeight * rows.Count) / 2);
        double RowY(int i) => blockTop + (i + 0.5) * rowHeight;
        var boxHeight = Math.Min(38, rowHeight - 8);
        var twoLines = boxHeight >= 30;

        var hostWidth = Math.Clamp(laptop.Width * 0.27, 96, 150);
        var barWidth = Math.Clamp(laptop.Width * 0.07, 24, 34);
        var childWidth = Math.Clamp(laptop.Width * 0.3, 104, 160);
        var hostBox = new Rect(laptop.Left + 10, contentTop, hostWidth, contentBottom - contentTop);
        var barRight = laptop.Right - 10;
        var barLeft = barRight - barWidth;
        var socket = Math.Clamp((barLeft - hostBox.Right - childWidth) * 0.22, 12, 46);
        var childLeft = barLeft - socket - childWidth;
        double pipeLeft = hostBox.Right, pipeRight = childLeft;

        // ---- the two machines ----
        Zone(dc, laptop, "LAPTOP", "Windows" + (s.Job is { } job ? Fmt.I($" · job object holds {job.Alive} processes") : ""));
        Zone(dc, phoneZone, "PHONE", phone is null ? "not connected" : "Android" + (phone.Android is { Length: > 0 } v ? " " + v : "") + " · Linux kernel");

        // ---- the parent ----
        dc.DrawRoundedRectangle(Con.Raised, Con.Pen(Con.Axis), Snap(hostBox), 3, 3);
        var hy = hostBox.Top + 8;
        Con.Text(dc, "PhoneFusion", hostBox.Left + 9, hy, 12.5, Con.Ink, T.Bold, hostBox.Width - 18); hy += 17;
        Con.Text(dc, "parent · supervisor", hostBox.Left + 9, hy, 10.5, Con.Ink2, maxWidth: hostBox.Width - 18); hy += 18;
        void HostLine(string label, string value)
        {
            if (hy + 13 > hostBox.Bottom - 4) return;
            Con.Text(dc, label, hostBox.Left + 9, hy, 10, Con.Ink3, T.Mono);
            Con.Text(dc, value, hostBox.Right - 9, hy, 10.5, Con.Ink, T.Mono | T.Right, hostBox.Width - 18 - 40);
            hy += 14;
        }
        if (s.Host is { } host)
        {
            HostLine("PID", host.Pid?.ToString(CultureInfo.InvariantCulture) ?? "–");
            HostLine("threads", s.Threads.Count == 0 ? "–" : s.Threads.Count.ToString(CultureInfo.InvariantCulture));
            HostLine("CPU", host.CpuPercent is { } cpu ? Fmt.I($"{cpu:0.0} %") : "–");
            HostLine("memory", host.Reading is { } reading ? Fmt.I($"{reading.WorkingSetBytes / 1048576.0:0} MB") : "–");
            HostLine("children", s.Children.Count.ToString(CultureInfo.InvariantCulture));
        }

        // ---- the ADB server: the first child, and the one every other child reaches the phone through ----
        var haveBar = adb is not null && rows.Count > 0;
        if (haveBar)
        {
            var head = new Rect(childLeft, RowY(0) - boxHeight / 2, barRight - childLeft, boxHeight);
            var shape = new StreamGeometry();
            using (var g = shape.Open())
            {
                g.BeginFigure(new Point(head.Left + 0.5, head.Top + 0.5), true, true);
                g.LineTo(new Point(head.Right - 0.5, head.Top + 0.5), true, false);
                g.LineTo(new Point(head.Right - 0.5, Math.Round(contentBottom) - 0.5), true, false);
                g.LineTo(new Point(barLeft + 0.5, Math.Round(contentBottom) - 0.5), true, false);
                g.LineTo(new Point(barLeft + 0.5, head.Bottom - 0.5), true, false);
                g.LineTo(new Point(head.Left + 0.5, head.Bottom - 0.5), true, false);
            }
            shape.Freeze();
            dc.DrawGeometry(Con.Raised, Con.Pen(Con.Axis), shape);
            ChildText(dc, adb!, new Rect(head.Left, head.Top, head.Width, head.Height), twoLines, "adb server");
        }

        // ---- the cable or the radio between the two bars ----
        var farBar = new Rect(phoneZone.Left + 10, contentTop, barWidth, contentBottom - contentTop);
        var trunkY = Math.Round((contentTop + contentBottom) / 2 + (rows.Count > 1 ? rowHeight * 0.0 : 0));
        if (phone is not null && haveBar)
        {
            dc.DrawRoundedRectangle(Con.Raised, Con.Pen(Con.Axis), Snap(farBar), 3, 3);
            Vertical(dc, "adbd", farBar.Left + farBar.Width / 2, farBar.Top + farBar.Height / 2, Con.Ink2);
            dc.DrawRectangle(Con.AccentSoft, null, new Rect(barRight, trunkY - 4, farBar.Left - barRight, 8));
            dc.DrawRectangle(Con.Accent, null, new Rect(barRight, trunkY - 2.5, farBar.Left - barRight, 1.5));
            dc.DrawRectangle(Con.Accent, null, new Rect(barRight, trunkY + 1, farBar.Left - barRight, 1.5));
            var mid = (barRight + farBar.Left) / 2;
            Con.Text(dc, phone.Transport, mid, trunkY - 23, 13, Con.Ink, T.Bold | T.Centre);
            Con.Text(dc, "round trip", mid, trunkY + 8, 9.5, Con.Ink3, T.Mono | T.Centre);
            Con.Text(dc, Fmt.Ms(s.TouchTripNow), mid, trunkY + 20, 11, Con.Ink, T.Mono | T.Centre);
        }
        else
        {
            var text = phone is null ? "no phone connected" : "no ADB server";
            Idle(dc, new Rect(phoneZone.Left + 10, contentTop, phoneZone.Width - 20, 20), text, contentTop + 4);
        }

        // ---- one row for each child ----
        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            var y = Math.Round(RowY(i));
            var isAdb = haveBar && i == 0;
            if (row.Child is { } child)
            {
                var box = new Rect(childLeft, y - boxHeight / 2, childWidth, boxHeight);
                if (!isAdb)
                {
                    dc.DrawRoundedRectangle(Con.Raised, Con.Pen(Con.Axis), Snap(box), 3, 3);
                    ChildText(dc, child, box, twoLines, child.Name);
                    // The child's own connection to the ADB server: a socket, not counted here.
                    if (haveBar) dc.DrawLine(Con.Pen(Con.Axis, 1, dashed: true), new Point(box.Right, y + 0.5), new Point(barLeft, y + 0.5));
                }
                Pipes(dc, child, pipeLeft, pipeRight, y, rowHeight);
            }
            else
            {
                // The control connection: a socket from PhoneFusion itself, carried by the ADB server.
                var end = haveBar ? barLeft : laptop.Right - 10;
                dc.DrawLine(Con.Pen(s.LinkUp ? Con.Ink2 : Con.Axis, 1, dashed: true), new Point(pipeLeft, y + 0.5), new Point(end, y + 0.5));
                Con.Text(dc, "control socket · heartbeat every 2 s", pipeLeft + 10, y - 15, 10, Con.Ink2, T.Mono, end - pipeLeft - 20);
                Con.Text(dc, s.LinkUp ? Fmt.I($"connected · round trip {Fmt.HeartbeatMs(s.LinkTripNow)}") : "not connected", pipeLeft + 10, y + 2, 10, s.LinkUp ? Con.Ink : Con.Ink2, T.Mono, end - pipeLeft - 20);
            }

            // The far end, on the phone.
            if (phone is null || !haveBar) continue;
            var farLeft = farBar.Right + Math.Clamp(phoneZone.Width * 0.08, 8, 22);
            var far = new Rect(farLeft, y - boxHeight / 2, phoneZone.Right - 10 - farLeft, boxHeight);
            if (isAdb)
            {
                var state = phone.Awake is { } awake ? (awake ? "screen awake" : "screen asleep") + (phone.Locked is { } locked ? locked ? " · locked" : " · unlocked" : "") : "";
                Con.Text(dc, phone.Model ?? s.FallbackDeviceName ?? "phone", far.Left, far.Top + (twoLines ? 2 : boxHeight / 2 - 8), 11.5, Con.Ink, T.Bold, far.Width);
                if (twoLines) Con.Text(dc, state, far.Left, far.Top + 18, 10.5, Con.Ink2, maxWidth: far.Width);
                continue;
            }
            var alive = row.Child is null ? s.LinkUp : row.Child.State == SupervisedState.Running;
            dc.DrawLine(Con.Pen(Con.Axis, 1, dashed: true), new Point(farBar.Right, y + 0.5), new Point(far.Left, y + 0.5));
            dc.DrawRoundedRectangle(alive ? Con.Raised : null, Con.Pen(alive ? Con.Axis : Con.Line), Snap(far), 3, 3);
            Con.Text(dc, row.FarEnd, far.Left + 8, far.Top + (twoLines ? 3 : boxHeight / 2 - 8), 11.5, alive ? Con.Ink : Con.Ink3, maxWidth: far.Width - 14);
            if (twoLines) Con.Text(dc, row.FarDetail, far.Left + 8, far.Top + 18, 10, alive ? Con.Ink2 : Con.Ink3, T.Mono, far.Width - 14);
        }
        if (rows.Count == 0) Idle(dc, new Rect(pipeLeft + 16, contentTop, laptop.Right - pipeLeft - 26, 20), "no child processes", contentTop + 4);
        if (hidden > 0) Con.Text(dc, Fmt.I($"+{hidden} more children, listed in the table"), childLeft, contentBottom - 2, 10, Con.Ink3, T.Mono);

        // ---- how to read the lines ----
        var ly = r.Bottom - 13;
        var lx = r.Left;
        dc.DrawRectangle(Con.Ink2, null, new Rect(lx, ly + 7, 18, 1)); lx += 24;
        lx += Con.Text(dc, "pipe, bytes counted (total since start when idle)", lx, ly, 10, Con.Ink3, T.Mono) + 14;
        dc.DrawLine(Con.Pen(Con.Ink2, 1, dashed: true), new Point(lx, ly + 7.5), new Point(lx + 18, ly + 7.5)); lx += 24;
        lx += Con.Text(dc, "socket, not counted", lx, ly, 10, Con.Ink3, T.Mono) + 14;
        dc.DrawRectangle(Con.Accent, null, new Rect(lx, ly + 5, 4, 4)); lx += 10;
        if (lx + 190 < r.Right) Con.Text(dc, "moving: bytes in the last second", lx, ly, 10, Con.Ink3, T.Mono);
    }

    private static Rect Snap(Rect r) => new(Math.Round(r.Left) + 0.5, Math.Round(r.Top) + 0.5, Math.Max(1, Math.Round(r.Width) - 1), Math.Max(1, Math.Round(r.Height) - 1));

    private static void Zone(DrawingContext dc, Rect zone, string name, string detail)
    {
        dc.DrawRoundedRectangle(null, Con.Pen(Con.Line), Snap(zone), 4, 4);
        var used = Con.Text(dc, name, zone.Left + 10, zone.Top + 5, 10, Con.Ink, T.Mono | T.Bold);
        Con.Text(dc, detail, zone.Left + 18 + used, zone.Top + 4.5, 10.5, Con.Ink2, maxWidth: zone.Width - 28 - used);
    }

    private static void Vertical(DrawingContext dc, string text, double cx, double cy, Brush brush)
    {
        dc.PushTransform(new RotateTransform(-90, cx, cy));
        Con.Text(dc, text, cx, cy - 7, 10.5, brush, T.Mono | T.Centre);
        dc.Pop();
    }

    /// <summary>A child's box: its name, its state as a mark and (when not running) a word, its process ID and what Windows charges it.</summary>
    private static void ChildText(DrawingContext dc, ChildRow child, Rect box, bool twoLines, string name)
    {
        var level = Fmt.Level(child.State);
        var y = box.Top + (twoLines ? 3 : box.Height / 2 - 8);
        Con.StatusMark(dc, level, box.Left + 12, y + 8, 3.5);
        Con.Text(dc, name, box.Left + 22, y, 11.5, Con.Ink, T.Bold, box.Width - 28);
        if (!twoLines) return;
        // Running: its process ID and what Windows charges it. Not running: the state in words and how the last one ended.
        var detail = child.Pid is { } pid ? Fmt.I($"PID {pid}") : Fmt.I($"{Fmt.State(child.State)} · exit code {child.LastExit?.ToString(CultureInfo.InvariantCulture) ?? "–"}");
        if (child.CpuPercent is { } cpu) detail += Fmt.I($" · CPU {cpu:0.0}%");
        Con.Text(dc, detail, box.Left + 10, box.Top + 19, 10, Con.Ink2, T.Mono, box.Width - 16);
    }

    /// <summary>
    /// The pipes between the parent and one child. The upper line is what the child writes and the
    /// parent reads; the lower one, drawn only if the child has one, is what the parent writes to it.
    /// </summary>
    private void Pipes(DrawingContext dc, ChildRow child, double left, double right, double y, double rowHeight)
    {
        var both = child.HasInput;
        var outY = both ? y - 4 : y;
        Pipe(dc, left, right, outY, child.OutRate > 0, towardsParent: true);
        var roomy = rowHeight >= 40;
        var outText = child.OutRate > 0 ? "out " + Telemetry.Rate(child.OutRate) : Fmt.I($"out {Figures.Bytes(child.OutBytes)}, idle");
        Con.Text(dc, outText, left + 10, outY - 15, 10, child.OutRate > 0 ? Con.Ink : Con.Ink3, T.Mono, right - left - 16);
        if (!both) return;
        Pipe(dc, left, right, y + 4, child.InRate > 0, towardsParent: false);
        if (!roomy) return;
        var inText = child.InRate > 0 ? "in  " + Telemetry.Rate(child.InRate) : Fmt.I($"in  {Figures.Bytes(child.InBytes)}, idle");
        Con.Text(dc, inText, left + 10, y + 6, 10, child.InRate > 0 ? Con.Ink : Con.Ink3, T.Mono, right - left - 16);
    }

    private void Pipe(DrawingContext dc, double left, double right, double y, bool moving, bool towardsParent)
    {
        y = Math.Round(y);
        dc.DrawRectangle(moving ? Con.AccentMid : Con.Axis, null, new Rect(left, y, right - left, 1));
        // The arrowhead says which way the bytes go, whether or not any are moving now.
        var tip = towardsParent ? left + 1 : right - 1;
        var back = towardsParent ? tip + 6 : tip - 6;
        var head = new StreamGeometry();
        using (var g = head.Open())
        {
            g.BeginFigure(new Point(tip, y + 0.5), true, true);
            g.LineTo(new Point(back, y - 3), true, false);
            g.LineTo(new Point(back, y + 4), true, false);
        }
        head.Freeze();
        dc.DrawGeometry(moving ? Con.Accent : Con.Axis, null, head);
        // The travelling marks are drawn by PipeMarks, four times a second, on top of this picture.
        if (moving) Moving.Add((left, right, y, towardsParent));
    }
}

/// <summary>
/// The marks that travel along a pipe while bytes are moving through it.
///
/// The problem: the marks have to move several times a second, and they sit on top of the map, which
/// holds about sixty pieces of text. Redrawing the whole map for each step did four times the work the
/// map needs. This element draws nothing but the marks, over the map, so a step redraws a handful of
/// small squares and the map itself is redrawn once a second like every other panel.
/// The marks' speed is fixed and stands for nothing; the rate is the number written beside the pipe.
/// </summary>
internal sealed class PipeMarks : FrameworkElement
{
    public SystemMapPanel? Map { get; set; }
    public DashState? State { get; set; }

    public PipeMarks() { IsHitTestVisible = false; Margin = new Thickness(4); }

    protected override void OnRender(DrawingContext dc)
    {
        if (Map is null || State is null) return;
        const double spacing = 26, stride = 6.5;
        foreach (var (left, right, y, towardsParent) in Map.Moving)
        {
            var length = right - left - 12;
            if (length < spacing) continue;
            for (var d = State.Phase * stride % spacing; d < length; d += spacing)
            {
                var x = towardsParent ? right - 4 - d : left + 8 + d;
                dc.DrawRectangle(Con.AccentSoft, null, new Rect(x - 3.5, y - 3, 8, 7));
                dc.DrawRectangle(Con.Accent, null, new Rect(x - 1.5, y - 1, 4, 3));
            }
        }
    }
}
