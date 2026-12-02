using System.Text.RegularExpressions;

namespace Balenthiran.Kit.Services;

/// <summary>
/// <c># kit:drive on</c> (BEH-TICKET-11, kit#932): when the project has nothing in flight, Kit picks the next pending card
/// toward its goal, the first open epic, and starts it with no note from him. No line is off: the project then moves only on
/// his notes and its schedule, as before. Modelled on <see cref="SilenceDirective"/>: read from the corpus text, and a line
/// not spelled exactly <c>on</c> is skipped, so it reads as off.
/// </summary>
public static class DriveDirective
{
    public const string On = "on";

    private static readonly Regex Directive = new(
        $@"^#[{CorpusParser.Ws}]*kit:drive(?![A-Za-z0-9_-])(.*)\z", RegexOptions.Compiled);

    public static string Line() => $"# kit:drive {On}";

    /// <summary>True when the file has a well-formed <c># kit:drive on</c> line.</summary>
    public static bool Read(string src) =>
        src.TrimStart('﻿').Replace("\r\n", "\n").Replace('\r', '\n').Split('\n')
            .Select(line => Directive.Match(line))
            .Any(m => m.Success && m.Groups[1].Value.Trim(CorpusParser.WsChars) == On);
}
