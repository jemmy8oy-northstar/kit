using System.Text.Json;
using Balenthiran.Kit.Database;
using Balenthiran.Kit.DataModels.Models;
using Balenthiran.Kit.Services;

namespace Balenthiran.Kit.Tests;

/// <summary>
/// kit-ui.beh <c>BEH-HOOKOUT-1</c>: Kit calls out to one integration a project configures with a
/// <c># kit:hook &lt;url&gt;</c> line, when an item is approved or a build finishes. The call never holds
/// the event up, and a refusal or a timeout is recorded on the project, not raised to him.
/// The build case sits in <see cref="PipelineTests"/>, where a build run can be started and finished.
/// </summary>
public class OutboundHookTests
{
    private const string Hook = "https://hooks.example.test/kit";

    private const string WithHook = "# kit:hook " + Hook + "\nbehaviour BEH-1 \"a thing\"\n  when opens page:Home\n";

    private const string Plain = "behaviour BEH-1 \"a thing\"\n  when opens page:Home\n";

    /// <summary>Records each call Kit makes and answers with <see cref="Answer"/>; a 200 when none is set.</summary>
    public sealed class Recorder : IHookSender
    {
        public List<(Uri To, string Body)> Calls { get; } = [];

        public Func<Uri, CancellationToken, Task<int>>? Answer { get; set; }

        public async Task<int> SendAsync(Uri to, string body, CancellationToken cancellationToken)
        {
            Calls.Add((to, body));
            return Answer is null ? 200 : await Answer(to, cancellationToken);
        }
    }

    private static (string Dir, KitRouter Router, OutboundHooks Hooks) Rig(IHookSender sender, TimeSpan? timeout = null, params (string App, string Text)[] files)
    {
        var dir = Directory.CreateTempSubdirectory("kit-hookout-").FullName;
        foreach (var (app, text) in files)
        {
            File.WriteAllText(Path.Combine(dir, app + ".beh"), text);
        }

        var corpora = new CorpusDirectory(dir, RepoLayout.Root);
        var viewer = new ProjectViewer(corpora, new CorpusParser(), new BehaviourResolver(), new TestGenerator(), new ProjectReporter());
        var hooks = new OutboundHooks(corpora, sender, timeout);
        var router = new KitRouter(corpora, viewer, new UiBundle(Path.Combine(dir, "no-bundle")), null, outbound: hooks);
        return (dir, router, hooks);
    }

    private static JsonElement Json(object value) => JsonSerializer.SerializeToElement(value);

    private static int Approve(KitRouter router, string app, string id) =>
        router.Route("POST", $"/api/projects/{app}/behaviours/{id}/review", body: Json(new { state = "approved" })).Status;

    [Fact]
    public async Task BEH_HOOKOUT_1_an_approved_item_calls_the_one_integration_once_with_the_project_and_the_event()
    {
        var sender = new Recorder();
        var (dir, router, hooks) = Rig(sender, files: [("app", WithHook)]);

        Assert.Equal(200, Approve(router, "app", "BEH-1"));
        await hooks.Idle();

        var call = Assert.Single(sender.Calls);
        Assert.Equal(Hook, call.To.ToString());
        using var sent = JsonDocument.Parse(call.Body);
        Assert.Equal("app", sent.RootElement.GetProperty("project").GetString());
        Assert.Equal(OutboundHooks.ItemApproved, sent.RootElement.GetProperty("event").GetString());
        Assert.Equal("BEH-1", sent.RootElement.GetProperty("item").GetString());
        Assert.Contains("review approved", File.ReadAllText(Path.Combine(dir, "app.beh")), StringComparison.Ordinal);
    }

    [Fact]
    public async Task BEH_HOOKOUT_1_an_event_in_project_a_never_calls_the_integration_configured_only_for_project_b()
    {
        var sender = new Recorder();
        var (_, router, hooks) = Rig(sender, files: [("a", Plain), ("b", WithHook)]);

        Assert.Equal(200, Approve(router, "a", "BEH-1"));
        await hooks.Idle();
        Assert.Empty(sender.Calls);

        Assert.Equal(200, Approve(router, "b", "BEH-1"));
        await hooks.Idle();
        var call = Assert.Single(sender.Calls);
        using var sent = JsonDocument.Parse(call.Body);
        Assert.Equal("b", sent.RootElement.GetProperty("project").GetString());
    }

    [Fact]
    public async Task BEH_HOOKOUT_1_with_no_integration_an_approved_item_makes_no_call_and_completes()
    {
        var sender = new Recorder();
        var (dir, router, hooks) = Rig(sender, files: [("app", Plain)]);

        Assert.Equal(200, Approve(router, "app", "BEH-1"));
        await hooks.Idle();

        Assert.Empty(sender.Calls);
        Assert.Empty(hooks.Failures("app"));
        Assert.Contains("review approved", File.ReadAllText(Path.Combine(dir, "app.beh")), StringComparison.Ordinal);
    }

    [Fact]
    public async Task BEH_HOOKOUT_1_a_refused_or_timed_out_call_still_completes_and_is_recorded_on_the_project()
    {
        var sender = new Recorder { Answer = (_, _) => Task.FromResult(500) };
        var (dir, router, hooks) = Rig(sender, timeout: TimeSpan.FromMilliseconds(50), files: [("app", WithHook + "behaviour BEH-2 \"b\"\n  when opens page:Home\n")]);

        // Refused: the integration answers 500. The approval is written and answered as before.
        Assert.Equal(200, Approve(router, "app", "BEH-1"));
        await hooks.Idle();

        // Timed out: the integration never answers, and the call is cut at the timeout.
        sender.Answer = async (_, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return 200;
        };
        Assert.Equal(200, Approve(router, "app", "BEH-2"));
        await hooks.Idle();

        Assert.Equal(2, sender.Calls.Count);
        var failures = hooks.Failures("app");
        Assert.Equal(new[] { "refused with HTTP 500", "timed out" }, failures.Select(f => f.Reason));
        Assert.All(failures, f => Assert.Equal(OutboundHooks.ItemApproved, f.Event));
        var written = File.ReadAllText(Path.Combine(dir, "app.beh"));
        Assert.Contains("behaviour BEH-1", written, StringComparison.Ordinal);
        Assert.Equal(2, written.Split("review approved").Length - 1);
    }

    [Fact]
    public void BEH_HOOKOUT_1_nothing_in_this_change_opens_an_inbound_endpoint_or_accepts_a_call_from_outside()
    {
        var (_, router, _) = Rig(new Recorder(), files: [("app", WithHook)]);

        Assert.Equal(404, router.Route("POST", "/api/hooks", body: Json(new { project = "app", @event = "item.approved" })).Status);
        Assert.Equal(404, router.Route("POST", "/api/hooks/inbound", body: Json(new { })).Status);
        Assert.Equal(404, router.Route("POST", "/api/projects/app/hooks", body: Json(new { })).Status);
    }

    [Fact]
    public void BEH_HOOKOUT_1_nothing_in_this_change_reads_external_data_such_as_logs()
    {
        var (_, router, _) = Rig(new Recorder(), files: [("app", WithHook)]);

        Assert.Equal(404, router.Route("GET", "/api/projects/app/logs").Status);
        Assert.Equal(404, router.Route("GET", "/api/projects/app/external").Status);
        Assert.Equal(404, router.Route("GET", "/api/external-data").Status);
    }
}
