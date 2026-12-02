using System.Globalization;
using System.Text.RegularExpressions;

namespace Balenthiran.Kit.Services;

/// <summary>
/// <c># kit:silence &lt;hours&gt;</c> (BEH-TICKET-10, kit#932): how long a blocked ticket whose question carries a default
/// may sit with no reply from him before Kit acts on that default by itself. No line is off: the default then waits for
/// his next note or reply, as before. Modelled on <see cref="ConflictsDirective"/>: read from the corpus text, and a
/// line not spelled as a whole number of hours from 1 to <see cref="MaxHours"/> is skipped, so it reads as off.
/// </summary>
public static class SilenceDirective
{
    /// <summary>The longest wait a line may set: thirty days.</summary>
    public const int MaxHours = 720;

    private static readonly Regex Directive = new(
        $@"^#[{CorpusParser.Ws}]*kit:silence(?![A-Za-z0-9_-])(.*)\z", RegexOptions.Compiled);

    public static string Line(int hours) => $"# kit:silence {hours.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>The wait the file chooses: its first well-formed line, else null (off).</summary>
    public static TimeSpan? Read(string src)
    {
        foreach (var line in src.TrimStart('﻿').Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            var m = Directive.Match(line);
            if (m.Success
                && int.TryParse(m.Groups[1].Value.Trim(CorpusParser.WsChars), NumberStyles.None, CultureInfo.InvariantCulture, out var hours)
                && hours is >= 1 and <= MaxHours)
            {
                return TimeSpan.FromHours(hours);
            }
        }

        return null;
    }
}
