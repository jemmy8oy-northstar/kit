using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Balenthiran.Kit.Abstractions.DataModels;
using Balenthiran.Kit.Abstractions.Exceptions;
using Balenthiran.Kit.Abstractions.Services;
using Balenthiran.Kit.DataModels.Models;

namespace Balenthiran.Kit.Services;

/// <summary>
/// Ported from <c>writer.js</c>; scored by <c>conformance/routes/writes.json</c>. Three
/// rules, each one a reason this is a splice and not a re-serialisation:
/// (1) edit an array of LINES, so the corpus keeps the comments <c>Parse</c> drops;
/// (2) re-parse the result and refuse what will not parse;
/// (3) refuse any edit that changes the meaning of a behaviour other than the target.
/// </summary>
public sealed class CorpusWriter(ICorpusParser parser) : ICorpusWriter
{
    private const string Indent = "  ";

    /// <summary>The deepest binding <see cref="AddBinding"/> writes: well under the ~60 at which reading the project back fails.</summary>
    public const int MaxBindingDepth = 16;

    private static readonly string Ws = CorpusParser.Ws;

    // `/^behaviour\s+([A-Z][A-Z0-9-]*)\s+"/` — JavaScript's `\s`, which is not .NET's.
    private static readonly Regex Header = new($@"\Gbehaviour[{Ws}]+([A-Z][A-Z0-9-]*)[{Ws}]+""", RegexOptions.Compiled);
    // kit#237: a `feature` block ends the behaviour above it, or an edit to that behaviour
    // would splice into the feature — and a remove would delete it. An `epic` block too (BEH-EPIC-2).
    private static readonly Regex FeatureHeader = new($@"\G(?:feature|epic|decision)[{Ws}]", RegexOptions.Compiled);
    private static readonly Regex BehaviourId =new(@"^[A-Z][A-Z0-9-]*\z", RegexOptions.Compiled);

    /// <inheritdoc />
    public IWriteResult AddStep(string text, string id, string line)
    {
        var step = Trim(line);
        if (step.Length == 0)
        {
            return WriteResult.Refuse("empty-step", "a step line cannot be blank");
        }

        // A step that is two lines would splice two in while every range here assumes one.
        if (line.Contains('\n', StringComparison.Ordinal))
        {
            return WriteResult.Refuse("multiline-step", "a step is one line; add them one at a time");
        }

        if (Block(text, id) is not { } b)
        {
            return WriteResult.Refuse("no-such-behaviour", $"no behaviour {id} in this corpus", Ids(text));
        }

        var lines = text.Split('\n').ToList();
        lines.Insert(b.End + 1, Indent + step);
        return Validate(text, string.Join('\n', lines), id);
    }

    /// <inheritdoc />
    public IWriteResult AddBehaviour(string text, string id, string title, string? actor = null, IReadOnlyList<string>? steps = null, string? source = null, string? reference = null)
    {
        if (!BehaviourId.IsMatch(id))
        {
            return WriteResult.Refuse("bad-id", $"a behaviour id is uppercase letters, digits and hyphens, got: {id}");
        }

        if (Ids(text).Contains(id, StringComparer.Ordinal))
        {
            return WriteResult.Refuse("duplicate-id", $"{id} is already in this corpus");
        }

        // The header grammar is `behaviour ID "title"`: a quote would end the title early.
        if (title.Contains('"', StringComparison.Ordinal) || title.Contains('\n', StringComparison.Ordinal))
        {
            return WriteResult.Refuse("bad-title", "a title cannot contain a double quote or a newline");
        }

        // 🔴 SetReview's note guard, on the route that creates: rule 3 exempts the TARGET, and
        // here that is the new block, so `x\n  review approved` would arrive pre-approved.
        if ((steps ?? []).Any(s => s.Contains('\n', StringComparison.Ordinal)))
        {
            return WriteResult.Refuse("multiline-step", "a step is one line; add them one at a time");
        }

        foreach (var (field, value) in new[] { ("actor", actor), ("source", source), ("ref", reference) })
        {
            if (value?.Contains('\n', StringComparison.Ordinal) ?? false)
            {
                return WriteResult.Refuse("multiline-field", $"a behaviour's {field} is one line; it cannot contain a newline");
            }
        }

        var output = new List<string> { $"behaviour {id} \"{title}\"" };
        if (!string.IsNullOrEmpty(actor))
        {
            output.Add($"{Indent}actor {actor}");
        }

        // `inferred` unless told otherwise: a UI is a machine, and silence means a human wrote it.
        output.Add($"{Indent}source {(string.IsNullOrEmpty(source) ? "inferred" : source)}{(string.IsNullOrEmpty(reference) ? string.Empty : " " + reference)}");

        // BEH-BOARD-20, his kit.notes.md 2026-10-25 12:34Z: "every item should be scored". A new card
        // comes in at 4, as the agent scores one it writes from a note (BEH-BOARD-12); it re-scores on reading it.
        // A caller's own priority step wins, rather than tripping the parser's second-priority refusal.
        if (!(steps ?? []).Any(s => FirstToken(s) == "priority"))
        {
            output.Add($"{Indent}priority 4");
        }

        foreach (var s in steps ?? [])
        {
            output.Add(Indent + Trim(s));
        }

        // Exactly one blank line before the new block, and the trailing newline kept,
        // whatever the file ended with — or every edit alternates two spellings.
        var after = $"{text.TrimEnd(CorpusParser.WsChars)}\n\n{string.Join('\n', output)}\n";
        return Validate(text, after, id);
    }

