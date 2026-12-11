using System.Text.RegularExpressions;

namespace Balenthiran.Kit.Services;

/// <summary>
/// BEH-CHAT-18: a rough sense of how technical the owner is, read from his own words in the chat, and the one
/// clause of wording it adds to the chat's instructions. It is not stored, is not shown, and changes no action,
/// button or panel: only how a reply is worded.
/// </summary>
public static class TechnicalProfile
{
    /// <summary>What the owner's words suggest: Unknown until he has written something.</summary>
    public enum Level
    {
        Unknown,

        /// <summary>Most of his messages use no term of the trade.</summary>
        Plain,

        /// <summary>Half or more of his messages use a term of the trade, a path, a code token or a command.</summary>
        Technical,
    }

    private static readonly Regex Marker = new(
        @"`|\b[\w/.-]+\.(cs|ts|tsx|js|json|ya?ml|md|csproj|sh|sql)\b|\(\)|=>|\b(api|endpoint|json|yaml|branch|commit|rebase|merge|pull request|pr|repo|repository|ci|dotnet|npm|vitest|lint|lints|build|deploy|regex|http|https|sql|schema|helm|docker|stack trace|exception|null|config|dependency|refactor|async|component|route|migration|webhook|token)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    /// <summary>The level his own messages suggest. Unknown with no message to read.</summary>
    public static Level Of(IEnumerable<string> ownerTexts)
    {
        var texts = ownerTexts.ToList();
        if (texts.Count == 0)
        {
            return Level.Unknown;
        }

        var technical = texts.Count(t => Marker.IsMatch(t));
        return technical * 2 >= texts.Count ? Level.Technical : Level.Plain;
    }

    /// <summary>
    /// The wording clause for a reply to a chat at <paramref name="level"/>, or null for none (Unknown). It asks for
    /// the terms to be explained or left alone and says nothing else about the reply.
    /// </summary>
    public static string? Instruction(Level level) => level switch
    {
        Level.Plain =>
            "The owner is not technical: where a reply uses a term of the trade (such as a branch, a pull request, a build, an endpoint or a schema), "
            + "say in a few plain words what it means the first time it appears. Change nothing else about the reply.",
        Level.Technical =>
            "The owner is technical: use the terms of the trade as they are, without explaining them.",
        _ => null,
    };
}
