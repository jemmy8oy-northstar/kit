using System.Text.Json;
using Balenthiran.Kit.Abstractions.DataModels;
using Balenthiran.Kit.Abstractions.Services;
using Balenthiran.Kit.Database;
using Balenthiran.Kit.DataModels.Models;
using Balenthiran.Kit.Services;
using Balenthiran.Kit.WebApi;

namespace Balenthiran.Kit.Tests;

/// <summary>
/// kit-ui.beh <c>BEH-TRANSCRIPT-1</c>: his Chat turns are saved to a configured volume, outside the repo,
/// one file per conversation, readable by him alone. Nothing is saved for another user or a tester, and
/// the volume is never provisioned here: the path comes only from <c>KIT_TRANSCRIPT_DIR</c>, and the
/// writer does nothing while that path is unset, missing or not a mount point.
/// </summary>
public class TranscriptTests : IDisposable
{
    private const string Password = "kit-test-password";

    private readonly string root = Path.Combine(Path.GetTempPath(), "kit-transcript-tests-" + Guid.NewGuid().ToString("N"));

    public TranscriptTests() => Directory.CreateDirectory(root);

    public void Dispose()
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private string Volume => Path.Combine(root, "volume");

    // ---- the path is set, unset, missing or not mounted ------------------------------------------

    [Fact]
    public async Task BEH_TRANSCRIPT_1_with_no_volume_path_a_chat_turn_still_replies_200_and_writes_nothing()
    {
        var sessions = new SessionStore();
        var writer = new TranscriptWriter(null, _ => true);
        var before = Snapshot(RepoLayout.Root);

        var r = Router(new FakeChat("Hello."), writer, sessions).Route("POST", "/api/projects/kit/chat", Cookie(sessions.Create()), body: Turn(("user", "hi")));

        Assert.Equal(200, r.Status);
        await writer.Flushed;
        Assert.Empty(Directory.GetFileSystemEntries(root));
        Assert.Equal(before, Snapshot(RepoLayout.Root));
    }

    [Fact]
    public async Task BEH_TRANSCRIPT_1_a_path_that_is_set_but_missing_writes_nothing_and_still_replies_200()
    {
        var sessions = new SessionStore();
        var writer = new TranscriptWriter(Volume, _ => true);

        var r = Router(new FakeChat("Hello."), writer, sessions).Route("POST", "/api/projects/kit/chat", Cookie(sessions.Create()), body: Turn(("user", "hi")));

        Assert.Equal(200, r.Status);
        await writer.Flushed;
        Assert.False(Directory.Exists(Volume));
    }

    [Fact]
    public async Task BEH_TRANSCRIPT_1_a_path_that_is_set_but_not_a_mount_point_writes_nothing_and_still_replies_200()
    {
        Directory.CreateDirectory(Volume);
        var sessions = new SessionStore();
        var writer = new TranscriptWriter(Volume, _ => false);

        var r = Router(new FakeChat("Hello."), writer, sessions).Route("POST", "/api/projects/kit/chat", Cookie(sessions.Create()), body: Turn(("user", "hi")));

        Assert.Equal(200, r.Status);
        await writer.Flushed;
        Assert.Empty(Directory.GetFileSystemEntries(Volume));
    }

    [Fact]
    public void BEH_TRANSCRIPT_1_the_real_mount_check_refuses_a_plain_directory_and_accepts_the_root()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        Directory.CreateDirectory(Volume);

