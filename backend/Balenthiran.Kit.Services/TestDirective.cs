using System.Text.RegularExpressions;

namespace Balenthiran.Kit.Services;

/// <summary>
/// <c># kit:test &lt;command&gt;</c> (BEH-ORCH-18 slice 2): the project's whole suite as one shell command. A test run on a
/// project with this line runs the command on the runner at the commit under test, with no model call, and passes on
/// exit 0. That is free, and decided by the exit code rather than by an agent's last line. A project with no line keeps
/// the agent's test run.
///
/// Read from the project's PRIMARY file, like <c>kit:pipeline</c>. The first well-formed line wins; a line with no
/// command, a command longer than <see cref="MaxLength"/>, or one carrying a control character is skipped.
/// </summary>
public static class TestDirective
{
    /// <summary>The longest command a line may name. A suite is one script or a short chain, not a program.</summary>
    public const int MaxLength = 500;

    private static readonly Regex Directive = new(
        $@"^#[{CorpusParser.Ws}]*kit:test(?![A-Za-z0-9_-])(.*)\z", RegexOptions.Compiled);

    /// <summary>The command of the first well-formed line; null when the text has none.</summary>
    public static string? Read(string src)
    {
        foreach (var line in src.TrimStart('﻿').Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            var m = Directive.Match(line);
            if (!m.Success)
            {
                continue;
            }

            var command = m.Groups[1].Value.Trim(CorpusParser.WsChars);
            if (command.Length > 0 && command.Length <= MaxLength && !command.Any(char.IsControl))
            {
                return command;
            }
        }

        return null;
    }
}
