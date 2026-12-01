using System.Text.RegularExpressions;

namespace Balenthiran.Kit.Services;

/// <summary>
/// <c># kit:review off|daily|every-two-days|weekly</c> (BEH-ORCH-13): how often a stronger model reviews the project's
/// pipeline (neglected tickets, a sample of finished work, the architecture). <c>off</c> is the default, stored as NO
/// line, because each review spends his subscription. Modelled on <see cref="DepthDirective"/>: read from the corpus text,
/// only the PRIMARY file of a project counts, and anything not spelled exactly is skipped, so it reads as off.
/// </summary>
public static class ReviewDirective
{
    public const string Off = "off";

    public const string Daily = "daily";

    public const string EveryTwoDays = "every-two-days";

    public const string Weekly = "weekly";

    public static readonly IReadOnlyList<string> Modes = [Off, Daily, EveryTwoDays, Weekly];

    private static readonly Regex Directive = new(
        $@"^#[{CorpusParser.Ws}]*kit:review(?![A-Za-z0-9_-])(.*)\z", RegexOptions.Compiled);

    public static string Line(string mode) => $"# kit:review {mode}";

    /// <summary>The 0-based line numbers of every <c>kit:review</c> line, however malformed.</summary>
    public static IEnumerable<int> Lines(string[] lines) =>
        Enumerable.Range(0, lines.Length).Where(i => Directive.IsMatch(lines[i].TrimEnd('\r')));

    /// <summary>The cadence the file chooses: its first well-formed line, else <c>off</c>.</summary>
    public static string Read(string src)
    {
        foreach (var line in src.TrimStart('﻿').Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            var m = Directive.Match(line);
            if (m.Success && m.Groups[1].Value.Trim(CorpusParser.WsChars) is var mode && Modes.Contains(mode))
            {
                return mode;
            }
        }

        return Off;
    }

    /// <summary>How long one review lasts as the period between reviews; null for <c>off</c>.</summary>
    public static TimeSpan? Period(string mode) => mode switch
    {
        Daily => TimeSpan.FromDays(1),
        EveryTwoDays => TimeSpan.FromDays(2),
        Weekly => TimeSpan.FromDays(7),
        _ => null,
    };
}
