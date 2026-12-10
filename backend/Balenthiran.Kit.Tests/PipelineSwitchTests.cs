using System.Text.Json;
using Balenthiran.Kit.Abstractions.DataModels;
using Balenthiran.Kit.Database;
using Balenthiran.Kit.DataModels.Models;
using Balenthiran.Kit.Services;

namespace Balenthiran.Kit.Tests;

/// <summary>
/// <c># kit:pipeline on|off</c> (BEH-ORCH-15): the per-project switch for Kit's agents — read from the
/// project's primary file, written by the operator from its Settings page, with KIT_PIPELINE_PROJECTS as
/// the starting value when there is no line.
/// </summary>
public class PipelineSwitchTests
{
    private const string Plain = "behaviour BEH-1 \"a thing\"\n  when opens page:Home\n";

    private readonly CorpusWriter _writer = new(new CorpusParser());

    private static (string Dir, KitRouter Router, ProjectViewer Viewer) Rig(IReadOnlySet<string>? start, params (string App, string Text)[] files)
    {
        var dir = Directory.CreateTempSubdirectory("kit-pipeline-switch-").FullName;
        foreach (var (app, text) in files)
        {
            File.WriteAllText(Path.Combine(dir, app + ".beh"), text);
        }

        var corpora = new CorpusDirectory(dir, RepoLayout.Root);
        var viewer = new ProjectViewer(corpora, new CorpusParser(), new BehaviourResolver(), new TestGenerator(), new ProjectReporter(), pipelineStart: new PipelineStart(start));
        var router = new KitRouter(corpora, viewer, new UiBundle(Path.Combine(dir, "no-bundle")), null);
        return (dir, router, viewer);
    }

    private static JsonElement Json(object value) => JsonSerializer.SerializeToElement(value);

    private static bool PipelineOf(ProjectViewer viewer, string app) => ((IProjectSummary)viewer.Summary(app)).Pipeline;

    [Theory]
    [InlineData("# kit:pipeline on\n", true)]
    [InlineData("# kit:pipeline off\n", false)]
    [InlineData("#   kit:pipeline   on  \r\n", true)]
    [InlineData("behaviour BEH-1 \"a\"\n", null)]
    [InlineData("# kit:pipeline\n", null)]
    [InlineData("# kit:pipeline maybe\n# kit:pipeline off\n", false)]
    [InlineData("# kit:pipelined on\n", null)]
    [InlineData("# kit:pipeline off\n# kit:pipeline on\n", false)]
    public void BEH_ORCH_15_the_directive_reads_the_first_well_formed_line(string text, bool? expected)
    {
        Assert.Equal(expected, PipelineDirective.Read(text));
    }

    [Fact]
    public void BEH_ORCH_15_the_writer_writes_both_states_and_replaces_what_is_there()
    {
        var on = _writer.SetPipeline("# kit:repo o/r@dev\n\n" + Plain, true);
        Assert.True(on.Ok);
        Assert.Equal("# kit:repo o/r@dev\n# kit:pipeline on\n\n" + Plain, on.Text);

        var off = _writer.SetPipeline(on.Text!, false);
        Assert.Equal("# kit:repo o/r@dev\n# kit:pipeline off\n\n" + Plain, off.Text);

        var many = _writer.SetPipeline("# kit:pipeline on\n# kit:pipeline bogus\n" + Plain, false);
        Assert.Equal(1, many.Text!.Split("kit:pipeline").Length - 1);
        Assert.False(PipelineDirective.Read(many.Text!));

        Assert.Equal(off.Text, _writer.SetPipeline(off.Text!, false).Text);
    }

    [Fact]
    public void BEH_ORCH_15_the_route_writes_the_line_and_the_summary_follows()
    {
        var (dir, router, viewer) = Rig(new HashSet<string> { "app" }, ("app", Plain));
        var file = Path.Combine(dir, "app.beh");
        Assert.True(PipelineOf(viewer, "app"));

        Assert.Equal(200, router.Route("POST", "/api/projects/app/pipeline", body: Json(new { pipeline = false })).Status);
        Assert.False(PipelineOf(viewer, "app"));
        Assert.Contains("# kit:pipeline off", File.ReadAllText(file), StringComparison.Ordinal);

        Assert.Equal(200, router.Route("POST", "/api/projects/app/pipeline", body: Json(new { pipeline = true })).Status);
        Assert.True(PipelineOf(viewer, "app"));
        Assert.Equal(1, File.ReadAllText(file).Split("kit:pipeline").Length - 1);
    }