    /// <inheritdoc />
    public IWriteResult SetReview(string text, string id, string state, string? note = null)
    {
        var st = Trim(state);
        var nt = note is null ? string.Empty : Trim(note);
        if (st.Length == 0)
        {
            return WriteResult.Refuse("empty-review", "a review needs a state: unreviewed, approved, requested or denied");
        }

        // 🔴 A security guard, not tidiness: rule 3 exempts the TARGET, so a newline in a
        // note is the one way a caller's text could splice an extra line into it unpoliced.
        if (state.Contains('\n', StringComparison.Ordinal) || (note?.Contains('\n', StringComparison.Ordinal) ?? false))
        {
            return WriteResult.Refuse("multiline-review", "a review is one line; a state or a note cannot contain a newline");
        }

        if (Block(text, id) is not { } b)
        {
            return WriteResult.Refuse("no-such-behaviour", $"no behaviour {id} in this corpus", Ids(text));
        }

        var lines = text.Split('\n').ToList();
        var line = Indent + (nt.Length > 0 ? $"review {st} {nt}" : $"review {st}");

        if (!ReplaceReviewLines(lines, b.Start, b.End, line))
        {
            // Under `source`; failing that, `actor`; failing that, the header.
            var anchor = b.Start;
            for (var i = b.Start + 1; i <= b.End; i++)
            {
                var kw = FirstToken(lines[i]);
                if (kw == "actor")
                {
                    anchor = i;
                }

                if (kw == "source")
                {
                    anchor = i;
                    break;
                }
            }

            lines.Insert(anchor + 1, line);
        }

        // BEH-BOARD-25: approving a paused card resumes it, unless a needs-context line still blocks it.
        // Same write, so one commit; a re-found block keeps the indices honest after the insert above.
        if (st == "approved" && Block(string.Join('\n', lines), id) is { } nb)
        {
            var paused = -1;
            var blocked = false;
            for (var i = nb.Start + 1; i <= nb.End; i++)
            {
                var kw = FirstToken(lines[i]);
                if (kw == "paused")
                {
                    paused = i;
                }
                else if (kw == "needs-context")
                {
                    blocked = true;
                }
            }

            if (paused != -1 && !blocked)
            {
                lines.RemoveAt(paused);
            }
        }

        return Validate(text, string.Join('\n', lines), id);
    }

    /// <summary>
    /// BEH-ARCH-1 slice B1: the same review as <see cref="SetReview"/>, on a <c>decision</c> block.
    /// Only that block's <c>review</c> line is replaced (or appended when it has none); every
    /// other byte stays, and the result is refused unless the rest of the corpus parses identically.
    /// A denial must state its correction: the parser enforces it for a decision as for a behaviour.
    /// </summary>
    public IWriteResult SetDecisionReview(string text, string id, string state, string? note = null)
    {
        var st = Trim(state);
        var nt = note is null ? string.Empty : Trim(note);
        if (st.Length == 0)
        {
            return WriteResult.Refuse("empty-review", "a review needs a state: unreviewed, approved, requested or denied");
        }

        if (state.Contains('\n', StringComparison.Ordinal) || (note?.Contains('\n', StringComparison.Ordinal) ?? false))
        {
            return WriteResult.Refuse("multiline-review", "a review is one line; a state or a note cannot contain a newline");
        }

        if (DecisionBlock(text, id) is not { } b)
        {
            return WriteResult.Refuse("no-such-decision", $"no decision {id} in this corpus", DecisionIds(text));
        }

        var lines = text.Split('\n').ToList();
        var line = Indent + (nt.Length > 0 ? $"review {st} {nt}" : $"review {st}");
        if (!ReplaceReviewLines(lines, b.Start, b.End, line))
        {
            lines.Insert(b.End + 1, line);
        }

        var after = string.Join('\n', lines);
        IParsedCorpus oldCorpus;
        IParsedCorpus newCorpus;
        try
        {
            oldCorpus = parser.ParseCorpus(text, "before");
        }
        catch (CorpusParseException e)
        {
            return WriteResult.Refuse("corpus-already-invalid", $"the file did not parse before this edit: {e.Message}");
        }

        try
        {
            newCorpus = parser.ParseCorpus(after, "after");
        }
        catch (CorpusParseException e)
        {
            return WriteResult.Refuse("would-not-parse", e.Message);
        }

        // The edit is a decision's review, so nothing else may differ — behaviours, features, epics, or any other decision.
        if (Shape(oldCorpus.Features) != Shape(newCorpus.Features)
            || Shape(oldCorpus.Epics) != Shape(newCorpus.Epics)
            || Shape(oldCorpus.Behaviours) != Shape(newCorpus.Behaviours)
            || Shape(oldCorpus.Decisions.Where(d => d.Id != id).ToList()) != Shape(newCorpus.Decisions.Where(d => d.Id != id).ToList()))
        {
            return WriteResult.Refuse("collateral-change", $"something other than {id} changed, and only its review was meant to");
        }

        return new WriteResult { Ok = true, Text = after };
    }

    private static string Shape(IReadOnlyList<IBehaviour> behaviours) =>
        string.Join("\n", behaviours.Select(Shape));

