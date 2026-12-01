using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Balenthiran.Kit.DataModels.Models;

namespace Balenthiran.Kit.Services;

/// <summary>
/// <c>&lt;app&gt;.notes.md</c> (kit#118): free text left in Kit, appended under a dated heading, and
/// deleted by whoever folds it into the spec. Plain markdown so it reads on GitHub as it is, and
/// NOT part of the corpus — nothing parses a note as a behaviour or generates from it.
/// </summary>
/// <remarks>
/// <para>A heading names what kind of note it is (kit#118, 2026-10-12):</para>
/// <code>
/// ## 2026-10-12 16:33Z                       a note on the project
/// ## 2026-10-12 16:33Z · BEH-1               a note on a behaviour
/// ## 2026-10-12 16:33Z · new behaviour       a behaviour asked for in prose (BEH-NOTE-4)
/// ## 2026-10-12 16:33Z · resolve page:X.app  how a decision should go (BEH-NOTE-8)
/// ## 2026-10-21 07:40Z · bell BEH-1          look at this item again (BEH-BELL-1); the text is optional
/// </code>
/// <para>
/// Every kind word holds a space, which no behaviour id can, so none can be mistaken for one.
/// Under a note, whoever folds it may write <c>### Questions</c> and the engineer replies under
/// <c>### Answer</c> (BEH-NOTE-5/6). Typed text has every <c>##</c> line escaped, <c>###</c>
/// included, so prose can never forge a question or another note.
/// </para>
/// </remarks>
public static partial class Notes
{
    /// <summary>The most a single note may hold — a ramble, not a document.</summary>
    public const int MaxLength = 20_000;

    /// <summary>The longest question-sheet key a resolution may name.</summary>
    public const int MaxKeyLength = 200;

    public const string NoteKind = "note";
    public const string RequestKind = "request";
    public const string ResolutionKind = "resolution";
    public const string BellKind = "bell";

    private const string RequestTag = "new behaviour";
    private const string ResolveTag = "resolve ";
    private const string BellTag = "bell ";

    /// <summary>The file's opening lines, written once, when the first note is left.</summary>
    public static string Header(string app) =>
        $"# Notes on {app}\n\nLeft in Kit (kit#118). Fold each one into the spec or the code, and delete it in the same pull request.\n";

    /// <summary>
    /// <paramref name="existing"/> (null: no file yet) with one note added at the end. A line of the
    /// note that would read as a heading is escaped with <c>\</c>, so a note can never split itself
    /// in two or forge another note's date.
    /// </summary>
    public static string Append(string? existing, string app, string text, string? behaviour, DateTimeOffset at, string? from = null, string? by = null) =>
        Tagged(existing, app, text, behaviour is null ? null : " · " + behaviour, at, from, by);

    /// <summary>A behaviour asked for in prose (BEH-NOTE-4): no id, title or actor — the fold writes those.</summary>
    public static string AppendRequest(string? existing, string app, string text, DateTimeOffset at, string? from = null, string? by = null) =>
        Tagged(existing, app, text, " · " + RequestTag, at, from, by);

    /// <summary>How a decision on the question sheet should go (BEH-NOTE-8), tagged with its key.</summary>
    public static string AppendResolution(string? existing, string app, string text, string key, DateTimeOffset at, string? from = null) =>
        Tagged(existing, app, text, " · " + ResolveTag + key, at, from);

    /// <summary>
    /// A rung bell (BEH-BELL-1): <paramref name="item"/> wants the agent's attention again. It stays in
    /// the file, and keeps the item at the top of its board column (BEH-BELL-3), until the agent
    /// answers it, by changing the item's priority or saying why not (BEH-BELL-2), and deletes it.
    /// </summary>
    public static string AppendBell(string? existing, string app, string item, string text, DateTimeOffset at, string? by = null) =>
        Tagged(existing, app, text, " · " + BellTag + item, at, null, by);

    /// <summary>Whether <paramref name="item"/> already has a bell waiting: ringing it again adds nothing.</summary>
    public static bool IsRung(string? existing, string item) =>
        Parse(existing).Any(n => n.Kind == BellKind && n.Behaviour == item);

    private static string Tagged(string? existing, string app, string text, string? tag, DateTimeOffset at, string? from = null, string? by = null)
    {
        var sb = new StringBuilder(existing is null ? Header(app) : existing.TrimEnd('\n') + "\n");
        sb.Append('\n').Append("## ").Append(Stamp(at)).Append(tag).Append("\n\n");
        // BEH-NOTE-15: where it came from, on its own line under the heading. An HTML comment, so it
        // renders as nothing and the heading (and the anchor derived from it) is untouched. Only a
        // known origin is ever written.
        if (from is not null && IsOrigin(from))
        {
            sb.Append("<!-- from: ").Append(from).Append(" -->\n\n");
        }

        // BEH-USERS-15: a collaborator's note says whose it is, the same way, so whoever folds it
        // never reads it as the operator's. Only a login GitHub could have issued is ever written.
        if (by is not null && IsLogin(by))
        {
            sb.Append("<!-- by: ").Append(by).Append(" -->\n\n");
        }

        AppendTyped(sb, text);
        return sb.ToString();
    }

