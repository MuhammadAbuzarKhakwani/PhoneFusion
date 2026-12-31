using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace PhoneFusion.Core.Concepts;

/// <summary>Figures read from the running app for one report: for each concept, the lines of evidence read at <see cref="At"/>.</summary>
public sealed record OsReportData(DateTimeOffset At, IReadOnlyDictionary<string, IReadOnlyList<string>> Evidence);

/// <summary>
/// Writes the operating-system side of the project as one HTML file for handing in: for every concept
/// the problem, the mechanism, where the code is, the evidence with the time it was read, and the lab
/// it matches; then the list of what is not used.
///
/// Two rules. The report never says more than the catalogue: a concept that is replay-only is headed
/// so, and a concept with no figures read says that no figures were read. And nothing that identifies
/// a person or a device goes in: evidence lines are passed through <see cref="Scrub"/>, which removes
/// network addresses, and the caller gives files numbers, not names.
/// </summary>
public static partial class OsReport
{
    [GeneratedRegex(@"\b\d{1,3}(\.\d{1,3}){3}(:\d{1,5})?\b")]
    private static partial Regex Address();

    /// <summary>Removes anything that looks like a network address (the phone's serial over Wi-Fi is one).</summary>
    public static string Scrub(string text) => Address().Replace(text, "[address removed]");

    private static string H(string text) => WebUtility.HtmlEncode(Scrub(text));

    public static string Build(OsReportData data)
    {
        var html = new StringBuilder();
        html.Append("""
            <!DOCTYPE html>
            <html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
            <title>PhoneFusion: operating-system report</title>
            <style>
            :root { color-scheme: light dark; --ink:#191919; --ink2:#666; --rule:#e2e2e2; --page:#fff; --good:#0a7d1c; }
            @media (prefers-color-scheme: dark) { :root { --ink:#efefef; --ink2:#9c9c9c; --rule:#333; --page:#141414; --good:#3fc354; } }
            body { font: 15px/1.5 "Segoe UI", system-ui, sans-serif; color: var(--ink); background: var(--page); max-width: 920px; margin: 32px auto; padding: 0 20px; }
            h1 { font-size: 26px; margin-bottom: 4px; } h2 { font-size: 19px; margin-top: 34px; border-top: 1px solid var(--rule); padding-top: 18px; }
            h3 { font-size: 13px; color: var(--ink2); margin: 14px 0 2px; font-weight: 600; }
            p { margin: 0 0 8px; } .meta { color: var(--ink2); } code, .files { font: 13px Consolas, monospace; }
            table { border-collapse: collapse; width: 100%; margin: 8px 0 14px; } th, td { text-align: left; vertical-align: top; padding: 5px 12px 5px 0; border-bottom: 1px solid var(--rule); }
            th { color: var(--ink2); font-weight: 600; font-size: 13px; } ul { margin: 2px 0 8px; padding-left: 20px; }
            .status { font-weight: 600; } .live::before { content: "\25CF  "; color: var(--good); } .replay::before, .unused::before { content: "\25CB  "; }
            </style></head><body>
            """);
        html.Append("<h1>PhoneFusion: operating-system report</h1>");
        html.Append($"<p class=\"meta\">Generated {data.At:d MMMM yyyy, HH:mm:ss} from the running app. Figures marked live were read at that moment.</p>");
        html.Append($"<h3>The problem</h3><p>{H(OsTour.Problem)}</p>");

        var live = OsCatalogue.All.Count(c => c.Status == ConceptStatus.Live);
        var replay = OsCatalogue.All.Count(c => c.Status == ConceptStatus.ReplayOnly);
        html.Append($"<h3>How to read the status</h3><p><span class=\"status live\">In use now</span> ({live} concepts): the running app depends on it. " +
                    $"<span class=\"status replay\">Replay only</span> ({replay}): written and tested, but no path in the running app reaches it. " +
                    "<span class=\"status unused\">Not used</span>: a course topic the product has no use for.</p>");

        html.Append("<h2>Lab by lab</h2><table><tr><th>Lab</th><th>Topic</th><th>Status</th><th>In PhoneFusion</th></tr>");
        foreach (var row in OsCatalogue.Labs)
            html.Append($"<tr><td>{H(OsCatalogue.LabLabel(row.Labs).Replace("Labs ", "").Replace("Lab ", ""))}</td><td>{H(row.Topic)}</td>" +
                        $"<td><span class=\"{Css(row.Status)}\">{H(OsCatalogue.StatusLabel(row.Status))}</span></td><td>{H(row.InPhoneFusion)}</td></tr>");
        html.Append("</table>");

        foreach (var c in OsCatalogue.All)
        {
            html.Append($"<h2>{H(c.Title)}</h2><p><span class=\"status {Css(c.Status)}\">{H(c.StatusLabel)}</span> <span class=\"meta\">· {H(c.LabLabel)}</span></p>");
            html.Append($"<h3>The problem</h3><p>{H(c.Problem)}</p>");
            html.Append($"<h3>The operating-system concept</h3><p>{H(c.Idea)}</p>");
            html.Append($"<h3>The mechanism</h3><p>{H(c.Solution)}</p>");
            html.Append("<h3>Where it is in the code</h3><p class=\"files\">" + string.Join("<br>", c.Files.Select(H)) + "</p>");
            html.Append("<h3>Evidence</h3>");
            if (data.Evidence.TryGetValue(c.Id, out var lines) && lines.Count > 0)
            {
                var kind = c.Status == ConceptStatus.Live ? "Live, read from the running app" : "From a replay on prepared input, not the running app";
                html.Append($"<p class=\"meta\">{kind} at {data.At:HH:mm:ss}.</p><ul>");
                foreach (var line in lines) html.Append($"<li>{H(line)}</li>");
                html.Append("</ul>");
            }
            else html.Append(c.Status == ConceptStatus.Live
                ? "<p class=\"meta\">No figures were read for this report (the feature had not been used in this run). The live views show them while it runs.</p>"
                : "<p class=\"meta\">Replay only: the app's concept page runs this code on prepared input. There are no figures from the running app, because it does not use this code.</p>");
            html.Append($"<h3>The lab it matches: {H(c.LabLabel)}</h3><p>{H(c.LabNote)}</p>");
        }

        html.Append("<h2>Not used, or not yet reached by the running app</h2><ul>");
        foreach (var row in OsCatalogue.Labs.Where(r => r.Status == ConceptStatus.NotUsed))
            html.Append($"<li><b>{H(OsCatalogue.LabLabel(row.Labs))}, {H(row.Topic)}:</b> {H(row.InPhoneFusion)}</li>");
        foreach (var c in OsCatalogue.All.Where(c => c.Status == ConceptStatus.ReplayOnly))
            html.Append($"<li><b>{H(c.Title)}:</b> replay only. {H(c.Solution)}</li>");
        html.Append("</ul></body></html>");
        return html.ToString();
    }

    private static string Css(ConceptStatus status) => status switch { ConceptStatus.Live => "live", ConceptStatus.ReplayOnly => "replay", _ => "unused" };
}
