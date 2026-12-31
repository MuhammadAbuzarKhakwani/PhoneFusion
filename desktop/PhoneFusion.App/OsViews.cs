using System.Windows;
using System.Windows.Media;
using PhoneFusion.Core.Concepts;
using PhoneFusion.Core.Supervision;
using Brush = System.Windows.Media.Brush;
using C = System.Windows.Controls;

namespace PhoneFusion.App;

/// <summary>What kind of evidence a block on a concept page is. Printed above the block, always.</summary>
public enum EvidenceKind
{
    /// <summary>Read from the running product this second.</summary>
    Live,
    /// <summary>The project's own code run on a prepared input with no phone involved.</summary>
    Replay,
    /// <summary>A small experiment that shows the idea; its numbers are not the product's.</summary>
    Demonstration,
    /// <summary>Stated from documentation or an earlier measurement, not read in this run.</summary>
    Reference,
}

/// <summary>
/// The pieces both the dashboard and the concepts window are built from: a plain table, a note, the
/// label that says what kind of evidence follows, the table of child processes and the one bar chart.
/// Kept in one place so the two windows cannot drift apart in look or in wording.
/// </summary>
public static class OsViews
{
    private static Brush Res(FrameworkElement root, string key) => (Brush)root.FindResource(key);

    public static string KindText(EvidenceKind kind) => kind switch
    {
        EvidenceKind.Live => "Live, from this run",
        EvidenceKind.Replay => "Replay, not the running app",
        EvidenceKind.Demonstration => "Demonstration, not product data",
        _ => "Reference, not measured in this run",
    };

