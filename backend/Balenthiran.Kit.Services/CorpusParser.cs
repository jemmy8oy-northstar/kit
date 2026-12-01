using System.Text.RegularExpressions;

using Balenthiran.Kit.Abstractions.DataModels;
using Balenthiran.Kit.Abstractions.Exceptions;
using Balenthiran.Kit.Abstractions.Services;
using Balenthiran.Kit.DataModels.Models;

namespace Balenthiran.Kit.Services;

/// <summary>
/// Stage 1 of the engine: text in, behaviour tree out.
///
/// A direct port of <c>parse</c> and <c>parseStep</c> in
/// <c>prototypes/behaviour-ast/kit.js</c>, verified by reproducing the
/// <c>parse</c> section of every committed conformance golden byte-for-byte. The
/// Node engine is the specification; where this file and that one disagree, that
/// one is right.
///
/// Line-based on purpose: James's requirement is that a human can write the tree
/// by hand, and YAML and JSON both fail that on punctuation alone.
/// </summary>
public sealed class CorpusParser : ICorpusParser
{
    private static readonly HashSet<string> StepKeys = ["given", "when", "then", "contract"];

    // kit#89: `ux` (an e2e test proves it — the default, and everything Kit did
    // before layers), `technical` (a backend unit test), `ui` (accepted, refused
    // by the gate until visual checks are designed).
    private static readonly HashSet<string> Layers = ["ux", "technical", "ui"];

    // BEH-ARCH-1: the parts of the system a decision can belong to, in the order the page shows them.
    internal static readonly string[] DecisionParts = ["frontend", "backend", "data", "deployment"];

    // FEAT-STAGES (kit.notes.md 2026-10-19 08:23Z, BEH-STAGE-1 approved 13:39Z): the stages
    // stages in his order. A list, not a set, because the order is the board's columns.
    internal static readonly string[] Stages = ["problem", "ux", "logic", "architecture", "development", "ui"];

    // ── Whitespace, which is NOT `\s` ───────────────────────────────────────
    //
    // ⚠️ .NET's `\s` and JavaScript's `\s` are different sets, and the goldens
    // cannot tell them apart because no corpus contains a character in the
    // disagreement. .NET's includes U+0085 (NEXT LINE) and excludes U+FEFF
    // (BYTE ORDER MARK); JavaScript's is the reverse. A corpus saved by an editor
    // that writes a BOM would therefore parse differently under a `\s` port — the
    // first keyword would be `﻿behaviour` and every line would be outside a
    // behaviour.
    //
    // So the class is written out: ECMA-262's WhiteSpace plus LineTerminator,
    // which is also exactly what `String.prototype.trim` removes. Stated once as
    // regex source and once as characters. `WhitespaceTests` drives every member
    // through BOTH \u2014 as a separator (the regex and `FirstToken`) and as padding
    // (`Trim`) \u2014 against the set Node itself reports, so the pair cannot drift
    // apart from each other or from JavaScript. (This comment promised that test
    // for a wake before it existed; a `\s` swap now fails exactly the two
    // characters above and nothing else.)
    internal const string Ws =
        @"\t\n\v\f\r \u00a0\u1680\u2000-\u200a\u2028\u2029\u202f\u205f\u3000\ufeff";

    internal static readonly char[] WsChars =
    [
        '\t', '\n', '\v', '\f', '\r', ' ', '\u00a0', '\u1680',
        '\u2000', '\u2001', '\u2002', '\u2003', '\u2004', '\u2005', '\u2006',
        '\u2007', '\u2008', '\u2009', '\u200a',
        '\u2028', '\u2029', '\u202f', '\u205f', '\u3000', '\ufeff',
    ];