    /// <summary>
    /// BEH-BOARD-16: adds or removes the bare <c>paused</c> line. The line goes under the last
    /// header-adjacent line, like the review line, so a pause reads as part of the card's head.
    /// Asking for the state it is already in rewrites nothing, so a double press is not a commit.
    /// </summary>
    public IWriteResult SetPaused(string text, string id, bool paused, string? until = null)
    {
        if (until is not null && !CorpusParser.IsoDate(until))
        {
            return WriteResult.Refuse("bad-date", "a paused-until date is YYYY-MM-DD");
        }

        var line = Indent + (until is null ? "paused" : $"paused until {until}");
        if (Block(text, id) is not { } b)
        {
            return WriteResult.Refuse("no-such-behaviour", $"no behaviour {id} in this corpus", Ids(text));
        }

        var lines = text.Split('\n').ToList();
        var at = -1;
        for (var i = b.Start + 1; i <= b.End; i++)
        {
            if (FirstToken(lines[i]) == "paused")
            {
                at = i;
                break;
            }
        }

        if (paused && at == -1)
        {
            // Under `priority` or `review` when present, else under the header, before any body line.
            var anchor = b.Start;
            for (var i = b.Start + 1; i <= b.End; i++)
            {
                if (FirstToken(lines[i]) is "review" or "priority" or "source" or "layer" or "in" or "pending" or "needs-context" or "on-dev")
                {
                    anchor = i;
                }
            }

            lines.Insert(anchor + 1, line);
        }
        else if (paused && until is not null)
        {
            // BEH-BOARD-26: pausing what is paused re-dates it ("ask again later"); the same date writes nothing new.
            if (lines[at] == line)
            {
                return new WriteResult { Ok = true, Text = text };
            }

            lines[at] = line;
        }
        else if (!paused && at != -1)
        {
            lines.RemoveAt(at);
        }
        else
        {
            return new WriteResult { Ok = true, Text = text };
        }

        return Validate(text, string.Join('\n', lines), id);
    }

    /// <summary>
    /// BEH-SETTINGS-4: adds the <c># kit:promote self</c> line after the file's last leading
    /// <c># kit:</c> directive (else at the very top), or removes every <c>kit:promote</c> line.
    /// Asking for the state the file is already in rewrites nothing, so a double press is no commit.
    /// </summary>
    public IWriteResult SetPromote(string text, bool on)
    {
        if (PromoteDirective.IsGranted(text) == on)
        {
            return new WriteResult { Ok = true, Text = text };
        }

        var lines = text.Split('\n').ToList();
        if (on)
        {
            lines.Insert(HeaderAnchor(lines) + 1, PromoteDirective.Line);
        }
        else
        {
            foreach (var i in PromoteDirective.Lines([.. lines]).Reverse())
            {
                lines.RemoveAt(i);
            }
        }

        return ValidatedEdit(text, string.Join('\n', lines));
    }

    /// <summary>
    /// BEH-ORCH-15: writes the <c># kit:pipeline on|off</c> line after the file's last leading
    /// <c># kit:</c> directive (else at the very top), removing every existing <c>kit:pipeline</c> line
    /// first. Unlike promote, off is written too, to override a starting value of on. Asking for what
    /// the file already says rewrites nothing.
    /// </summary>
    public IWriteResult SetPipeline(string text, bool on)
    {
        if (PipelineDirective.Read(text) == on && PipelineDirective.Lines(text.Split('\n')).Count() == 1)
        {
            return new WriteResult { Ok = true, Text = text };
        }

        var lines = text.Split('\n').ToList();
        foreach (var i in PipelineDirective.Lines([.. lines]).Reverse())
        {
            lines.RemoveAt(i);
        }

        lines.Insert(HeaderAnchor(lines) + 1, PipelineDirective.Line(on));
        return ValidatedEdit(text, string.Join('\n', lines));
    }

    /// <summary>
    /// BEH-CONFLICT-2: sets the file's <c># kit:conflicts</c> line to <c>ask</c> or <c>wait</c>, replacing the
    /// first and dropping the rest, else adding it after the leading directives. The default, <c>build</c>,
    /// is stored as no line, so it removes every one. Asking for what the file already says rewrites nothing.
    /// </summary>
    public IWriteResult SetConflictMode(string text, string mode)
    {
        if (!ConflictsDirective.Modes.Contains(mode))
        {
            return WriteResult.Refuse("bad-mode", $"conflicts must be one of {string.Join(", ", ConflictsDirective.Modes)}");
        }

        return SetChoiceLine(text, mode == ConflictsDirective.Build, ConflictsDirective.Lines, ConflictsDirective.Line(mode));
    }

    /// <summary>
    /// BEH-ARCH-3: sets the file's <c># kit:depth</c> line to <c>goals</c> or <c>architecture</c>, as
    /// <see cref="SetConflictMode"/> does for conflicts; the default, <c>behaviours</c>, is no line.
    /// </summary>
    public IWriteResult SetDepth(string text, string mode)
    {
        if (!DepthDirective.Modes.Contains(mode))
        {
            return WriteResult.Refuse("bad-mode", $"depth must be one of {string.Join(", ", DepthDirective.Modes)}");
        }

        return SetChoiceLine(text, mode == DepthDirective.Behaviours, DepthDirective.Lines, DepthDirective.Line(mode));
    }

    /// <summary>
    /// BEH-ORCH-13: sets the file's <c># kit:review</c> line to <c>daily</c>, <c>every-two-days</c> or <c>weekly</c>, as
    /// <see cref="SetConflictMode"/> does for conflicts; the default, <c>off</c>, is no line.
    /// </summary>
    public IWriteResult SetReviewCadence(string text, string mode)
    {
        if (!ReviewDirective.Modes.Contains(mode))
        {
            return WriteResult.Refuse("bad-mode", $"cadence must be one of {string.Join(", ", ReviewDirective.Modes)}");
        }

        return SetChoiceLine(text, mode == ReviewDirective.Off, ReviewDirective.Lines, ReviewDirective.Line(mode));
    }

    /// <summary>
    /// BEH-SECAGENT-1: sets the file's <c># kit:security on</c> line, as <see cref="SetReviewCadence"/> does for the review;
    /// off, the default, is no line.
    /// </summary>
    public IWriteResult SetSecurity(string text, bool on) =>
        SetChoiceLine(text, !on, SecurityDirective.Lines, SecurityDirective.Line(true));

