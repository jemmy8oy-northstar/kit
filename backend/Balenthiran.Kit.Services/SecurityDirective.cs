using System.Text.RegularExpressions;

namespace Balenthiran.Kit.Services;

/// <summary>
/// <c># kit:security on</c> (kit-ui.beh <c>BEH-SECAGENT-1</c>): whether the security agent may audit the project's code.
/// Off is the default and is stored as NO line, because an audit spends model tokens. Read from the corpus text, only the
/// PRIMARY file counts, and anything not spelled exactly as <c>on</c> is skipped, so it reads as off.
/// </summary>
public static class SecurityDirective
{
    public const string On = "on";

    private static readonly Regex Directive = new(
        $@"^#[{CorpusParser.Ws}]*kit:security(?![A-Za-z0-9_-])(.*)\z", RegexOptions.Compiled);

    public static string Line(bool on) => $"# kit:security {(on ? On : "off")}";

    /// <summary>The 0-based line numbers of every <c>kit:security</c> line, however malformed.</summary>
    public static IEnumerable<int> Lines(string[] lines) =>
        Enumerable.Range(0, lines.Length).Where(i => Directive.IsMatch(lines[i].TrimEnd('\r')));

    /// <summary>True only when the file's first well-formed line says <c>on</c>; otherwise off.</summary>
    public static bool Read(string src)
    {
        foreach (var line in src.TrimStart('﻿').Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            var m = Directive.Match(line);
            if (m.Success && m.Groups[1].Value.Trim(CorpusParser.WsChars) is var mode && mode == On)
            {
                return true;
            }
        }

        return false;
    }
}