    // ⚠️ Every pattern is anchored with `\z`, never `$`. In .NET `$` ALSO matches
    // immediately before a trailing newline, so `$` would accept a line that
    // JavaScript's `$` rejects. Lines are trimmed before matching, which hides
    // the difference here today — `\z` means it cannot come back.
    private static readonly Regex BehaviourLine = new($@"^behaviour[{Ws}]+([A-Z][A-Z0-9-]*)[{Ws}]+""(.*)""\z", RegexOptions.Compiled);
    private static readonly Regex FeatureLine = new($@"^feature[{Ws}]+(FEAT-[A-Z0-9-]+)[{Ws}]+""(.*)""\z", RegexOptions.Compiled);
    private static readonly Regex EpicLine = new($@"^epic[{Ws}]+(EPIC-[A-Z0-9-]+)[{Ws}]+""(.*)""\z", RegexOptions.Compiled);
    private static readonly Regex DecisionLine = new($@"^decision[{Ws}]+(ADR-[A-Z0-9-]+)[{Ws}]+""(.*)""\z", RegexOptions.Compiled);
    private static readonly Regex ProjectName = new(@"^[a-z0-9][a-z0-9-]*\z", RegexOptions.Compiled);
    private static readonly Regex DependsOnRest = new(@"^ADR-[A-Z0-9-]+\z", RegexOptions.Compiled);
    private static readonly Regex InRest =new(@"^FEAT-[A-Z0-9-]+\z", RegexOptions.Compiled);
    private static readonly Regex InEpic = new(@"^EPIC-[A-Z0-9-]+\z", RegexOptions.Compiled);
    private static readonly Regex SourceRest = new($@"^(defined|inferred)(?:[{Ws}]+(.+))?\z", RegexOptions.Compiled);
    private static readonly Regex ReviewRest = new($@"^(unreviewed|approved|requested|denied)(?:[{Ws}]+(.+))?\z", RegexOptions.Compiled);
    private static readonly Regex ServesRest = new(@"^([A-Z][A-Z0-9-]*)\z", RegexOptions.Compiled);
    private static readonly Regex Quoted = new(@"^""(.*)""\z", RegexOptions.Compiled);
    private static readonly Regex LabelAndText = new($@"^""([^""]*)""[{Ws}]+""(.*)""\z", RegexOptions.Compiled);
    private static readonly Regex CitesRest = new(@"^BEH-[A-Z0-9-]+\z", RegexOptions.Compiled);
    private static readonly Regex ProvidesRest = new($@"^([a-z]+):([A-Za-z0-9_]+)\.([a-zA-Z_]+)[{Ws}]*=[{Ws}]*(.+)\z", RegexOptions.Compiled);
    private static readonly Regex BareNoun = new(@"^[a-z]+:[A-Za-z0-9_]+\z", RegexOptions.Compiled);
    private static readonly Regex RefOrHole = new(@"\?([a-zA-Z_]+)|([a-z]+):([A-Za-z0-9_]+)|""([^""]*)""", RegexOptions.Compiled);

    /// <inheritdoc />
    /// <remarks>
    /// The list handed back is a <c>List&lt;Behaviour&gt;</c>, so its runtime
    /// type carries the concrete shape and key order the goldens are scored on —
    /// see <see cref="EngineJsonSerialiser.Serialise"/>.
    /// </remarks>
    public IReadOnlyList<IBehaviour> Parse(string text, string file = "<inline>") => Read(text, file).Behaviours;

    /// <inheritdoc />
    public IParsedCorpus ParseCorpus(string text, string file = "<inline>") => Read(text, file);