    /// <summary>
    /// A per-project choice stored as one <c># kit:</c> line: the default removes every such line, any other
    /// replaces the first and drops the rest, else adds it after the leading directives. No change rewrites nothing.
    /// </summary>
    private IWriteResult SetChoiceLine(string text, bool isDefault, Func<string[], IEnumerable<int>> find, string wanted)
    {
        var lines = text.Split('\n').ToList();
        var existing = find([.. lines]).ToList();
        if (isDefault)
        {
            if (existing.Count == 0)
            {
                return new WriteResult { Ok = true, Text = text };
            }

            foreach (var i in existing.AsEnumerable().Reverse())
            {
                lines.RemoveAt(i);
            }
        }
        else if (existing.Count > 0)
        {
            if (existing.Count == 1 && lines[existing[0]].TrimEnd('\r') == wanted)
            {
                return new WriteResult { Ok = true, Text = text };
            }

            lines[existing[0]] = wanted;
            foreach (var i in existing.Skip(1).Reverse())
            {
                lines.RemoveAt(i);
            }
        }
        else
        {
            lines.Insert(HeaderAnchor(lines) + 1, wanted);
        }

        return ValidatedEdit(text, string.Join('\n', lines));
    }

    /// <summary>
    /// BEH-NARR-2: adds the <c># kit:goal maintained</c> line after the file's last leading
    /// <c># kit:</c> directive (else at the very top), or removes every <c>kit:goal</c> line.
    /// Asking for the state the file is already in rewrites nothing.
    /// </summary>
    public IWriteResult SetGoalMaintained(string text, bool on)
    {
        if (GoalDirective.IsMaintained(text) == on)
        {
            return new WriteResult { Ok = true, Text = text };
        }

        var lines = text.Split('\n').ToList();
        if (on)
        {
            lines.Insert(HeaderAnchor(lines) + 1, GoalDirective.Line);
        }
        else
        {
            foreach (var i in GoalDirective.Lines([.. lines]).Reverse())
            {
                lines.RemoveAt(i);
            }
        }

        return ValidatedEdit(text, string.Join('\n', lines));
    }

    /// <summary>
    /// BEH-SETTINGS-5: sets the file's <c># kit:idle</c> line to <paramref name="mode"/>, replacing the
    /// first and dropping any others, else adding it after the last leading <c># kit:</c> directive.
    /// Asking for what the file already says rewrites nothing; the default with no line is already that.
    /// </summary>
    public IWriteResult SetIdle(string text, string mode) =>
        IdleDirective.Modes.Contains(mode)
            ? SetIdleOrder(text, IdleDirective.OrderOfMode(mode))
            : WriteResult.Refuse("bad-mode", $"idle must be one of {string.Join(", ", IdleDirective.Modes)}");

    /// <summary>
    /// BEH-SETTINGS-6: sets the <c># kit:idle</c> line to <paramref name="order"/> (empty is <c>none</c>),
    /// replacing the first and dropping the rest, else adding it after the leading directives.
    /// </summary>
    public IWriteResult SetIdleOrder(string text, IReadOnlyList<string> order)
    {
        if (order.Any(i => !IdleDirective.Items.Contains(i)) || order.Distinct().Count() != order.Count)
        {
            return WriteResult.Refuse("bad-order", $"idle order may hold each of {string.Join(", ", IdleDirective.Items)} at most once");
        }

        if (IdleDirective.ReadOrder(text).SequenceEqual(order))
        {
            return new WriteResult { Ok = true, Text = text };
        }

        var lines = text.Split('\n').ToList();
        var existing = IdleDirective.Lines([.. lines]).ToList();
        if (existing.Count > 0)
        {
            lines[existing[0]] = IdleDirective.Line(order);
            foreach (var i in existing.Skip(1).Reverse())
            {
                lines.RemoveAt(i);
            }
        }
        else
        {
            lines.Insert(HeaderAnchor(lines) + 1, IdleDirective.Line(order));
        }

        return ValidatedEdit(text, string.Join('\n', lines));
    }

    /// <summary>
    /// BEH-SETTINGS-7: sets the <c># kit:wake</c> line to <paramref name="at"/>, replacing the first and
    /// dropping the rest, else adding it after the leading directives.
    /// </summary>
    public IWriteResult SetWake(string text, DateTimeOffset at)
    {
        var lines = text.Split('\n').ToList();
        var existing = WakeDirective.Lines([.. lines]).ToList();
        if (existing.Count > 0)
        {
            lines[existing[0]] = WakeDirective.Line(at);
            foreach (var i in existing.Skip(1).Reverse())
            {
                lines.RemoveAt(i);
            }
        }
        else
        {
            lines.Insert(HeaderAnchor(lines) + 1, WakeDirective.Line(at));
        }

        return ValidatedEdit(text, string.Join('\n', lines));
    }

    /// <summary>
    /// BEH-FLAGS-1: sets one feature's switch for one group as a <c># kit:switch</c> comment line. The
    /// default (on for the operator, off for testers) is stored as no line, so setting it back removes
    /// the line; anything else replaces the first line for that feature and group, drops repeats, or is
    /// added after the last switch line (else after the leading directives). Every other line is untouched.
    /// </summary>
    public IWriteResult SetSwitch(string text, string feature, string group, bool on)
    {
        if (!SwitchDirective.IsFeatureId(feature))
        {
            return WriteResult.Refuse("bad-feature", "a feature id looks like FEAT-NAME");
        }

        if (!SwitchDirective.Groups.Contains(group))
        {
            return WriteResult.Refuse("bad-group", $"group must be one of {string.Join(", ", SwitchDirective.Groups)}");
        }

        var lines = text.Split('\n').ToList();
        var existing = SwitchDirective.Lines([.. lines], feature, group).ToList();
        if (on == SwitchDirective.DefaultFor(group))
        {
            if (existing.Count == 0)
            {
                return new WriteResult { Ok = true, Text = text };
            }

            foreach (var i in existing.AsEnumerable().Reverse())
            {
                lines.RemoveAt(i);
            }
        }
        else if (existing.Count > 0)
        {
            var wanted = SwitchDirective.Line(feature, group, on);
            if (existing.Count == 1 && lines[existing[0]].TrimEnd('\r') == wanted)
            {
                return new WriteResult { Ok = true, Text = text };
            }

            lines[existing[0]] = wanted;
            foreach (var i in existing.Skip(1).Reverse())
            {
                lines.RemoveAt(i);
            }
        }
        else
        {
            var last = SwitchDirective.LastLine([.. lines]);
            lines.Insert((last >= 0 ? last : HeaderAnchor(lines)) + 1, SwitchDirective.Line(feature, group, on));
        }

        return ValidatedEdit(text, string.Join('\n', lines));
    }