    /// <summary>
    /// <paramref name="existing"/> with an answer written at the end of note <paramref name="index"/>
    /// (BEH-NOTE-6), or null when that note is not there — or is not the one left at
    /// <paramref name="noteAt"/>, because the file changed under the caller.
    /// </summary>
    public static string? Reply(string? existing, int index, string noteAt, string text, DateTimeOffset at)
    {
        if (Locate(existing, index, noteAt) is not { } span)
        {
            return null;
        }

        var lines = Lines(existing!);
        var end = span.End;
        // Stops at the heading at the latest, which is never blank.
        while (lines[end - 1].Length == 0)
        {
            end--;
        }

        var sb = new StringBuilder("\n### Answer ").Append(Stamp(at)).Append("\n\n");
        AppendTyped(sb, text);
        var answer = Lines(sb.ToString().TrimEnd('\n'));

        // Then one blank line and whatever followed: the next note's heading, or nothing (the final newline).
        return Join(lines.Take(end).Concat(answer).Append("").Concat(lines.Skip(span.End)));
    }

    /// <summary>
    /// <paramref name="existing"/> without note <paramref name="index"/> (BEH-NOTE-7), or null when that
    /// note is not there or is not the one left at <paramref name="noteAt"/>. Everything else is
    /// byte-identical, the header included, so the commit shows exactly the one note leaving.
    /// </summary>
    public static string? Dismiss(string? existing, int index, string noteAt)
    {
        if (Locate(existing, index, noteAt) is not { } span)
        {
            return null;
        }

        var lines = Lines(existing!);
        var start = span.Start;

        // Take the blank line that separated it from the one above with it.
        while (start > 0 && lines[start - 1].Length == 0)
        {
            start--;
        }

        return Join(lines.Take(start).Append("").Concat(lines.Skip(span.End)));
    }

    /// <summary>Every note in the file, oldest first. Text before the first note's heading is the header, not a note.</summary>
    public static List<Note> Parse(string? text)
    {
        var notes = new List<Note>();
        if (text is null)
        {
            return notes;
        }

        var lines = Lines(text);
        foreach (var span in Spans(lines))
        {
            notes.Add(Read(lines, span));
        }

        return notes;
    }

    /// <summary>Where a note may say it came from (BEH-NOTE-15): the chat, the floating note button, or the agent's own work.</summary>
    public static readonly string[] Origins = ["chat", "note-button", "agent"];

    /// <summary>Whether <paramref name="from"/> is one of <see cref="Origins"/>.</summary>
    public static bool IsOrigin(string from) => Origins.Contains(from);

    /// <summary>A GitHub login, as a collaborator's note names its author (BEH-USERS-15).</summary>
    public static bool IsLogin(string login) => LoginName().IsMatch(login);

    /// <summary>A behaviour id as a note may name one: no spaces, nothing that would break the heading.</summary>
    public static bool IsBehaviourId(string id) => BehaviourId().IsMatch(id);

    /// <summary>A question-sheet key as a resolution may name one: one token, no line break.</summary>
    public static bool IsQuestionKey(string key) => key.Length <= MaxKeyLength && QuestionKey().IsMatch(key);

    private static Note Read(string[] lines, (int Start, int End) span)
    {
        var h = Heading().Match(lines[span.Start]);
        var kind = h.Groups[2].Success ? RequestKind : h.Groups[3].Success ? ResolutionKind : h.Groups[4].Success ? BellKind : NoteKind;

        var body = new List<string>();
        var thread = new List<NoteEntry>();
        var opening = "";
        (string Kind, string? At)? section = null;
        for (var i = span.Start + 1; i < span.End; i++)
        {
            var line = lines[i];
            var s = Section().Match(line);
            if (s.Success)
            {
                Close();
                section = (s.Groups[1].Value == "Questions" ? "questions" : "answer", s.Groups[2].Success ? s.Groups[2].Value : null);
                continue;
            }

            body.Add(Escaped().IsMatch(line) && line[0] == '\\' ? line[1..] : line);
        }

        Close();
        string? from = null;
        if (opening.Length > 0 && Origin().Match(opening.Split('\n')[0]) is { Success: true } o && IsOrigin(o.Groups[1].Value))
        {
            from = o.Groups[1].Value;
            opening = opening.Contains('\n') ? opening[(opening.IndexOf('\n') + 1)..].Trim('\n') : "";
        }

        string? by = null;
        if (opening.Length > 0 && Author().Match(opening.Split('\n')[0]) is { Success: true } a)
        {
            by = a.Groups[1].Value;
            opening = opening.Contains('\n') ? opening[(opening.IndexOf('\n') + 1)..].Trim('\n') : "";
        }

        return new Note
        {
            From = from,
            By = by,
            At = h.Groups[1].Value,
            Kind = kind,
            // A bell names its item in the same field a note on a behaviour does.
            Behaviour = h.Groups[5].Success ? h.Groups[5].Value : h.Groups[4].Success ? h.Groups[4].Value : null,
            Resolves = h.Groups[3].Success ? h.Groups[3].Value : null,
            Text = opening,
            Thread = thread,
            Questions = thread.Count > 0 && thread[^1].Kind == "questions" ? QuestionsIn(thread[^1].Text) : [],
        };

        // The note's own text runs to its first section; each section runs to the next.
        void Close()
        {
            if (section is { } open)
            {
                thread.Add(new NoteEntry { Kind = open.Kind, At = open.At, Text = Trimmed(body) });
            }
            else
            {
                opening = Trimmed(body);
            }

            body.Clear();
        }
    }