    private static ParsedCorpus Read(string text, string file)
    {
        var behaviours = new List<Behaviour>();
        var features = new List<Feature>();
        var epics = new List<Epic>();
        Behaviour? cur = null;
        Feature? feat = null;
        Epic? epic = null;
        var decisions = new List<Decision>();
        Decision? dec = null;

        // `String.prototype.split('\n')` — a single-character split, not a
        // line-break-aware one. A lone `\r` is left on the end of the line and
        // removed by the trim below, which is why a CRLF corpus works.
        var lines = text.Split('\n');
        // claude-code-bot#151: a project read from a feature tree is its .kit files joined, each after a
        // `# kit:file <path>` line (FeatureTree.Compose). Every location then names the file and line the
        // text came from, and a file-scoped directive (kit:layer) holds for its own file only. With no such
        // line the whole text is one segment named `file`, exactly as before.
        var (segOf, at0) = Segments(lines, file);
        var segLayer = SegmentLayers(lines, segOf, at0);

        for (var i = 0; i < lines.Length; i++)
        {
            var line = Trim(lines[i]);
            var at = at0[i];
            var defaultLayer = segLayer[segOf[i]];

            // A new file starts outside every block: a line at the top of one file must never become a
            // step of the last card in the file before it.
            if (i > 0 && segOf[i] != segOf[i - 1])
            {
                cur = null;
                feat = null;
                epic = null;
                dec = null;
            }

            if (line.Length == 0 || line.StartsWith('#')) continue;

            var m = BehaviourLine.Match(line);
            if (m.Success)
            {
                // As for features: a second block under one id was drawn twice and
                // generated two tests, and nothing said so (BEH-NOTE-8, 2026-10-19).
                if (behaviours.Find(x => x.Id == m.Groups[1].Value) is { } dup)
                {
                    throw new CorpusParseException($"{at}: behaviour {dup.Id} is already declared at {dup.At}");
                }

                cur = new Behaviour { Id = m.Groups[1].Value, Title = m.Groups[2].Value, At = at, Layer = defaultLayer };
                behaviours.Add(cur);
                feat = null;
                epic = null;
                dec = null;
                continue;
            }

            var kw = FirstToken(line);
            var rest = Trim(line[kw.Length..]);

            // ── James, kit#237 (2026-10-11) ─────────────────────────────────
            // "Consider views/pages as features … consider the parent
            // relationships as tags." A feature holds nothing but its parents:
            // what it means is the behaviours tagged into it.
            if (kw == "feature")
            {
                var f = FeatureLine.Match(line);
                if (!f.Success) throw new CorpusParseException($@"{at}: feature wants FEAT-<ID> ""<title>"", got: {line}");
                if (features.Find(x => x.Id == f.Groups[1].Value) is { } dup)
                {
                    throw new CorpusParseException("BadFeatureTag", $"{at}: feature {dup.Id} is already declared at {dup.At}");
                }

                feat = new Feature { Id = f.Groups[1].Value, Title = f.Groups[2].Value, At = at };
                features.Add(feat);
                cur = null;
                epic = null;
                dec = null;
                continue;
            }

            // ── James, kit.notes.md 2026-10-19 17:25Z (BEH-EPIC-2) ───────────
            // "Epics are separate blocks to features. An epics parent is a project.
            // Features can have multiple parents and they can be other features
            // projects or epics." Its project is the file's, so it takes no lines yet.
            if (kw == "epic")
            {
                var e = EpicLine.Match(line);
                if (!e.Success) throw new CorpusParseException($@"{at}: epic wants EPIC-<ID> ""<title>"", got: {line}");
                if (epics.Find(x => x.Id == e.Groups[1].Value) is { } dup)
                {
                    throw new CorpusParseException($"{at}: epic {dup.Id} is already declared at {dup.At}");
                }

                epic = new Epic { Id = e.Groups[1].Value, Title = e.Groups[2].Value, At = at };
                epics.Add(epic);
                cur = null;
                feat = null;
                dec = null;
                continue;
            }

            // ── FEAT-ARCH, BEH-ARCH-1 ────────────────────────────────────────
            // An architecture decision: its own block, owned by one part of the system. Free text
            // after each keyword, because a decision is prose; `considered` and `because` repeat.
            if (kw == "decision")
            {
                var d = DecisionLine.Match(line);
                if (!d.Success) throw new CorpusParseException($@"{at}: decision wants ADR-<ID> ""<title>"", got: {line}");
                if (decisions.Find(x => x.Id == d.Groups[1].Value) is { } dup)
                {
                    throw new CorpusParseException($"{at}: decision {dup.Id} is already declared at {dup.At}");
                }

                dec = new Decision { Id = d.Groups[1].Value, Title = d.Groups[2].Value, At = at };
                decisions.Add(dec);
                cur = null;
                feat = null;
                epic = null;
                continue;
            }

            if (dec is not null)
            {
                ParseDecisionLine(dec, kw, rest, at, line);
                continue;
            }

            if (epic is not null) throw new CorpusParseException($"{at}: an epic takes no lines, got: {line}");

            // A feature joins an epic with the `in` line it already uses for a parent
            // feature, kept apart from `In` so the project's navigation never changes.
            // Only features: a behaviour reaches an epic through its feature.
            if (kw == "in" && InEpic.IsMatch(rest))
            {
                if (feat is null) throw new CorpusParseException($"{at}: only a feature can be in an epic; tag the behaviour's feature with {rest}");
                var tags = feat.Epics ??= [];
                if (tags.Find(t => t.Id == rest) is { } again)
                {
                    throw new CorpusParseException($"{at}: already in {rest} at {again.At}");
                }

                tags.Add(new IdRef { Id = rest, At = at });
                continue;
            }

            // A tag, not a dependency: `in` names only FEAT- ids, and `serves` only
            // behaviours, so arranging the pages can never change what Kit refuses
            // to delete.
            if (kw == "in" && (feat is not null || cur is not null))
            {
                if (!InRest.IsMatch(rest)) throw new CorpusParseException($"{at}: in wants a feature id (FEAT-…), got: {rest}");
                var tags = feat?.In ?? (cur!.In ??= []);
                if (tags.Find(t => t.Id == rest) is { } again)
                {
                    throw new CorpusParseException($"{at}: already in {rest} at {again.At}");
                }

                tags.Add(new IdRef { Id = rest, At = at });
                continue;
            }

            // BEH-ARCH-1 slice B2: a behaviour names the architecture decision it rests
            // on. Repeatable; the same id twice is refused, as `in` refuses it. Whether
            // the decision exists is a finding (ProjectViewer), not a parse error.
            if (kw == "depends-on" && cur is not null)
            {
                if (!DependsOnRest.IsMatch(rest)) throw new CorpusParseException($"{at}: depends-on wants a decision id (ADR-…), got: {rest}");
                var deps = cur.DependsOn ??= [];
                if (deps.Find(t => t.Id == rest) is { } again)
                {
                    throw new CorpusParseException($"{at}: already depends-on {rest} at {again.At}");
                }

                deps.Add(new IdRef { Id = rest, At = at });
                continue;
            }

            // A feature's place on the stages board. One line, like `priority`: two
            // stages is a disagreement, not a value. No line keeps it off the board.
            if (kw == "stage" && feat is not null)
            {
                if (!Stages.Contains(rest)) throw new CorpusParseException($@"{at}: stage wants ""{string.Join(@"""|""", Stages)}"", got: {rest}");
                if (feat.Stage is not null) throw new CorpusParseException($"{at}: stage is already set on {feat.Id}");
                feat.Stage = rest;
                continue;
            }

            if (feat is not null) throw new CorpusParseException($@"{at}: a feature takes only ""in"" and ""stage"" lines, got: {line}");
            if (cur is null) throw new CorpusParseException($"{at}: line outside a behaviour: {line}");

            if (kw == "actor") { cur.Actor = rest; continue; }

            // ── James, kit#155 (2026-10-08) ─────────────────────────────────
            // A spec can land on `dev` ahead of its code, and `pending` says so.
            // It lives in the corpus so the CLI sees it too (kit#148). Bare on
            // purpose: an argument would invite a second state the gate would
            // then need an opinion about.
            if (kw == "pending")
            {
                if (rest.Length > 0) throw new CorpusParseException($"{at}: pending takes nothing after it, got: {rest}");
                cur.Pending = true;
                continue;
            }

            // ── James, 2026-10-22 (BEH-BOARD-16) ────────────────────────────
            // "Do we have an option for backlog but don't action. Paused seems
            // appropriate." Bare, like `pending`; a second line is refused, like a
            // second `priority`, rather than silently agreeing with the first.
            if (kw == "paused")
            {
                // BEH-BOARD-26: bare, or `paused until YYYY-MM-DD` (strict ISO date, nothing else).
                string? until = null;
                if (rest.Length > 0)
                {
                    var parts = rest.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length != 2 || parts[0] != "until" || !IsoDate(parts[1]))
                    {
                        throw new CorpusParseException($"{at}: paused takes nothing after it but `until YYYY-MM-DD`, got: {rest}");
                    }

                    until = parts[1];
                }

                if (cur.Paused) throw new CorpusParseException($"{at}: paused is already set on {cur.Id}");
                cur.Paused = true;
                cur.PausedUntil = until;
                continue;
            }

            // ── James, kit#401 (2026-10-22, BEH-BOARD-17) ───────────────────
            // "I think we need visibility over what you have marked as yours to act on
            // and mine to add context." The agent says what he must add, in quotes; empty
            // says nothing, and a second line is refused like a second `paused`.
            if (kw == "needs-context")
            {
                var n = Quoted.Match(rest);
                if (!n.Success || n.Groups[1].Value.Trim().Length == 0) throw new CorpusParseException($"{at}: needs-context wants a quoted, non-empty line saying what is needed, got: {rest}");
                if (cur.NeedsContext is not null) throw new CorpusParseException($"{at}: needs-context is already set on {cur.Id}");
                cur.NeedsContext = n.Groups[1].Value;
                continue;
            }

            // ── James, tracks.notes.md 2026-10-26 20:44Z (BEH-BOARD-22) ─────
            // "I didn't see this on tracks today why is it marked as done?" A built card
            // whose code is on the project's dev but not live says what will ship it, in
            // quotes; the agent deletes the line once main has it. Shaped like needs-context.
            if (kw == "on-dev")
            {
                var d = Quoted.Match(rest);
                if (!d.Success || d.Groups[1].Value.Trim().Length == 0) throw new CorpusParseException($"{at}: on-dev wants a quoted, non-empty line naming what ships it, got: {rest}");
                if (cur.OnDev is not null) throw new CorpusParseException($"{at}: on-dev is already set on {cur.Id}");
                cur.OnDev = d.Groups[1].Value;
                continue;
            }

            // ── James, kit#284 (2026-10-15) ─────────────────────────────────
            // "You give it a priority score and this is used to rank it on the
            // board. Top priority at the top." 1 is first, 5 is last — the scale
            // the decision queue already uses. A second line is refused rather
            // than silently winning: two scores is a disagreement, not a value.
            if (kw == "priority")
            {
                if (rest.Length != 1 || rest[0] < '1' || rest[0] > '5') throw new CorpusParseException($"{at}: priority wants 1 (first) to 5, got: {rest}");
                if (cur.Priority is not null) throw new CorpusParseException($"{at}: priority is already set on {cur.Id}");
                cur.Priority = rest[0] - '0';
                continue;
            }

            if (kw == "layer")
            {
                if (!Layers.Contains(rest)) throw new CorpusParseException($@"{at}: layer wants ""ux""|""technical""|""ui"", got: {rest}");
                cur.Layer = rest;
                continue;
            }

            // ── James's #68 decision, 2026-08-30 ────────────────────────────
            // "I like this default included but marked unreviewed."
            //
            // The answer to a skipped adjudication step is not to block on
            // approval — it is to make the un-adjudicated count VISIBLE, so
            // skipping is a number someone can see rather than an absence nobody
            // can.
            if (kw == "source")
            {
                var s = SourceRest.Match(rest);
                if (!s.Success) throw new CorpusParseException($@"{at}: source wants ""defined""|""inferred"" [ref], got: {rest}");
                cur.Source = new Source { Origin = s.Groups[1].Value, Ref = Opt(s.Groups[2]) };

                // An inference is unreviewed until someone says otherwise.
                // Writing `source inferred` and having it default to approved
                // would reintroduce exactly the silence this removes.
                //
                // ⚠️ Guarded on `ReviewExplicit`, so a `review` line ABOVE a
                // `source inferred` line is not overwritten by it. The guard is
                // order-sensitive in the corpus, not in this file.
                if (s.Groups[1].Value == "inferred" && cur.ReviewExplicit is not true)
                {
                    cur.Review = new Review { State = "unreviewed", Note = null };
                }

                continue;
            }

            if (kw == "review")
            {
                var r = ReviewRest.Match(rest);
                if (!r.Success) throw new CorpusParseException($@"{at}: review wants ""unreviewed""|""approved""|""requested""|""denied"" [note], got: {rest}");

                // ── James, kit#284 (2026-10-15) ─────────────────────────────
                // "There is another board section which is requests review where you
                // ask for a review over implemented logic. This can be implemented and
                // merged but you would like a review." So `requested` is the agent
                // asking, and like a denial it must say what — a bare request is a
                // card that says "look at me" about nothing in particular.
                if (r.Groups[1].Value == "requested" && !r.Groups[2].Success)
                {
                    throw new CorpusParseException($"{at}: a review request must say what to look at");
                }

                // A denial without a correction is a hole, not a decision — his
                // #68 point that a deny must say what correct behaviour looks
                // like. A bare denial deletes a line; a denial with a correction
                // compounds into the corpus.
                if (r.Groups[1].Value == "denied" && !r.Groups[2].Success)
                {
                    throw new CorpusParseException($"{at}: a denied behaviour must state the correction");
                }

                cur.Review = new Review { State = r.Groups[1].Value, Note = Opt(r.Groups[2]) };
                cur.ReviewExplicit = true;
                continue;
            }

            // ── James, kit#3 2026-08-30 ─────────────────────────────────────
            // "I feel like the api layer is inferred from what needs to be
            // displayed in the ui." So Kit does NOT grow a second assertion
            // layer for HTTP: an API behaviour exists to make some displayed
            // behaviour possible, and `serves` says which. The finding is the
            // ABSENCE — an inferred behaviour that serves nothing documented is
            // surface nothing displays.
            if (kw == "serves")
            {
                var s = ServesRest.Match(rest);
                if (!s.Success) throw new CorpusParseException($"{at}: serves wants a behaviour id, got: {rest}");
                cur.Serves.Add(new IdRef { Id = s.Groups[1].Value, At = at });
                continue;
            }

            // The split is: the TOOL finds where a real question exists, and a
            // HUMAN authors what the question actually asks. `asks` also
            // PROMOTES — mechanism sets the floor, not the ceiling.
            if (kw == "asks")
            {
                var a = Quoted.Match(rest);
                if (!a.Success) throw new CorpusParseException($"{at}: asks wants a quoted question, got: {rest}");
                cur.Asks = a.Groups[1].Value;
                continue;
            }

            // An option is a choice AND what changes if it is taken. A question
            // whose options all change nothing is a question that should never
            // have been asked, and writing the consequence down exposes it.
            if (kw == "option")
            {
                var o = LabelAndText.Match(rest);
                if (!o.Success) throw new CorpusParseException($@"{at}: option wants ""<label>"" ""<what changes if taken>"", got: {rest}");
                cur.Options.Add(new Option { Label = o.Groups[1].Value, Consequence = o.Groups[2].Value, At = at });
                continue;
            }

            if (kw == "recommend")
            {
                var r = LabelAndText.Match(rest);
                if (!r.Success) throw new CorpusParseException($@"{at}: recommend wants ""<option label>"" ""<why>"", got: {rest}");
                cur.Recommend = new Recommendation { Label = r.Groups[1].Value, Why = r.Groups[2].Value, At = at };
                continue;
            }

            // `cites` names a behaviour that is EVIDENCE for this question
            // rather than a question of its own, so it renders INSIDE the
            // decision and is suppressed from the review list. Deliberately not
            // automatic: two behaviours touching one symbol is not the same as
            // one being the other's evidence, and only an author knows which.
            if (kw == "cites")
            {
                if (!CitesRest.IsMatch(rest)) throw new CorpusParseException($"{at}: cites wants a behaviour id, got: {rest}");
                cur.Cites.Add(new IdRef { Id = rest, At = at });
                continue;
            }

            // A recommendation with no counter-case is advocacy wearing a
            // decision's clothes, and it is the half a reader most needs and the
            // author is least inclined to write — so this is required rather
            // than trusted.
            if (kw == "against")
            {
                var g = Quoted.Match(rest);
                if (!g.Success) throw new CorpusParseException($"{at}: against wants a quoted counter-case, got: {rest}");
                cur.Against = g.Groups[1].Value;
                continue;
            }

            if (kw == "provides")
            {
                // Where an inference is written down. It has to be an explicit,
                // reviewable line: an approve/deny needs something to point at
                // LATER, and an inference that lives only in a chat message
                // cannot be denied six weeks on.
                var p = ProvidesRest.Match(rest);
                if (!p.Success) throw new CorpusParseException($"{at}: provides wants <kind>:<Name>.<slot> = <value>, got: {rest}");
                cur.Provides.Add(new Provide
                {
                    Kind = p.Groups[1].Value,
                    Name = p.Groups[2].Value,
                    Slot = p.Groups[3].Value,
                    // `.split(',').map(trim).filter(Boolean)` — an empty entry is
                    // dropped, so `a,,b` is two values and a trailing comma adds
                    // none.
                    Value = p.Groups[4].Value.Split(',').Select(Trim).Where(v => v.Length > 0).ToList(),
                    From = cur.Id,
                    At = at,
                });
                continue;
            }

            if (StepKeys.Contains(kw))
            {
                var step = kw == "contract"
                    ? new Step { Kind = "contract", Verb = "contract", Text = rest, At = at }
                    : ParseStep(kw, rest, at);
                cur.Steps.Add(step);
                foreach (var h in step.Holes) cur.Unknowns.Add(new Unknown { Slot = h.Slot, At = at });
                continue;
            }

            throw new CorpusParseException($@"{at}: unrecognised keyword ""{kw}""");
        }

        foreach (var d in decisions)
        {
            if (d.Part.Length == 0) throw new CorpusParseException($"{d.At}: decision {d.Id} needs a part ({string.Join("|", DecisionParts)})");
            if (d.Chosen.Length == 0) throw new CorpusParseException($"{d.At}: decision {d.Id} needs a chosen line");
            if (d.Because.Count == 0) throw new CorpusParseException($"{d.At}: decision {d.Id} needs at least one because line");
        }

        // BEH-ADJ-2. Set once every line is read, because `review` may come after the contract lines.
        foreach (var b in behaviours) b.Assumed = IsAssumed(b);

        CheckTags(behaviours, features, epics);
        return new ParsedCorpus { Behaviours = behaviours, Features = features, Epics = epics, Decisions = decisions, Project = FileProject(lines, at0) };
    }

    /// <summary>One line inside a <c>decision</c> block (BEH-ARCH-1); anything else is refused like an unknown feature line.</summary>
    private static void ParseDecisionLine(Decision dec, string kw, string rest, string at, string line)
    {
        switch (kw)
        {
            case "part":
                if (!DecisionParts.Contains(rest)) throw new CorpusParseException($@"{at}: part wants ""{string.Join(@"""|""", DecisionParts)}"", got: {rest}");
                if (dec.Part.Length > 0) throw new CorpusParseException($"{at}: part is already set on {dec.Id}");
                dec.Part = rest;
                return;
            case "chosen":
                if (rest.Length == 0) throw new CorpusParseException($"{at}: chosen wants the text of what was chosen");
                if (dec.Chosen.Length > 0) throw new CorpusParseException($"{at}: chosen is already set on {dec.Id}");
                dec.Chosen = rest;
                return;
            case "considered":
                if (rest.Length == 0) throw new CorpusParseException($"{at}: considered wants the text of an alternative");
                dec.Considered.Add(rest);
                return;
            case "because":
                if (rest.Length == 0) throw new CorpusParseException($"{at}: because wants a reason");
                dec.Because.Add(rest);
                return;
            case "source":
                var s = SourceRest.Match(rest);
                if (!s.Success) throw new CorpusParseException($@"{at}: source wants ""defined""|""inferred"" [ref], got: {rest}");
                dec.Source = new Source { Origin = s.Groups[1].Value, Ref = Opt(s.Groups[2]) };
                return;
            case "review":
                var r = ReviewRest.Match(rest);
                if (!r.Success) throw new CorpusParseException($@"{at}: review wants ""unreviewed""|""approved""|""requested""|""denied"" [note], got: {rest}");
                if (r.Groups[1].Value is "requested" or "denied" && !r.Groups[2].Success)
                {
                    throw new CorpusParseException($"{at}: a {(r.Groups[1].Value == "denied" ? "denied decision must state the correction" : "review request must say what to look at")}");
                }

                dec.Review = new Review { State = r.Groups[1].Value, Note = Opt(r.Groups[2]) };
                return;
            default:
                throw new CorpusParseException($@"{at}: unrecognised keyword ""{kw}"" in a decision, got: {line}");
        }
    }

    /// <summary>
    /// kit#237: a <c># kit:project &lt;name&gt;</c> line puts this file in a project with every
    /// other file naming it, wherever the line sits — read as <see cref="FileLayer"/> reads its
    /// directive, and refused on the same terms. The name has an app's shape, because a file
    /// with no directive is a project named by its file.
    /// </summary>
    private static string? FileProject(string[] lines, string[] at0)
    {
        string? project = null;
        string? setAt = null;
        for (var i = 0; i < lines.Length; i++)
        {
            var line = Trim(lines[i]);
            if (!line.StartsWith('#')) continue;
            var c = Trim(line[1..]);
            var kw = FirstToken(c);
            if (kw != "kit:project") continue;
            var at = at0[i];
            if (setAt is not null) throw new CorpusParseException($"{at}: kit:project is already set at {setAt}");
            var v = Trim(c[kw.Length..]);
            if (!ProjectName.IsMatch(v)) throw new CorpusParseException($"{at}: kit:project wants a name of lowercase letters, digits and hyphens, got: {v}");
            project = v;
            setAt = at;
        }

        return project;
    }

    /// <summary>
    /// The two ways a tag graph goes wrong once every line has parsed (the third, a
    /// duplicate feature id, is caught as it is read). Each leaves something drawn
    /// nowhere, so each is refused with the line that caused it.
    /// </summary>
    private static void CheckTags(List<Behaviour> behaviours, List<Feature> features, List<Epic> epics)
    {
        // An epic is a parent with no parents of its own, so it can dangle but never loop.
        var epicIds = epics.Select(e => e.Id).ToHashSet(StringComparer.Ordinal);
        var lost = features.SelectMany(f => f.Epics ?? []).FirstOrDefault(t => !epicIds.Contains(t.Id));
        if (lost is not null) throw new CorpusParseException($"{lost.At}: in names {lost.Id}, which is not an epic in this file");

        var byId = features.ToDictionary(f => f.Id, StringComparer.Ordinal);
        // In file order, so the first dangling line in the file is the one named, whichever
        // kind of block it sits in. `At` is `<file>:<line>` and every tag is in one file.
        var dangling = features.SelectMany(f => f.In).Concat(behaviours.SelectMany(b => b.In ?? []))
            .Where(t => !byId.ContainsKey(t.Id))
            .MinBy(t => int.Parse(t.At[(t.At.LastIndexOf(':') + 1)..], System.Globalization.CultureInfo.InvariantCulture));
        if (dangling is not null) throw new CorpusParseException("BadFeatureTag", $"{dangling.At}: in names {dangling.Id}, which is not a feature in this file");

        // Depth-first, three colours: a feature reached again while still on the path is
        // its own ancestor. Named at the `in` line that closes the loop — the line to delete.
        var done = new HashSet<string>(StringComparer.Ordinal);
        var path = new List<string>();
        void Visit(Feature f, IdRef? via)
        {
            if (done.Contains(f.Id)) return;
            var i = path.IndexOf(f.Id);
            if (i >= 0)
            {
                var loop = string.Join(" → ", path.Skip(i).Append(f.Id));
                throw new CorpusParseException("BadFeatureTag", $"{via!.At}: {f.Id} is its own ancestor: {loop}");
            }

            path.Add(f.Id);
            foreach (var parent in f.In) Visit(byId[parent.Id], parent);
            path.RemoveAt(path.Count - 1);
            done.Add(f.Id);
        }

        foreach (var f in features) Visit(f, null);
    }

    /// <summary>
    /// A step is a verb plus noun references. <c>?slot</c> marks a hole. A bare
    /// noun with no verb (<c>given transcription:Completed</c>) is a state
    /// precondition, and its verb is the literal string <c>state</c>.
    /// </summary>
    internal static Step ParseStep(string kind, string rest, string at)
    {
        var first = FirstToken(rest);
        var verb = BareNoun.IsMatch(first) ? "state" : first;

        var refs = new List<Reference>();
        var holes = new List<Hole>();
        // ⚠️ `Match`, not `var`. `MatchCollection` implements both the generic and
        // the non-generic `IEnumerable`, so `var` binds the loop variable to
        // `object` and every `m.Groups[...]` below fails to compile. Nothing
        // caught this until the test project gained a reference to this one:
        // `dotnet test` on a test project that references nothing never builds
        // the library, and reports exit 0 with zero tests discovered.
        foreach (Match m in RefOrHole.Matches(rest))
        {
            if (m.Groups[1].Success) holes.Add(new Hole { Slot = m.Groups[1].Value });
            else if (m.Groups[2].Success) refs.Add(new Reference { Kind = m.Groups[2].Value, Name = m.Groups[3].Value });
            else refs.Add(new Reference { Kind = "literal", Name = m.Groups[4].Value });
        }

        return new Step { Kind = kind, Verb = verb, Text = rest, Refs = refs, Holes = holes, At = at };
    }

    /// <summary>
    /// <c>String.prototype.trim</c>, not <see cref="string.Trim()"/> — see the
    /// <c>Ws</c> comment for the two codepoints they disagree about.
    /// </summary>
    private static string Trim(string s) => s.Trim(WsChars);

    /// <summary>
    /// BEH-ADJ-2: an assumption is a contract line the pipeline wrote in its own words, on a behaviour the
    /// owner has not reviewed. Approved or denied is the owner's word, so neither is an assumption.
    /// </summary>
    private static bool IsAssumed(Behaviour b) =>
        b.Review.State == "unreviewed"
        && b.Steps.Any(s => s.Kind == "contract" && s.Text.StartsWith("my assumption:", StringComparison.Ordinal));

    /// <summary>A strict ISO calendar date, <c>YYYY-MM-DD</c> and nothing looser (BEH-BOARD-26).</summary>
    internal static bool IsoDate(string s) =>
        s.Length == 10 && DateOnly.TryParseExact(s, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out _);

    /// <summary>The line that starts a file's text in a composed feature tree (claude-code-bot#151).</summary>
    public const string FileMarker = Database.FeatureTree.FileMarker;

    /// <summary>
    /// Which segment each line is in, and each line's location. A line that is exactly
    /// <see cref="FileMarker"/> and a path starts a new segment named by that path, numbered from the line
    /// after it. Lines before any marker are segment 0, named <paramref name="file"/>.
    /// </summary>
    private static (int[] SegOf, string[] At) Segments(string[] lines, string file)
    {
        var segOf = new int[lines.Length];
        var at = new string[lines.Length];
        var seg = 0;
        var name = file;
        var start = 0;
        for (var i = 0; i < lines.Length; i++)
        {
            var raw = lines[i].TrimEnd('\r');
            if (raw.StartsWith(FileMarker, StringComparison.Ordinal) && raw.Length > FileMarker.Length)
            {
                seg++;
                name = raw[FileMarker.Length..];
                start = i + 1;
                segOf[i] = seg;
                at[i] = $"{name}:0";
                continue;
            }

            segOf[i] = seg;
            at[i] = $"{name}:{i - start + 1}";
        }

        return (segOf, at);
    }

    /// <summary>
    /// <c>fileLayer</c> in <c>kit.js</c>: a <c># kit:layer &lt;x&gt;</c> line sets
    /// the default for every behaviour in the file, wherever it sits. Tokenised
    /// with <see cref="Trim"/> and <see cref="FirstToken"/> rather than a regex,
    /// so JavaScript and .NET cannot disagree about <c>\b</c> or <c>.</c>.
    /// In a composed feature tree each segment is a file, so each has its own layer.
    /// </summary>
    private static string[] SegmentLayers(string[] lines, int[] segOf, string[] at0)
    {
        var count = lines.Length == 0 ? 1 : segOf[^1] + 1;
        var layer = Enumerable.Repeat("ux", count).ToArray();
        var setAt = new string?[count];
        for (var i = 0; i < lines.Length; i++)
        {
            var line = Trim(lines[i]);
            if (!line.StartsWith('#')) continue;
            var c = Trim(line[1..]);
            var kw = FirstToken(c);
            if (kw != "kit:layer") continue;
            var at = at0[i];
            var s = segOf[i];
            if (setAt[s] is not null) throw new CorpusParseException($"{at}: kit:layer is already set at {setAt[s]}");
            var v = Trim(c[kw.Length..]);
            if (!Layers.Contains(v)) throw new CorpusParseException($@"{at}: kit:layer wants ""ux""|""technical""|""ui"", got: {v}");
            layer[s] = v;
            setAt[s] = at;
        }

        return layer;
    }

    /// <summary>
    /// <c>s.split(/\s+/)[0]</c> on an already-trimmed string: the leading run of
    /// non-whitespace. Empty in, empty out — a bare <c>given</c> with no text has
    /// the empty string as its verb, which is the Node engine's behaviour and not
    /// an oversight.
    /// </summary>
    private static string FirstToken(string s)
    {
        var i = s.IndexOfAny(WsChars);
        return i < 0 ? s : s[..i];
    }

    /// <summary>
    /// An unmatched optional group is <c>undefined</c> in JavaScript and becomes
    /// <c>null</c> via <c>|| null</c>. In .NET it is an unsuccessful
    /// <see cref="Group"/> whose <c>Value</c> is <c>""</c> — which would
    /// serialise as an empty string where the goldens have <c>null</c>.
    /// </summary>
    private static string? Opt(Group g) => g.Success ? g.Value : null;
}