    /// <summary>The index of the last leading <c># kit:</c> directive line, or -1 when the header has none.</summary>
    private static int HeaderAnchor(List<string> lines)
    {
        var anchor = -1;
        var files = 0;
        for (var i = 0; i < lines.Count; i++)
        {
            var t = lines[i].Trim(CorpusParser.WsChars);
            if (t.Length > 0 && !t.StartsWith('#'))
            {
                break;
            }

            // claude-code-bot#151: in a composed feature tree the header is the first file's (project.kit),
            // so a directive never lands in the file after it.
            if (lines[i].StartsWith(CorpusParser.FileMarker, StringComparison.Ordinal) && ++files > 1)
            {
                break;
            }

            if (t.StartsWith('#') && t[1..].TrimStart(CorpusParser.WsChars).StartsWith("kit:", StringComparison.Ordinal))
            {
                anchor = i;
            }
        }

        return anchor;
    }

    /// <summary>A file-level edit is written only if the file parsed before it and parses after it.</summary>
    private IWriteResult ValidatedEdit(string before, string after)
    {
        try
        {
            parser.ParseCorpus(before, "before");
        }
        catch (CorpusParseException e)
        {
            return WriteResult.Refuse("corpus-already-invalid", $"the file did not parse before this edit: {e.Message}");
        }

        try
        {
            parser.ParseCorpus(after, "after");
        }
        catch (CorpusParseException e)
        {
            return WriteResult.Refuse("would-not-parse", e.Message);
        }

        return new WriteResult { Ok = true, Text = after };
    }

    /// <summary>
    /// BEH-INBOX-1: replaces the <c>priority</c> line, or adds one under the last header-adjacent line.
    /// Only 1 to 5 is written; the parser would refuse the file otherwise.
    /// </summary>
    public IWriteResult SetPriority(string text, string id, int priority)
    {
        if (priority is < 1 or > 5)
        {
            return WriteResult.Refuse("bad-priority", "priority wants 1 (first) to 5");
        }

        if (Block(text, id) is not { } b)
        {
            return WriteResult.Refuse("no-such-behaviour", $"no behaviour {id} in this corpus", Ids(text));
        }

        var lines = text.Split('\n').ToList();
        var line = Indent + $"priority {priority}";
        var at = -1;
        var anchor = b.Start;
        for (var i = b.Start + 1; i <= b.End; i++)
        {
            var kw = FirstToken(lines[i]);
            if (kw == "priority")
            {
                at = i;
                break;
            }

            if (kw is "review" or "source" or "layer" or "in" or "actor")
            {
                anchor = i;
            }
        }

        if (at != -1)
        {
            if (lines[at] == line)
            {
                return new WriteResult { Ok = true, Text = text };
            }

            lines[at] = line;
        }
        else
        {
            lines.Insert(anchor + 1, line);
        }

        return Validate(text, string.Join('\n', lines), id);
    }

    /// <summary>
    /// Removes lines <c>Start..End</c> of the block and nothing else: comments and blanks that
    /// precede or trail it belong to neighbours and survive. Exactly ONE separator blank goes
    /// with it — the one after it when a block follows, else the one before it — so
    /// <see cref="AddBehaviour"/> (which writes one blank, then the block) and this are inverses
    /// and neither accumulates nor eats blank lines.
    /// </summary>
    public IWriteResult RemoveBehaviour(string text, string id)
    {
        if (Block(text, id) is not { } b)
        {
            return WriteResult.Refuse("no-such-behaviour", $"no behaviour {id} in this corpus", Ids(text));
        }

        IReadOnlyList<IBehaviour> ast;
        try
        {
            ast = parser.Parse(text, "corpus");
        }
        catch (CorpusParseException e)
        {
            return WriteResult.Refuse("corpus-already-invalid", $"the file did not parse before this edit: {e.Message}");
        }

        // A behaviour naming itself is not a dangling reference once it is gone.
        var referrers = new List<string>();
        foreach (var other in ast.Where(o => o.Id != id))
        {
            foreach (var r in other.Serves.Concat(other.Cites).Where(r => r.Id == id))
            {
                referrers.Add($"{other.Id} (line {r.At[(r.At.LastIndexOf(':') + 1)..]})");
            }
        }

        if (referrers.Count > 0)
        {
            return WriteResult.Refuse("still-referenced", $"{id} is still referenced by {string.Join(", ", referrers)}; remove those references first");
        }

        var lines = text.Split('\n').ToList();
        var from = b.Start;
        var count = b.End - b.Start + 1;
        var next = b.End + 1;
        if (next < lines.Count - 1 && Trim(lines[next]).Length == 0)
        {
            count++;
        }
        else if (b.Start > 0 && Trim(lines[b.Start - 1]).Length == 0)
        {
            from--;
            count++;
        }

        lines.RemoveRange(from, count);
        return Validate(text, string.Join('\n', lines), id);
    }

