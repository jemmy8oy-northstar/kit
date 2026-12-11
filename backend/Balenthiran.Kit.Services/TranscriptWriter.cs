using System.Security.Cryptography;
using System.Text;
using Balenthiran.Kit.Abstractions.DataModels;

namespace Balenthiran.Kit.Services;

/// <summary>
/// kit-ui.beh <c>BEH-TRANSCRIPT-1</c>: saves one of his Chat conversations to a configured volume, one
/// file per conversation, owner-only. The Chat request carries no conversation id, so the file is named
/// by the project and a hash of the conversation's first message, which every later turn resends. Nothing
/// here knows the repo: the directory is the only path it is given, and it touches no git state.
/// </summary>
/// <param name="directory">The volume path (<c>KIT_TRANSCRIPT_DIR</c>). Null or blank means the writer does nothing.</param>
/// <param name="isMountPoint">Whether a path is a mount point. The default reads the kernel's mount table on Linux.</param>
/// <param name="log">Where a failed write is reported. Never the transcript itself.</param>
public sealed class TranscriptWriter(string? directory, Func<string, bool>? isMountPoint = null, Action<string>? log = null)
{
    private readonly object gate = new();
    private Task tail = Task.CompletedTask;

    /// <summary>Completes once every write this writer has started has finished, so a test can look at the volume.</summary>
    public Task Flushed
    {
        get
        {
            lock (gate)
            {
                return tail;
            }
        }
    }

    /// <summary>
    /// Saves the conversation so far, with the reply just given. Whether to write is decided here, now: a
    /// path that is unset, missing or not mounted writes nothing. The file itself is written in the background,
    /// so the chat reply is never held up by the volume, and a failure there is logged and dropped.
    /// </summary>
    public void Save(string app, IReadOnlyList<TriageTurn> turns, string reply)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory) || !(isMountPoint ?? IsMountPoint)(directory))
            {
                return;
            }

            var path = FileFor(app, turns);
            var text = Render(app, turns, reply);
            var work = Task.Run(() => Write(path, text));
            lock (gate)
            {
                tail = Task.WhenAll(tail, work);
            }
        }
        catch (Exception e)
        {
            Report(e);
        }
    }

    /// <summary>The file one conversation is written to: the project, and a hash of its first message.</summary>
    public string FileFor(string app, IReadOnlyList<TriageTurn> turns)
    {
        var first = turns.FirstOrDefault(t => t.FromUser)?.Text ?? string.Empty;
        var id = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(app + "\n" + first))).Substring(0, 16);
        var safe = new string(app.Select(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' ? c : '_').ToArray());
        return Path.Combine(directory!, $"{safe}-{id}.md");
    }

    /// <summary>
    /// Whether a path is a mount point. On Linux, the kernel's mount table: the path is a mount point when
    /// some mount is mounted there. Elsewhere there is no such table, so nothing counts as mounted.
    /// </summary>
    public static bool IsMountPoint(string path)
    {
        if (!OperatingSystem.IsLinux())
        {
            return false;
        }

        var target = Path.GetFullPath(path).TrimEnd('/');
        try
        {
            foreach (var line in File.ReadLines("/proc/self/mountinfo"))
            {
                // Field 5 (index 4) is the mount point; spaces and tabs are written as octal escapes.
                var fields = line.Split(' ');
                if (fields.Length > 4 && Unescape(fields[4]).TrimEnd('/') == target)
                {
                    return true;
                }
            }
        }
        catch (IOException)
        {
            return false;
        }

        return false;
    }

    private static string Unescape(string s) => s.Replace("\\040", " ").Replace("\\011", "\t").Replace("\\012", "\n").Replace("\\134", "\\");

    private static string Render(string app, IReadOnlyList<TriageTurn> turns, string reply)
    {
        var sb = new StringBuilder();
        sb.Append("# Chat with Kit: ").Append(app).Append("\n\n");
        foreach (var turn in turns)
        {
            sb.Append(turn.FromUser ? "**You:** " : "**Kit:** ").Append(turn.Text).Append("\n\n");
        }

        sb.Append("**Kit:** ").Append(reply).Append('\n');
        return sb.ToString();
    }

    private void Write(string path, string text)
    {
        try
        {
            // Created owner-only, and kept so if the file already exists: it is his alone to read.
            var options = new FileStreamOptions
            {
                Mode = FileMode.Create,
                Access = FileAccess.Write,
                Share = FileShare.None,
                UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite,
            };
            using (var stream = new FileStream(path, options))
            using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
            {
                writer.Write(text);
            }

            if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
            {
                File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }
        }
        catch (Exception e)
        {
            Report(e);
        }
    }

    private void Report(Exception e)
    {
        var line = $"kit: a chat transcript was not written ({e.GetType().Name}); the chat reply is unaffected";
        if (log is null)
        {
            Console.Error.WriteLine(line);
        }
        else
        {
            log(line);
        }
    }
}