    /// <summary>The numbered (or bulleted) lines of a round of questions; a round with no list is one question.</summary>
    private static List<string> QuestionsIn(string text)
    {
        var items = new List<string>();
        foreach (var line in Lines(text))
        {
            var m = ListItem().Match(line);
            if (m.Success)
            {
                items.Add(m.Groups[1].Value.Trim());
            }
            else if (items.Count > 0 && line.Trim().Length > 0)
            {
                items[^1] += " " + line.Trim();
            }
        }

        return items.Count > 0 ? items : text.Trim().Length > 0 ? [text.Trim()] : [];
    }

    /// <summary>Where each note starts (its heading) and ends (the next heading, or the end of the file).</summary>
    private static List<(int Start, int End)> Spans(string[] lines)
    {
        var starts = new List<int>();
        for (var i = 0; i < lines.Length; i++)
        {
            if (Heading().IsMatch(lines[i]))
            {
                starts.Add(i);
            }
        }

        return starts.Select((s, k) => (s, k + 1 < starts.Count ? starts[k + 1] : lines.Length)).ToList();
    }

    private static (int Start, int End)? Locate(string? text, int index, string noteAt)
    {
        if (text is null || index < 0)
        {
            return null;
        }

        var lines = Lines(text);
        var spans = Spans(lines);
        if (index >= spans.Count)
        {
            return null;
        }

        return Heading().Match(lines[spans[index].Start]).Groups[1].Value == noteAt ? spans[index] : null;
    }

    private static void AppendTyped(StringBuilder sb, string text)
    {
        foreach (var line in Lines(text.Trim()))
        {
            sb.Append(Escaped().IsMatch(line) ? "\\" + line : line).Append('\n');
        }
    }

    private static string Trimmed(List<string> body) => string.Join('\n', body).Trim('\n');

    private static string Join(IEnumerable<string> lines) => string.Join('\n', lines);

    private static string Stamp(DateTimeOffset at) => at.UtcDateTime.ToString("yyyy-MM-dd HH:mm'Z'", CultureInfo.InvariantCulture);

    private static string[] Lines(string text) => text.TrimStart('﻿').Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');

    [GeneratedRegex(@"^## (\d{4}-\d{2}-\d{2} \d{2}:\d{2}Z)(?: · (?:(new behaviour)|resolve (\S{1,200})|bell ([A-Za-z0-9._-]{1,100})|([A-Za-z0-9._-]+)))?$")]
    private static partial Regex Heading();

    [GeneratedRegex(@"^<!-- from: ([a-z-]{1,20}) -->$")]
    private static partial Regex Origin();

    // GitHub's rule for a login: letters, digits and hyphens, at most 39 characters.
    [GeneratedRegex(@"^<!-- by: ([A-Za-z0-9][A-Za-z0-9-]{0,38}) -->$")]
    private static partial Regex Author();

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9-]{0,38}\z")]
    private static partial Regex LoginName();

    [GeneratedRegex(@"^### (Questions|Answer)(?: (\d{4}-\d{2}-\d{2} \d{2}:\d{2}Z))?$")]
    private static partial Regex Section();

    [GeneratedRegex(@"^\s*(?:\d+[.)]|[-*])\s+(.*)$")]
    private static partial Regex ListItem();

    // "##" behind any run of backslashes: written with one more, read with one fewer, so every line round-trips.
    [GeneratedRegex(@"^\\*##")]
    private static partial Regex Escaped();

    [GeneratedRegex(@"^[A-Za-z0-9._-]{1,100}$")]
    private static partial Regex BehaviourId();

    [GeneratedRegex(@"^\S+$")]
    private static partial Regex QuestionKey();
}