    /// <inheritdoc />
    public IWriteResult UpdateStep(string text, string id, int index, string line)
    {
        var step = Trim(line);
        if (step.Length == 0)
        {
            return WriteResult.Refuse("empty-step", "a step line cannot be blank");
        }

        if (line.Contains('\n', StringComparison.Ordinal))
        {
            return WriteResult.Refuse("multiline-step", "a step is one line; add them one at a time");
        }

        if (Block(text, id) is null)
        {
            return WriteResult.Refuse("no-such-behaviour", $"no behaviour {id} in this corpus", Ids(text));
        }

        if (Target(text, id) is not { } before)
        {
            return WriteResult.Refuse("corpus-already-invalid", "the file did not parse before this edit");
        }

        if (index < 0 || index >= before.Steps.Count)
        {
            return WriteResult.Refuse("no-such-step", $"{id} has {before.Steps.Count} step(s), so there is no step {index}");
        }

        var lines = text.Split('\n').ToList();
        var at = before.Steps[index].At;
        var n = int.Parse(at[(at.LastIndexOf(':') + 1)..], System.Globalization.CultureInfo.InvariantCulture) - 1;
        var indent = lines[n][..(lines[n].Length - lines[n].TrimStart(CorpusParser.WsChars).Length)];
        // A CRLF corpus keeps its `\r`, or the one edited line would be the only LF line in it.
        lines[n] = indent + step + (lines[n].EndsWith('\r') ? "\r" : string.Empty);

        // Rule 3 exempts the target, so the target is policed here: `review approved` typed into a
        // step box parses, and without this would approve the behaviour it was meant to describe.
        // The count is the whole check: one line replaced and still a step can change nothing else.
        var r = Validate(text, string.Join('\n', lines), id);
        return r.Ok && Target(r.Text!, id)!.Steps.Count != before.Steps.Count
            ? WriteResult.Refuse("not-a-step", "a step starts with given, when, then or contract")
            : r;
    }

    /// <inheritdoc />
    public IWriteResult Retitle(string text, string id, string title)
    {
        var t = Trim(title);
        if (t.Length == 0)
        {
            return WriteResult.Refuse("bad-title", "a title cannot be blank");
        }

        if (title.Contains('"', StringComparison.Ordinal) || title.Contains('\n', StringComparison.Ordinal))
        {
            return WriteResult.Refuse("bad-title", "a title cannot contain a double quote or a newline");
        }

        if (Block(text, id) is not { } b)
        {
            return WriteResult.Refuse("no-such-behaviour", $"no behaviour {id} in this corpus", Ids(text));
        }

        // The parser reads `behaviour ID "(.*)"` — greedy, so the title runs to the LAST quote, and
        // a hand-written title may hold quotes of its own. Closing at the next quote instead would
        // keep the tail of the old title, and Validate cannot see it because the target is exempt.
        // Nothing else can move: the new title holds no quote, so only the title is rewritten.
        var lines = text.Split('\n').ToList();
        var header = lines[b.Start];
        var open = header.IndexOf('"', StringComparison.Ordinal);
        var close = header.LastIndexOf('"');
        lines[b.Start] = header[..(open + 1)] + t + header[close..];

        return Validate(text, string.Join('\n', lines), id);
    }

    /// <summary>The target as parsed now, or null if the file does not parse.</summary>
    private IBehaviour? Target(string text, string id)
    {
        try
        {
            return parser.Parse(text, "before").FirstOrDefault(x => x.Id == id);
        }
        catch (CorpusParseException)
        {
            return null;
        }
    }

    /// <inheritdoc />
    public IWriteResult AddBinding(string text, string noun, JsonElement value, IReadOnlyDictionary<string, IReadOnlyList<string>> corpora, string app)
    {
        JsonNode? parsed;
        try
        {
            using var doc = JsonDocument.Parse(text, new JsonDocumentOptions { MaxDepth = int.MaxValue / 2 });
            parsed = JsValue.FromElement(doc.RootElement);
        }
        catch (JsonException)
        {
            return WriteResult.Refuse("bindings-already-invalid", "bindings.json did not parse before this edit: it is not valid JSON");
        }

        if (parsed is not JsonObject bindings)
        {
            return WriteResult.Refuse("bindings-already-invalid", "bindings.json is not a JSON object");
        }

        var key = Trim(noun);
        if (!IsNoun(key))
        {
            return WriteResult.Refuse("bad-noun", $"a noun is <kind>:<Name>, lowercase kind and a capitalised name, got: {noun}");
        }

        // Rebinding changes what every behaviour mentioning the noun generates — not a click.
        if (bindings.TryGetPropertyValue(key, out var existing))
        {
            return new WriteResult
            {
                Ok = false,
                Error = "already-bound",
                Reason = $"{key} is already bound to {JsValue.Compact(existing)} — rebinding changes every corpus that mentions it, so it is not a click",
                Current = existing?.DeepClone(),
            };
        }

        if (value.ValueKind != JsonValueKind.Object)
        {
            return WriteResult.Refuse("bad-binding", "a binding is a JSON object, e.g. {\"role\":\"button\",\"name\":\"Add habit\"}");
        }

        if (!value.EnumerateObject().Any())
        {
            return WriteResult.Refuse("bad-binding", "an empty binding binds nothing — it would satisfy no verb and still count as bound");
        }

        // C# only: V8 takes any depth, but here a binding nested ~60 deep is written and then
        // breaks every later read of the project, and ~17,000 deep overflows the stack inside
        // FromElement and kills the server. A real binding nests 3 deep at most.
        if (JsValue.Depth(value) > MaxBindingDepth)
        {
            return WriteResult.Refuse("bad-binding", $"a binding nests at most {MaxBindingDepth} levels deep — e.g. {{\"role\":\"button\",\"name\":\"Add habit\"}} is 1");
        }

        // writer.js's round-trip and collateral checks guard against values JSON cannot
        // carry (undefined, functions). A value that arrived AS JSON always survives, so
        // here they could never fire, and are not restated as code nothing can reach.
        var after = (JsonObject)bindings.DeepClone();
        after[key] = JsValue.FromElement(value);

        return new WriteResult
        {
            Ok = true,
            Text = JsValue.Indented(after) + "\n",
            Noun = key,
            SharedWith = corpora.Where(c => c.Key != app && c.Value.Contains(key, StringComparer.Ordinal)).Select(c => c.Key).OrderBy(a => a, StringComparer.Ordinal).ToList(),
        };
    }

