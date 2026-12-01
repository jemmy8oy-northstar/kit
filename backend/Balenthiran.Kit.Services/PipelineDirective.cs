using System.Text.RegularExpressions;

namespace Balenthiran.Kit.Services;

/// <summary>
/// <c># kit:pipeline on|off</c> (BEH-ORCH-15): whether Kit's agents triage, build and merge this
/// project's work. Read from the corpus text like <c>kit:promote</c>, so the parser is untouched
/// and every change to the switch is a commit he can see.
///
/// A project may span several files (<c># kit:project kit</c> on kit.beh, kit-ui.beh and
/// kit-hosted.beh), so the switch lives in the project's PRIMARY file — the file named for the
/// project. No line means no answer here (<c>null</c>): the caller falls back to the starting
/// value (<c>KIT_PIPELINE_PROJECTS</c>). A line that is not spelled exactly is skipped; the first
/// well-formed line wins.
/// </summary>
public static class PipelineDirective
{
    private static readonly Regex Directive = new(
        $@"^#[{CorpusParser.Ws}]*kit:pipeline(?![A-Za-z0-9_-])(.*)\z", RegexOptions.Compiled);

    /// <summary>The starting value, with no line: on when <c>KIT_PIPELINE_PROJECTS</c> names the app or is unset.</summary>
    public static bool StartsOn(IReadOnlySet<string>? start, string app) => start is null || start.Contains(app);

    public static string Line(bool on) => $"# kit:pipeline {(on ? "on" : "off")}";

    /// <summary>The 0-based line numbers of every <c>kit:pipeline</c> line, however malformed.</summary>
    public static IEnumerable<int> Lines(string[] lines) =>
        Enumerable.Range(0, lines.Length).Where(i => Directive.IsMatch(lines[i].TrimEnd('\r')));

    /// <summary>True or false for the first well-formed line; null when the text has none.</summary>
    public static bool? Read(string src)
    {
        foreach (var line in src.TrimStart('﻿').Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            var m = Directive.Match(line);
            if (!m.Success)
            {
                continue;
            }

            switch (m.Groups[1].Value.Trim(CorpusParser.WsChars))
            {
                case "on":
                    return true;
                case "off":
                    return false;
            }
        }

        return null;
    }
}