    [Fact]
    public void BEH_ORCH_15_with_no_line_the_starting_value_decides()
    {
        var (_, _, named) = Rig(new HashSet<string> { "kit" }, ("kit", Plain), ("other", Plain));
        Assert.True(PipelineOf(named, "kit"));
        Assert.False(PipelineOf(named, "other"));

        var (_, _, unset) = Rig(null, ("other", Plain));
        Assert.True(PipelineOf(unset, "other"));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"pipeline\":\"yes\"}")]
    [InlineData("{\"pipeline\":null}")]
    public void BEH_ORCH_15_the_body_must_say_true_or_false(string body)
    {
        var (_, router, _) = Rig(null, ("app", Plain));

        Assert.Equal(400, router.Route("POST", "/api/projects/app/pipeline", body: JsonDocument.Parse(body).RootElement).Status);
    }

    [Fact]
    public void BEH_ORCH_15_a_signed_in_non_operator_is_refused_with_403_and_writes_nothing()
    {
        const string operatorPassword = "operator-pw";
        const string annPassword = "ann-first-password";
        var dir = Directory.CreateTempSubdirectory("kit-pipeline-switch-").FullName;
        File.WriteAllText(Path.Combine(dir, "app.beh"), Plain);

        var corpora = new CorpusDirectory(dir, RepoLayout.Root);
        var viewer = new ProjectViewer(corpora, new CorpusParser(), new BehaviourResolver(), new TestGenerator(), new ProjectReporter(), pipelineStart: new PipelineStart(new HashSet<string> { "app" }));
        var users = new AccountsTests.MemoryUsers();
        users.Add("ann", PasswordHash.Hash(annPassword, iterations: 1000));
        var router = new KitRouter(corpora, viewer, new UiBundle(Path.Combine(dir, "no-bundle")), operatorPassword, new OriginPolicy(new UrlParser(), null), new SessionStore(), new SignInThrottle(), users: users);

        var ann = SignIn(router, "ann", annPassword);
        var refused = router.Route("POST", "/api/projects/app/pipeline", ann, body: Json(new { pipeline = false }));

        Assert.Equal(403, refused.Status);
        Assert.Equal("not-yours", Assert.IsType<ApiError>(refused.Body).Error);
        Assert.Equal(Plain, File.ReadAllText(Path.Combine(dir, "app.beh")));
        Assert.True(PipelineOf(viewer, "app"));
    }

    private static string SignIn(KitRouter router, string name, string password)
    {
        var r = router.Route("POST", "/api/session", body: Json(new { username = name, password }));
        Assert.Equal(200, r.Status);
        return r.SetCookie!.Split(';')[0];
    }

    [Fact]
    public void BEH_ORCH_15_a_secondary_file_is_refused_saying_where_to_set_it_and_follows_its_primary()
    {
        var (dir, router, viewer) = Rig(
            new HashSet<string> { "kit", "kit-ui" },
            ("kit", "# kit:project kit\n# kit:pipeline off\nbehaviour BEH-1 \"a\"\n  when opens page:Home\n"),
            ("kit-ui", "# kit:project kit\nbehaviour BEH-2 \"b\"\n  when opens page:Home\n"));

        var r = router.Route("POST", "/api/projects/kit-ui/pipeline", body: Json(new { pipeline = true }));

        Assert.Equal(409, r.Status);
        Assert.Equal("not-primary", Assert.IsType<ApiError>(r.Body).Error);
        Assert.DoesNotContain("kit:pipeline", File.ReadAllText(Path.Combine(dir, "kit-ui.beh")), StringComparison.Ordinal);
        Assert.False(PipelineOf(viewer, "kit-ui"));
    }
}