    /// <summary>
    /// The line above a block of evidence. Live evidence gets a filled dot, everything else a hollow
    /// one, and both carry the words, so the difference never rests on colour alone.
    /// </summary>
    public static UIElement KindHeader(FrameworkElement root, EvidenceKind kind, string what)
    {
        var live = kind == EvidenceKind.Live;
        var row = new C.StackPanel { Orientation = C.Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 6) };
        row.Children.Add(new System.Windows.Shapes.Ellipse
        {
            Width = 8, Height = 8, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 1, 6, 0),
            Fill = live ? Res(root, "Good") : System.Windows.Media.Brushes.Transparent, Stroke = live ? null : Res(root, "Ink2"), StrokeThickness = 1.5,
        });
        row.Children.Add(new C.TextBlock { Text = KindText(kind), FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Res(root, "Ink") });
        row.Children.Add(new C.TextBlock { Text = "   " + what, FontSize = 12, Foreground = Res(root, "Ink2") });
        return row;
    }

    public static C.TextBlock Note(FrameworkElement root, string text) =>
        new() { Text = text, FontSize = 12, Foreground = Res(root, "Ink2"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10), LineHeight = 17 };

    public static C.TextBlock Line(FrameworkElement root, string text) =>
        new() { Text = text, FontSize = 13, Foreground = Res(root, "Ink"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6), LineHeight = 19 };

    /// <summary>A plain table: text in the system inks, hairline rules, numbers right-aligned.</summary>
    /// <param name="leftColumns">How many leading columns hold text and are left-aligned; the rest hold figures.</param>
    /// <param name="wrapWidth">If set, the last column wraps at this width (for sentences).</param>
    /// <param name="wrapWidths">Or one width per column; 0 leaves that column on one line.</param>
    public static UIElement Table(FrameworkElement root, IReadOnlyList<string> headers, IEnumerable<IReadOnlyList<string>> rows,
        int highlightRow = -1, int leftColumns = 1, double wrapWidth = 0, IReadOnlyList<double>? wrapWidths = null, double fontSize = 12.5)
    {
        double WrapAt(int column) => wrapWidths is not null && column < wrapWidths.Count ? wrapWidths[column]
            : column == headers.Count - 1 ? wrapWidth : 0;
        var grid = new C.Grid { Margin = new Thickness(0, 0, 0, 12), HorizontalAlignment = System.Windows.HorizontalAlignment.Left };
        for (var c = 0; c < headers.Count; c++) grid.ColumnDefinitions.Add(new C.ColumnDefinition { Width = GridLength.Auto });
        void Row(IReadOnlyList<string> cells, int r, bool header, bool highlight)
        {
            grid.RowDefinitions.Add(new C.RowDefinition());
            for (var c = 0; c < headers.Count; c++)
            {
                var wrap = WrapAt(c);
                var cell = new C.Border
                {
                    BorderBrush = Res(root, "Grid"), BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(c == 0 ? 0 : 14, 5, 4, 5),
                    Child = new C.TextBlock
                    {
                        Text = c < cells.Count ? cells[c] : "", FontSize = fontSize,
                        TextAlignment = c < leftColumns ? TextAlignment.Left : TextAlignment.Right,
                        Foreground = header ? Res(root, "Ink2") : Res(root, "Ink"), FontWeight = highlight ? FontWeights.SemiBold : FontWeights.Normal,
                        TextWrapping = wrap > 0 ? TextWrapping.Wrap : TextWrapping.NoWrap,
                        MaxWidth = wrap > 0 ? wrap : double.PositiveInfinity,
                    },
                };
                C.Grid.SetRow(cell, r); C.Grid.SetColumn(cell, c);
                grid.Children.Add(cell);
            }
        }
        Row(headers, 0, true, false);
        var index = 0;
        foreach (var row in rows) { Row(row, index + 1, false, index == highlightRow); index++; }
        return grid;
    }

    private static string Dash(object? value) => value?.ToString() ?? "–";

    /// <summary>
    /// The supervisor's children as a table: one row for PhoneFusion itself, one per child. Pipe figures
    /// are totals since the app started, over every restart of that child.
    /// </summary>
    public static UIElement ChildrenTable(FrameworkElement root, IReadOnlyList<SupervisedProcess> children, bool withPipes)
    {
        var parent = Environment.ProcessId;
        var headers = new List<string> { "Process", "PID", "Parent PID", "State", "Started", "Restarts", "Last exit code" };
        if (withPipes) headers.AddRange(["Read from its pipe", "Written to its pipe"]);
        var rows = new List<IReadOnlyList<string>>();
        var first = new List<string> { "PhoneFusion (parent)", $"{parent}", "–", "Running", "–", "–", "–" };
        if (withPipes) first.AddRange(["–", "–"]);
        rows.Add(first);
        foreach (var c in children)
        {
            var row = new List<string>
            {
                "   " + c.Name, Dash(c.ProcessId), $"{parent}", StateText(c.State),
                c.StartCount == 0 ? "–" : $"{c.StartCount}×", $"{c.RestartCount}", Dash(c.LastExitCode),
            };
            if (withPipes) row.AddRange([Figures.Bytes(c.OutputBytes), c.HasInputPipe || c.InputBytes > 0 ? Figures.Bytes(c.InputBytes) : "no pipe"]);
            rows.Add(row);
        }
        return Table(root, headers, rows, leftColumns: 1);
    }

    public static string StateText(SupervisedState state) => state switch
    {
        SupervisedState.Backoff => "Waiting to restart",
        SupervisedState.CrashLoop => "Given up",
        _ => state.ToString(),
    };

    public static string JobText(Core.Native.JobAccounting? job) => job is null
        ? "Windows' count for the job object is not available."
        : $"Windows' own count for the job object that holds them: {job.Created:N0} processes created in it since PhoneFusion started, " +
          $"{job.Alive:N0} alive now, {job.Ended:N0} ended. Processor time they have used: {Figures.Duration(job.UserTime + job.KernelTime)}. " +
          "The count includes the hidden console host Windows starts beside each console program.";

    /// <summary>
    /// Processor time by scheduling group as horizontal bars.
    /// One measure, so one axis and one colour and no legend; the group names are the labels.
    /// The axis starts at zero and its top is a round figure, so a bar's length can be read against it.
    /// Each bar ends in its own figure, since there are only a handful of them.
    /// </summary>
    public static UIElement GroupChart(FrameworkElement root, IReadOnlyList<GroupShare> shares, double width)
    {
        const double labelWidth = 132, valueWidth = 150, rowHeight = 22, barHeight = 12;
        var plot = Math.Max(120, width - labelWidth - valueWidth);
        var max = SchedulingGroups.AxisMax(shares);
        var height = shares.Count * rowHeight;
        var canvas = new C.Canvas { Width = labelWidth + plot + valueWidth, Height = height + 34, HorizontalAlignment = System.Windows.HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 6) };

        // Grid lines and tick labels first, so the bars are drawn over them.
        foreach (var fraction in new[] { 0.0, 0.5, 1.0 })
        {
            var x = labelWidth + fraction * plot;
            canvas.Children.Add(new System.Windows.Shapes.Line { X1 = x, X2 = x, Y1 = 0, Y2 = height, Stroke = Res(root, fraction == 0 ? "Axis" : "Grid"), StrokeThickness = 1 });
            var tick = new C.TextBlock { Text = $"{max * fraction:0}", FontSize = 11, Foreground = Res(root, "Ink2"), Width = 40, TextAlignment = TextAlignment.Center };
            C.Canvas.SetLeft(tick, x - 20); C.Canvas.SetTop(tick, height + 2);
            canvas.Children.Add(tick);
        }
        var title = new C.TextBlock { Text = "% of one core", FontSize = 11, Foreground = Res(root, "Ink2"), Width = plot, TextAlignment = TextAlignment.Center };
        C.Canvas.SetLeft(title, labelWidth); C.Canvas.SetTop(title, height + 17);
        canvas.Children.Add(title);

        for (var i = 0; i < shares.Count; i++)
        {
            var share = shares[i];
            var y = i * rowHeight;
            var name = new C.TextBlock { Text = share.Group, FontSize = 12, Foreground = Res(root, "Ink"), Width = labelWidth - 10, TextAlignment = TextAlignment.Right, TextTrimming = TextTrimming.CharacterEllipsis };
            C.Canvas.SetTop(name, y + 2);
            canvas.Children.Add(name);

            var length = Math.Clamp(share.CpuPercent / max, 0, 1) * plot;
            var tip = $"{share.Group}: {share.CpuPercent:0.0}% of one core, {share.Processes} {(share.Processes == 1 ? "process" : "processes")}";
            // The whole row answers the pointer, not only the bar: a short bar is too small a target.
            var hit = new C.Border { Width = plot + valueWidth, Height = rowHeight, Background = System.Windows.Media.Brushes.Transparent, ToolTip = tip };
            C.Canvas.SetLeft(hit, labelWidth); C.Canvas.SetTop(hit, y);
            canvas.Children.Add(hit);
            if (length >= 1)
            {
                var bar = new C.Border { Width = length, Height = barHeight, Background = Res(root, "Series1"), CornerRadius = new CornerRadius(0, 4, 4, 0), IsHitTestVisible = false };
                C.Canvas.SetLeft(bar, labelWidth); C.Canvas.SetTop(bar, y + (rowHeight - barHeight) / 2);
                canvas.Children.Add(bar);
            }
            var value = new C.TextBlock
            {
                Text = $"{share.CpuPercent:0.0}%   {share.Processes} {(share.Processes == 1 ? "process" : "processes")}",
                FontSize = 12, Foreground = Res(root, "Ink"), IsHitTestVisible = false,
                // A figure may sit on a grid line; the surface behind it keeps the line from running through the digits.
                Background = Res(root, "Surface"), Padding = new Thickness(4, 0, 4, 0),
            };
            C.Canvas.SetLeft(value, labelWidth + length + 4); C.Canvas.SetTop(value, y + 2);
            canvas.Children.Add(value);
        }
        return canvas;
    }
}