    /// <inheritdoc />
    public IReadOnlyDictionary<string, IReadOnlyList<string>> CorpusNouns(IReadOnlyDictionary<string, string> corpora, List<string> skipped)
    {
        var output = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        foreach (var (app, text) in corpora)
        {
            try
            {
                var names = parser.Parse(text, app + ".beh")
                    .SelectMany(b => b.Steps)
                    .SelectMany(s => s.Refs)
                    .Where(r => r.Kind != "literal")
                    .Select(r => $"{r.Kind}:{r.Name}")
                    .Distinct(StringComparer.Ordinal)
                    .OrderBy(n => n, StringComparer.Ordinal)
                    .ToList();
                output[app] = names;
            }
            catch (CorpusParseException)
            {
                // Skipped, not fatal — but REPORTED, or "could not look" reads as "nothing collides".
                skipped.Add(app);
            }
        }

        return output;
    }

    /// <summary>
    /// Is this string exactly one noun, by the PARSER's definition? Asked of the parser's
    /// own step grammar, and then required to spell the whole input back.
    /// </summary>
    private static bool IsNoun(string s)
    {
        var t = Trim(s);
        if (t.Length == 0)
        {
            return false;
        }

        var step = CorpusParser.ParseStep("noun-check", t, "noun-check");
        if (step.Holes.Count != 0 || step.Refs.Count != 1)
        {
            return false;
        }

        var r = step.Refs[0];
        return r.Kind != "literal" && $"{r.Kind}:{r.Name}" == t;
    }

    /// <summary>The one gate every edit goes through. Never throws, never writes.</summary>
    private WriteResult Validate(string before, string after, string id)
    {
        IParsedCorpus oldCorpus;
        IParsedCorpus newCorpus;
        try
        {
            oldCorpus = parser.ParseCorpus(before, "before");
        }
        catch (CorpusParseException e)
        {
            // Already broken: say so, rather than blaming the edit for someone else's syntax.
            return WriteResult.Refuse("corpus-already-invalid", $"the file did not parse before this edit: {e.Message}");
        }

        try
        {
            newCorpus = parser.ParseCorpus(after, "after");
        }
        catch (CorpusParseException e)
        {
            return WriteResult.Refuse("would-not-parse", e.Message);
        }

        // Every write targets one behaviour, so no feature may change at all (kit#237).
        if (Shape(oldCorpus.Features) != Shape(newCorpus.Features))
        {
            return WriteResult.Refuse("collateral-change", $"a feature changed, and only {id} was meant to");
        }

        if (Shape(oldCorpus.Epics) != Shape(newCorpus.Epics))
        {
            return WriteResult.Refuse("collateral-change", $"an epic changed, and only {id} was meant to");
        }

        if (Shape(oldCorpus.Decisions) != Shape(newCorpus.Decisions))
        {
            return WriteResult.Refuse("collateral-change", $"a decision changed, and only {id} was meant to");
        }

        var oldAst = oldCorpus.Behaviours;
        var newAst = newCorpus.Behaviours;

        // `new Map(ast.map(b => [b.id, b]))`: first position, last value.
        var (oldIds, oldById) = ById(oldAst);
        var (newIds, newById) = ById(newAst);
        foreach (var bid in oldIds)
        {
            if (bid == id)
            {
                continue;
            }

            if (!newById.TryGetValue(bid, out var n))
            {
                return WriteResult.Refuse("collateral-change", $"{bid} disappeared from the corpus");
            }

            if (Shape(n) != Shape(oldById[bid]))
            {
                return WriteResult.Refuse("collateral-change", $"{bid} changed, and only {id} was meant to");
            }
        }

        foreach (var bid in newIds)
        {
            if (bid != id && !oldById.ContainsKey(bid))
            {
                return WriteResult.Refuse("collateral-change", $"{bid} appeared, and only {id} was meant to");
            }
        }

        return new WriteResult { Ok = true, Text = after };
    }

    private static (List<string> Order, Dictionary<string, IBehaviour> ById) ById(IReadOnlyList<IBehaviour> ast)
    {
        var order = new List<string>();
        var byId = new Dictionary<string, IBehaviour>(StringComparer.Ordinal);
        foreach (var b in ast)
        {
            if (!byId.ContainsKey(b.Id))
            {
                order.Add(b.Id);
            }

            byId[b.Id] = b;
        }

        return (order, byId);
    }

    /// <summary>
    /// A comparable projection of one behaviour's MEANING, from the AST rather than the
    /// lines — a reformatted line that parses identically is not a change.
    /// </summary>
    private static string Shape(IBehaviour b) => JsonSerializer.Serialize(new
    {
        id = b.Id,
        title = b.Title,
        actor = b.Actor,
        steps = b.Steps.Select(s => $"{s.Kind}|{s.Verb}||{s.Text}").ToList(),
        provides = b.Provides.Select(p => $"{p.Kind}:{p.Name}.{p.Slot}={string.Join(',', p.Value)}").ToList(),
        serves = b.Serves.Select(s => s.Id).ToList(),
        source = new { origin = b.Source.Origin, @ref = b.Source.Ref },
        review = new { state = b.Review.State, note = b.Review.Note },
        pending = b.Pending,
        layer = b.Layer,
        priority = b.Priority,
        paused = b.Paused,
        pausedUntil = b.PausedUntil,
        needsContext = b.NeedsContext,
        onDev = b.OnDev,
        asks = b.Asks,
        options = b.Options.Select(o => $"{o.Label}|{o.Consequence}").ToList(),
        recommend = b.Recommend is { } r ? $"{r.Label}|{r.Why}" : null,
        against = b.Against,
        cites = b.Cites.Select(c => c.Id).ToList(),
        @in = b.In.Select(t => t.Id).ToList(),
        dependsOn = b.DependsOn.Select(t => t.Id).ToList(),
    });

