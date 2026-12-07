using System.Text;
using System.Text.RegularExpressions;

namespace Balenthiran.Kit.Services;

/// <summary>
/// kit-ui.beh <c>BEH-ORCH-1</c>: what a triage run leaves on a work item's branch so the next stage starts
/// from it and need not search. A markdown file with a strict shape, so an orchestrator can reject bad stage
/// output instead of passing it on:
/// <code>
/// # Title
/// Work-item: the-slug
/// Flag: one-line reason        (optional, BEH-ORCH-2; several Flag lines are read as one)
/// Review: agreed — one line    (optional, only after a Flag; agreed, revised or escalated)
/// Depends-on: ticket-a, ticket-b (optional, BEH-TICKET-14: the tickets this one waits on, by id)
/// Cards:
/// - BEH-X-1                    (existing id, or "new: one line"; "BEH-X-1 (a note)" reads as BEH-X-1)
/// Notes:
/// - kit-ui.notes.md#2026-11-04-1807
/// Files:
/// - path/in/repo.cs
/// Context:
/// free text to the end of the file
/// </code>
/// </summary>
public sealed record ContextBundle(
    string Title,
    string Slug,
    IReadOnlyList<string> Cards,
    IReadOnlyList<string> Notes,
    IReadOnlyList<string> Files,
    string Context,
    string? Flag = null,
    BundleReview? Review = null,
    IReadOnlyList<string>? DependsOn = null)
{
    /// <summary>Lower-case words joined by single hyphens: safe in a branch name and a file name.</summary>
    public static readonly Regex SlugPattern = new(@"^[a-z0-9]+(-[a-z0-9]+)*\z", RegexOptions.Compiled);

    private static readonly Regex CardId = new(@"^[A-Z][A-Z0-9]*(-[A-Z0-9]+)+\z", RegexOptions.Compiled);
    private static readonly Regex SectionLine = new(@"^[A-Za-z][A-Za-z-]*:\s*\z", RegexOptions.Compiled);

    /// <summary>The longest slug, so <c>kit/work/&lt;slug&gt;</c> stays a sane branch name.</summary>
    public const int MaxSlug = 60;

    private const string NewPrefix = "new: ";

    private const string ReviewSeparator = " — ";

    /// <summary>The bundle as markdown. THROWS for a bundle <see cref="Parse"/> would refuse.</summary>
    public string Render()
    {
        if (Check() is { } why)
        {
            throw new InvalidOperationException($"not a valid context bundle: {why}");
        }

        var sb = new StringBuilder();
        sb.Append("# ").Append(Title).Append('\n');
        sb.Append("Work-item: ").Append(Slug).Append('\n');
        if (Flag is not null)
        {
            sb.Append("Flag: ").Append(Flag).Append('\n');
        }

        if (Review is not null)
        {
            sb.Append("Review: ").Append(Review.Outcome.ToString().ToLowerInvariant()).Append(ReviewSeparator).Append(Review.Note).Append('\n');
        }

        if (DependsOn is { Count: > 0 } deps)
        {
            sb.Append("Depends-on: ").Append(string.Join(", ", deps)).Append('\n');
        }

        Section(sb, "Cards", Cards);
        Section(sb, "Notes", Notes);
        Section(sb, "Files", Files);
        sb.Append("Context:\n").Append(Context.Trim()).Append('\n');
        return sb.ToString();
    }

    private static void Section(StringBuilder sb, string name, IReadOnlyList<string> items)
    {
        sb.Append(name).Append(":\n");
        foreach (var i in items)
        {
            sb.Append("- ").Append(i).Append('\n');
        }
    }

    /// <summary>Why this bundle could not be rendered or round-tripped, or null when it can.</summary>
    public string? Check()
    {
        if (OneLine(Title) is null) return "the title is empty or spans lines";
        if (Slug.Length > MaxSlug || !SlugPattern.IsMatch(Slug)) return $"the work-item slug \"{Slug}\" must be lower-case words joined by hyphens, at most {MaxSlug} characters";
        if (Flag is not null && OneLine(Flag) is null) return "the flag needs a one-line reason";
        if (Review is not null)
        {
            if (Flag is null) return "a review needs the flag it answers";
            if (!Enum.IsDefined(Review.Outcome)) return "the review outcome must be agreed, revised or escalated";
            if (OneLine(Review.Note) is null) return "the review needs a one-line note";
        }

        if (DependsOn is not null && DependsOn.Any(d => !SlugPattern.IsMatch(d))) return "a Depends-on id must be a ticket id: lower-case words joined by hyphens";
        if (Cards.Count == 0) return "Cards is empty: name an existing card id, or \"new: <one line>\"";
        foreach (var c in Cards)
        {
            if (!(c.StartsWith(NewPrefix, StringComparison.Ordinal) && OneLine(c[NewPrefix.Length..]) is not null) && !CardId.IsMatch(c))
            {
                return $"card \"{c}\" is neither an id such as BEH-ORCH-1 nor \"new: <one line>\"";
            }
        }

        foreach (var (name, items) in new[] { ("Notes", Notes), ("Files", Files) })
        {
            if (items.Any(i => OneLine(i) is null || i != i.Trim()))
            {
                return $"a {name} entry is empty, padded, or spans lines";
            }
        }

        return null;
    }

    private static string? OneLine(string s) =>
        string.IsNullOrWhiteSpace(s) || s.Contains('\n') || s.Contains('\r') ? null : s;

    /// <summary>The outcome of <see cref="Parse"/>: exactly one of the bundle and the reason it was refused.</summary>
    public sealed record Parsed(ContextBundle? Bundle, string? Error)
    {
        /// <summary>True when the text was a valid bundle.</summary>
        public bool Ok => Bundle is not null;
    }

    /// <summary>Reads a bundle back. Never throws on bad text: a malformed bundle is an <see cref="Parsed.Error"/> naming the line.</summary>
    public static Parsed Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return Fail("the bundle is empty");
        var lines = text.Replace("\r\n", "\n").Split('\n');
        var at = 0;

        if (!lines[at].StartsWith("# ", StringComparison.Ordinal)) return Fail("line 1 must be the title, \"# <title>\"");
        var title = lines[at++][2..].Trim();

        if (at >= lines.Length || !lines[at].StartsWith("Work-item:", StringComparison.Ordinal)) return Fail("line 2 must be \"Work-item: <slug>\"");
        var slug = lines[at++]["Work-item:".Length..].Trim();
        if (slug.Length == 0) return Fail("the work-item slug is missing");

        var flags = new List<string>();
        while (at < lines.Length && lines[at].StartsWith("Flag:", StringComparison.Ordinal))
        {
            flags.Add(lines[at++]["Flag:".Length..].Trim());
        }

        var flag = JoinFlags(flags);

        BundleReview? review = null;
        if (at < lines.Length && lines[at].StartsWith("Review:", StringComparison.Ordinal))
        {
            var body = lines[at++]["Review:".Length..].Trim();
            var split = body.IndexOf(ReviewSeparator.Trim(), StringComparison.Ordinal);
            var word = split < 0 ? body : body[..split].Trim();
            ReviewOutcome? outcome = word switch
            {
                "agreed" => ReviewOutcome.Agreed,
                "revised" => ReviewOutcome.Revised,
                "escalated" => ReviewOutcome.Escalated,
                _ => null,
            };
            if (outcome is null)
            {
                return Fail($"the review outcome \"{word}\" must be agreed, revised or escalated");
            }

            var note = split < 0 ? "" : body[(split + ReviewSeparator.Trim().Length)..].Trim();
            review = new BundleReview(outcome.Value, note);
        }

        IReadOnlyList<string>? dependsOn = null;
        if (at < lines.Length && lines[at].StartsWith("Depends-on:", StringComparison.Ordinal))
        {
            var ids = lines[at++]["Depends-on:".Length..].Split(',').Select(id => id.Trim()).ToList();
            if (ids.Any(id => !SlugPattern.IsMatch(id)))
            {
                return Fail("Depends-on names ticket ids, lower-case words joined by hyphens, separated by commas");
            }

            dependsOn = ids;
        }

        var lists = new Dictionary<string, List<string>>();
        foreach (var name in new[] { "Cards", "Notes", "Files" })
        {
            while (at < lines.Length && lines[at].Trim().Length == 0) at++;
            if (at >= lines.Length || lines[at].TrimEnd() != name + ":")
            {
                var got = at < lines.Length && SectionLine.IsMatch(lines[at]) ? $" (found \"{lines[at].TrimEnd()}\")" : "";
                return Fail($"expected the \"{name}:\" section at line {at + 1}{got}; sections are Cards, Notes, Files, Context, in that order");
            }

            at++;
            var items = new List<string>();
            for (; at < lines.Length; at++)
            {
                var line = lines[at];
                if (line.Trim().Length == 0) continue;
                if (line.StartsWith("- ", StringComparison.Ordinal))
                {
                    var item = line[2..].Trim();
                    items.Add(name == "Cards" ? StripCardNote(item) : item);
                    continue;
                }
                if (SectionLine.IsMatch(line))
                {
                    break;
                }

                return Fail($"line {at + 1} is not a \"- item\" in {name}");
            }

            lists[name] = items;
        }

        if (at >= lines.Length || lines[at].TrimEnd() != "Context:")
        {
            var got = at < lines.Length ? $" (found \"{lines[at].TrimEnd()}\")" : "";
            return Fail($"expected the \"Context:\" section at line {at + 1}{got}; sections are Cards, Notes, Files, Context, in that order");
        }

        var context = string.Join('\n', lines[(at + 1)..]).Trim();
        var bundle = new ContextBundle(title, slug, lists["Cards"], lists["Notes"], lists["Files"], context, flag, review, dependsOn);
        return bundle.Check() is { } why ? Fail(why) : new Parsed(bundle, null);

        static Parsed Fail(string why) => new(null, why);
    }

    private static readonly Regex AnnotatedCard = new(@"^(?<id>[A-Z][A-Z0-9]*(-[A-Z0-9]+)+)\s+\(.*\)\z", RegexOptions.Compiled);

    /// <summary>
    /// <c>BEH-TICKET-2 (changed: …)</c> is read as <c>BEH-TICKET-2</c>. Stages annotate the card they wrote or changed on
    /// the branch, and the spec on the branch already says what changed, so the note carries nothing the next stage
    /// needs. ticket-depends-on-tickets stopped on exactly this (2026-12-02). Anything else unusual is still refused.
    /// </summary>
    private static string StripCardNote(string card) =>
        AnnotatedCard.Match(card) is { Success: true } m ? m.Groups["id"].Value : card;

    /// <summary>
    /// Several Flag lines are one flag: their reasons joined by "; ", ending with the highest level any of them asked for,
    /// so adding a doubt never lowers the review it gets. A later stage adding its own flag under an earlier one stopped
    /// beh-users-7 (2026-12-02).
    /// </summary>
    private static string? JoinFlags(IReadOnlyList<string> flags)
    {
        if (flags.Count == 0) return null;
        if (flags.Count == 1 || flags.Any(f => f.Length == 0)) return flags.Count == 1 ? flags[0] : "";
        var level = flags.Max(FlagLevels.Of);
        var reasons = flags.Select(StripLevel).Where(r => r.Length > 0);
        return $"{string.Join("; ", reasons)} (level: {level.ToString().ToLowerInvariant()})";
    }

    private static string StripLevel(string flag)
    {
        var text = flag.TrimEnd();
        var open = text.LastIndexOf('(');
        return open >= 0 && text.EndsWith(')') && text[(open + 1)..].TrimStart().StartsWith("level", StringComparison.OrdinalIgnoreCase)
            ? text[..open].TrimEnd()
            : text;
    }
}