        Assert.False(TranscriptWriter.IsMountPoint(Volume));
        Assert.False(TranscriptWriter.IsMountPoint(Path.Combine(root, "missing")));
        Assert.True(TranscriptWriter.IsMountPoint("/"));
    }

    // ---- his session writes one file per conversation ---------------------------------------------

    [Fact]
    public async Task BEH_TRANSCRIPT_1_with_the_path_mounted_one_turn_from_his_session_writes_one_file_for_that_conversation()
    {
        Directory.CreateDirectory(Volume);
        var sessions = new SessionStore();
        var writer = new TranscriptWriter(Volume, _ => true);
        var router = Router(new FakeChat("Hello."), writer, sessions);

        Assert.Equal(200, router.Route("POST", "/api/projects/kit/chat", Cookie(sessions.Create()), body: Turn(("user", "hi"))).Status);
        await writer.Flushed;

        var first = Assert.Single(Directory.GetFiles(Volume));
        var text = await File.ReadAllTextAsync(first);
        Assert.Contains("hi", text, StringComparison.Ordinal);
        Assert.Contains("Hello.", text, StringComparison.Ordinal);

        // The next turn resends the whole conversation, so it is the same file, grown.
        Assert.Equal(200, router.Route("POST", "/api/projects/kit/chat", Cookie(sessions.Create()), body: Turn(("user", "hi"), ("agent", "Hello."), ("user", "and then?"))).Status);
        await writer.Flushed;

        var after = Assert.Single(Directory.GetFiles(Volume));
        Assert.Equal(first, after);
        Assert.Contains("and then?", await File.ReadAllTextAsync(after), StringComparison.Ordinal);
    }

    [Fact]
    public async Task BEH_TRANSCRIPT_1_a_turn_from_another_user_or_a_tester_writes_no_file_at_all()
    {
        Directory.CreateDirectory(Volume);
        var sessions = new SessionStore();
        var writer = new TranscriptWriter(Volume, _ => true);
        var router = Router(new FakeChat("Hello."), writer, sessions);
        var ann = Cookie(sessions.Create("ann"));

        var r = router.Route("POST", "/api/projects/kit/chat", ann, body: Turn(("user", "hi")));

        Assert.NotEqual(200, r.Status);
        await writer.Flushed;
        Assert.Empty(Directory.GetFileSystemEntries(Volume));
    }

    // ---- the repo and the file itself ---------------------------------------------------------------

    [Fact]
    public async Task BEH_TRANSCRIPT_1_nothing_is_written_under_the_repo_tree()
    {
        Directory.CreateDirectory(Volume);
        var sessions = new SessionStore();
        var writer = new TranscriptWriter(Volume, _ => true);
        var before = Snapshot(RepoLayout.Root);

        Assert.Equal(200, Router(new FakeChat("Hello."), writer, sessions).Route("POST", "/api/projects/kit/chat", Cookie(sessions.Create()), body: Turn(("user", "hi"))).Status);
        await writer.Flushed;

        var written = Assert.Single(Directory.GetFiles(Volume));
        Assert.False(Path.GetFullPath(written).StartsWith(Path.GetFullPath(RepoLayout.Root), StringComparison.Ordinal));
        Assert.Equal(before, Snapshot(RepoLayout.Root));
    }

    [Fact]
    public async Task BEH_TRANSCRIPT_1_the_written_file_is_owner_only()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        Directory.CreateDirectory(Volume);
        var sessions = new SessionStore();
        var writer = new TranscriptWriter(Volume, _ => true);

        Assert.Equal(200, Router(new FakeChat("Hello."), writer, sessions).Route("POST", "/api/projects/kit/chat", Cookie(sessions.Create()), body: Turn(("user", "hi"))).Status);
        await writer.Flushed;

        var written = Assert.Single(Directory.GetFiles(Volume));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(written));
    }

    [Fact]
    public async Task BEH_TRANSCRIPT_1_a_write_error_on_the_mounted_volume_is_logged_and_does_not_fail_the_reply()
    {
        Directory.CreateDirectory(Volume);
        var logged = new List<string>();
        var writer = new TranscriptWriter(Volume, _ => true, logged.Add);
        var turns = new[] { new TriageTurn(true, "hi") };

        // A directory where the file goes makes the write fail, on any user, as a full or read-only disk would.
        Directory.CreateDirectory(writer.FileFor("kit", turns));

        var sessions = new SessionStore();
        var r = Router(new FakeChat("Hello."), writer, sessions).Route("POST", "/api/projects/kit/chat", Cookie(sessions.Create()), body: Turn(("user", "hi")));

        Assert.Equal(200, r.Status);
        Assert.IsType<TriageAnswer>(r.Body);
        await writer.Flushed;
        Assert.Single(logged);
    }

    // ---- no volume claim, and the path comes only from configuration -----------------------------

    [Fact]
    public void BEH_TRANSCRIPT_1_the_path_comes_only_from_configuration()
    {
        var set = KitSettings.FromEnvironment(Env(("KIT_TRANSCRIPT_DIR", Volume)), RepoLayout.Root);
        var unset = KitSettings.FromEnvironment(Env(), RepoLayout.Root);

        Assert.Equal(Volume, set.TranscriptDirectory);
        Assert.Null(unset.TranscriptDirectory);
    }

    [Fact]
    public void BEH_TRANSCRIPT_1_no_volume_claim_or_mount_manifest_names_the_transcripts()
    {
        var helm = Path.Combine(RepoLayout.Root, "helm");
        var manifests = Directory.GetFiles(helm, "*", SearchOption.AllDirectories);

        Assert.NotEmpty(manifests);
        foreach (var file in manifests)
        {
            var text = File.ReadAllText(file);
            Assert.DoesNotContain("PersistentVolumeClaim", text, StringComparison.Ordinal);
            Assert.DoesNotContain("KIT_TRANSCRIPT_DIR", text, StringComparison.Ordinal);
            Assert.DoesNotContain("transcript", text, StringComparison.OrdinalIgnoreCase);
        }
    }

    // ---- helpers ------------------------------------------------------------------------------------

    private static IKitRouter Router(ITriageChat model, TranscriptWriter writer, SessionStore sessions)
    {
        var corpora = new CorpusDirectory(RepoLayout.FrozenBehaviours, RepoLayout.FrozenRoot);
        var viewer = new ProjectViewer(corpora, new CorpusParser(), new BehaviourResolver(), new TestGenerator(), new ProjectReporter());
        var inner = new KitRouter(
            corpora,
            viewer,
            new UiBundle(Path.Combine(RepoLayout.Root, "no-bundle-here")),
            Password,
            new OriginPolicy(new UrlParser(), null),
            sessions,
            new SignInThrottle(),
            triage: model);
        return new TranscriptRouter(inner, sessions, Password, writer);
    }

    private static string Cookie(string token) => $"kit_session={token}";

    private static JsonElement Turn(params (string From, string Text)[] messages) =>
        JsonSerializer.SerializeToElement(new { messages = messages.Select(m => new { from = m.From, text = m.Text }) });

    private static Func<string, string?> Env(params (string Key, string Value)[] pairs)
    {
        var env = pairs.ToDictionary(p => p.Key, p => p.Value);
        return k => env.GetValueOrDefault(k);
    }

    /// <summary>The top level of a directory, as names: a write into the repo at the top would change it.</summary>
    private static string Snapshot(string dir) =>
        string.Join("\n", Directory.GetFileSystemEntries(dir).Select(Path.GetFileName).Order(StringComparer.Ordinal));

    private sealed class FakeChat(string reply) : ITriageChat
    {
        public string Model => "fake-model";

        public Task<TriageReply> ReplyAsync(string context, IReadOnlyList<TriageTurn> turns, string? instructions = null, bool actions = false, Func<IReadOnlyList<string>, string>? read = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(new TriageReply(reply));
    }
}