    private static string Shape(IReadOnlyList<IFeature> features) =>
        JsonSerializer.Serialize(features.Select(f => new { id = f.Id, title = f.Title, @in = f.In.Select(t => t.Id).ToList(), stage = f.Stage, epics = f.Epics.Select(t => t.Id).ToList() }));

    private static string Shape(IReadOnlyList<IEpic> epics) =>
        JsonSerializer.Serialize(epics.Select(e => new { id = e.Id, title = e.Title }));

    private static string Shape(IReadOnlyList<IDecision> decisions) =>
        JsonSerializer.Serialize(decisions.Select(d => new
        {
            id = d.Id, title = d.Title, part = d.Part, chosen = d.Chosen, considered = d.Considered, because = d.Because,
            source = new { origin = d.Source.Origin, @ref = d.Source.Ref },
            review = new { state = d.Review.State, note = d.Review.Note },
        }));

    /// <summary>
    /// One behaviour's line range. <c>End</c> is its LAST CONTENT line, so blanks and
    /// comments trailing it — which introduce the NEXT block — stay outside.
    /// </summary>
    private static (int Start, int End)? Block(string text, string id)
    {
        var lines = text.Split('\n');
        var start = -1;
        for (var i = 0; i < lines.Length; i++)
        {
            if (Header.Match(lines[i]) is { Success: true } m && m.Groups[1].Value == id)
            {
                start = i;
                break;
            }
        }

        if (start == -1)
        {
            return null;
        }

        var end = start;
        for (var i = start + 1; i < lines.Length; i++)
        {
            // claude-code-bot#151: a block ends with its file in a composed feature tree.
            if (Header.IsMatch(lines[i]) || FeatureHeader.IsMatch(lines[i]) || lines[i].StartsWith(CorpusParser.FileMarker, StringComparison.Ordinal))
            {
                break;
            }

            var t = Trim(lines[i]);
            if (t.Length > 0 && !t.StartsWith('#'))
            {
                end = i;
            }
        }

        return (start, end);
    }

    // `decision ADR-<ID> "` — the parser's DecisionLine, anchored for one line.
    private static readonly Regex DecisionHeader = new($@"\Gdecision[{Ws}]+(ADR-[A-Z0-9-]+)[{Ws}]+""", RegexOptions.Compiled);
    private static readonly Regex AnyHeader = new($@"\G(?:behaviour|feature|epic|decision)[{Ws}]", RegexOptions.Compiled);

    /// <summary>One decision's line range; <c>End</c> is its last content line, as for <see cref="Block"/>.</summary>
    private static (int Start, int End)? DecisionBlock(string text, string id)
    {
        var lines = text.Split('\n');
        var start = -1;
        for (var i = 0; i < lines.Length; i++)
        {
            if (DecisionHeader.Match(lines[i]) is { Success: true } m && m.Groups[1].Value == id)
            {
                start = i;
                break;
            }
        }

        if (start == -1)
        {
            return null;
        }

        var end = start;
        for (var i = start + 1; i < lines.Length; i++)
        {
            if (AnyHeader.IsMatch(lines[i]) || lines[i].StartsWith(CorpusParser.FileMarker, StringComparison.Ordinal))
            {
                break;
            }

            var t = Trim(lines[i]);
            if (t.Length > 0 && !t.StartsWith('#'))
            {
                end = i;
            }
        }

        return (start, end);
    }

    private static List<string> DecisionIds(string text) =>
        text.Split('\n').Select(l => DecisionHeader.Match(l)).Where(m => m.Success).Select(m => m.Groups[1].Value).ToList();

    /// <summary>
    /// Every behaviour id, in order. JavaScript's <c>/^…/gm</c> starts a line after
    /// <c>\n</c>, <c>\r</c>, U+2028 and U+2029 — not after <c>\n</c> alone, as .NET's does.
    /// </summary>
    private static List<string> Ids(string text)
    {
        var ids = new List<string>();
        for (var p = 0; p < text.Length; p++)
        {
            if (p > 0 && text[p - 1] is not ('\n' or '\r' or '\u2028' or '\u2029'))
            {
                continue;
            }

            if (Header.Match(text, p) is { Success: true } m)
            {
                ids.Add(m.Groups[1].Value);
            }
        }

        return ids;
    }

    /// <summary><c>line.trim().split(/\s+/)[0]</c>.</summary>
    /// <summary>
    /// BEH-ADJ-1: a verdict answers every <c>review</c> line of its block. A card can carry two (an
    /// agent's <c>review requested</c> added under <c>review unreviewed</c>), and the parser reads
    /// the LAST, so rewriting only the first left the request in force and his verdict changed
    /// nothing (BEH-NAV-5 and BEH-SCHED-1, 2026-12-10). The verdict takes the first line's place and
    /// the others go. False when the block has no review line.
    /// </summary>
    private static bool ReplaceReviewLines(List<string> lines, int start, int end, string line)
    {
        var at = new List<int>();
        for (var i = start + 1; i <= end; i++)
        {
            if (FirstToken(lines[i]) == "review")
            {
                at.Add(i);
            }
        }

        if (at.Count == 0)
        {
            return false;
        }

        lines[at[0]] = line;
        for (var k = at.Count - 1; k > 0; k--)
        {
            lines.RemoveAt(at[k]);
        }

        return true;
    }

    private static string FirstToken(string line)
    {
        var t = Trim(line);
        var i = t.IndexOfAny(CorpusParser.WsChars);
        return i < 0 ? t : t[..i];
    }

    private static string Trim(string s) => s.Trim(CorpusParser.WsChars);
}
