using System.Text.RegularExpressions;

namespace Balenthiran.Kit.Services;

/// <summary>
/// <c># kit:hook &lt;url&gt;</c> (BEH-HOOKOUT-1): the one integration a project calls out to when an item is
/// approved or a build finishes. Read from the corpus text the way <see cref="ConflictsDirective"/> is: the first
/// well-formed line counts, and a line that is not an absolute http or https address is skipped, so no line
/// means no integration.
/// </summary>
public static class HookDirective
{
    private static readonly Regex Directive = new(
        $@"^#[{CorpusParser.Ws}]*kit:hook(?![A-Za-z0-9_-])(.*)\z", RegexOptions.Compiled);

    /// <summary>The address the file names, or null when it names none.</summary>
    public static Uri? Read(string src)
    {
        foreach (var line in src.TrimStart('﻿').Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            var m = Directive.Match(line);
            if (m.Success
                && Uri.TryCreate(m.Groups[1].Value.Trim(CorpusParser.WsChars), UriKind.Absolute, out var to)
                && to.Scheme is "http" or "https")
            {
                return to;
            }
        }

        return null;
    }
}
