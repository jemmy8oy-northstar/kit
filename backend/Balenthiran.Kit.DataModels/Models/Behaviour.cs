using System.Text.Json.Serialization;
using Balenthiran.Kit.Abstractions.DataModels;

namespace Balenthiran.Kit.DataModels.Models;

// ── Why every property carries an explicit [JsonPropertyOrder] ──────────────
//
// The conformance goldens are compared BYTE-FOR-BYTE, so JSON key order is part
// of the specification, not presentation. In JavaScript that order is the
// object literal's insertion order in `kit.js:36`; here it would otherwise be
// the C# compiler's declaration order, which is an accident of how this file is
// typed and would change silently if someone moved a property while tidying.
//
// Stating the order makes it reviewable and makes a reorder a deliberate edit.
// The orders below are MEASURED from the committed goldens (147 behaviours, 11
// corpora), not read off `kit.js`:
//
//   behaviour   id,title,actor,steps,unknowns,provides,serves,at,asks,options,
//               recommend,against,cites,source,review,pending,layer[,in][,reviewExplicit]
//   step        kind,verb,text,refs,holes,at
//   ref         kind,name          hole      slot
//   unknown     slot,at            provide   kind,name,slot,value,from,at
//   idRef       id,at              option    label,consequence,at
//   recommend   label,why,at       source    origin,ref        review  state,note
//
// ⚠️ `null` is WRITTEN, never omitted: `asks`, `recommend`, `against`, `actor`,
// `source.ref` and `review.note` all appear as `null` in the goldens, because in
// JavaScript the key exists with a null value. The ONE genuinely absent key is
// `reviewExplicit`, which `kit.js:86` assigns only when a `review` line was
// written — measured on 26 of 147 behaviours, always `true`, always last.

/// <summary>One behaviour: the unit a corpus is a list of.</summary>
public sealed class Behaviour : IBehaviour
{
    [JsonPropertyOrder(1)]
    public required string Id { get; init; }

    [JsonPropertyOrder(2)]
    public required string Title { get; init; }

    [JsonPropertyOrder(3)]
    public string? Actor { get; set; }

    [JsonPropertyOrder(4)]
    public List<Step> Steps { get; } = [];

    [JsonPropertyOrder(5)]
    public List<Unknown> Unknowns { get; } = [];

    [JsonPropertyOrder(6)]
    public List<Provide> Provides { get; } = [];

    [JsonPropertyOrder(7)]
    public List<IdRef> Serves { get; } = [];

    [JsonPropertyOrder(8)]
    public required string At { get; init; }

    [JsonPropertyOrder(9)]
    public string? Asks { get; set; }

    [JsonPropertyOrder(10)]
    public List<Option> Options { get; } = [];

    [JsonPropertyOrder(11)]
    public Recommendation? Recommend { get; set; }

    [JsonPropertyOrder(12)]
    public string? Against { get; set; }

    [JsonPropertyOrder(13)]
    public List<IdRef> Cites { get; } = [];

    // Default `defined`/`approved` so a corpus written before these existed still
    // parses. The asymmetry is deliberate and is `kit.js:40`'s: an INFERENCE has
    // to say so, because the whole risk is an inference passing itself off as a
    // requirement. Silence means a human wrote it.
    [JsonPropertyOrder(14)]
    public Source Source { get; set; } = new() { Origin = "defined", Ref = null };

    [JsonPropertyOrder(15)]
    public Review Review { get; set; } = new() { State = "approved", Note = null };

    // kit#155. Always written: `kit.js` puts it in the literal, after `review`,
    // so that its place in the key order cannot depend on the corpus's line order.
    [JsonPropertyOrder(16)]
    public bool Pending { get; set; }

    // kit#89. Always written, after `pending`, for the same reason: `ux` unless
    // a `layer` line or a `# kit:layer` file directive says otherwise.
    [JsonPropertyOrder(17)]
    public string Layer { get; set; } = "ux";

    // kit#237: one entry per `in` line. Absent, not empty, when there is none — unlike
    // `pending` and `layer`, because every committed golden predates it and no frozen
    // corpus has an `in` line, so writing `[]` would rewrite all eleven to say nothing.
    // The project view's `in` (BehaviourView) is the always-written one the page reads.
    [JsonPropertyOrder(18)]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<IdRef>? In { get; set; }

    // Absent, not null, when no `review` line was written — see the header.
    [JsonPropertyOrder(19)]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? ReviewExplicit { get; set; }

    // Written by `resolve` and absent before it, for the same reason as
    // `Step.Resolved`. `kit.js` returns `{ ...b, filled, open }`, so they follow
    // every parsed key — including `reviewExplicit` — in that order.
    [JsonPropertyOrder(20)]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<Filled>? Filled { get; set; }

    [JsonPropertyOrder(21)]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<OpenHole>? Open { get; set; }

    // kit#284: a `priority` line, 1 (first) to 5. Absent, not null, without one — the
    // rule `in` follows, so no committed golden is rewritten to say nothing.
    [JsonPropertyOrder(22)]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Priority { get; set; }

    // BEH-BOARD-16: a `paused` line. Absent, not false, without one — the rule `priority` follows,
    // so no committed golden is rewritten to say nothing.
    [JsonPropertyOrder(23)]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Paused { get; set; }

    // BEH-BOARD-26: `paused until YYYY-MM-DD`, when to ask about it again. Absent for a bare `paused`.
    [JsonPropertyOrder(26)]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PausedUntil { get; set; }

    // BEH-BOARD-17: a `needs-context "..."` line, what he must add. Absent without one, so no golden changes.
    [JsonPropertyOrder(24)]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? NeedsContext { get; set; }

    // BEH-BOARD-22: an `on-dev "..."` line, what will ship it live. Absent without one, so no golden changes.
    [JsonPropertyOrder(25)]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? OnDev { get; set; }

    // BEH-ARCH-1 slice B2: one entry per `depends-on` line, the decisions it rests on. Absent
    // without one, so no committed golden changes.
    [JsonPropertyOrder(27)]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<IdRef>? DependsOn { get; set; }

    // BEH-ADJ-2: a contract line in the pipeline's own words ("contract my assumption:") on a behaviour
    // the owner has not reviewed. Absent unless true, so no committed golden changes. The review state
    // stays `unreviewed`: an assumption is still in the queue until the owner decides.
    [JsonPropertyOrder(28)]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Assumed { get; set; }

    // The interface view. Explicit, so System.Text.Json — which serialises
    // public members only — never sees it, and the wire shape stays the
    // concrete properties above with their stated order.
    IReadOnlyList<IStep> IBehaviour.Steps => Steps;
    IReadOnlyList<IUnknown> IBehaviour.Unknowns => Unknowns;
    IReadOnlyList<IProvide> IBehaviour.Provides => Provides;
    IReadOnlyList<IIdRef> IBehaviour.Serves => Serves;
    IReadOnlyList<IOption> IBehaviour.Options => Options;
    IRecommendation? IBehaviour.Recommend => Recommend;
    IReadOnlyList<IIdRef> IBehaviour.Cites => Cites;
    ISource IBehaviour.Source => Source;
    IReview IBehaviour.Review => Review;
    IReadOnlyList<IIdRef> IBehaviour.In => (IReadOnlyList<IIdRef>?)In ?? [];
    IReadOnlyList<IIdRef> IBehaviour.DependsOn => (IReadOnlyList<IIdRef>?)DependsOn ?? [];
    IReadOnlyList<IFilled>? IBehaviour.Filled => Filled;
    IReadOnlyList<IOpenHole>? IBehaviour.Open => Open;
}
