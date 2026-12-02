using System.Diagnostics;
using System.Net;
using System.Text.Json;
using Balenthiran.Kit.Database;
using Balenthiran.Kit.Services;

namespace Balenthiran.Kit.Tests;

/// <summary>
/// The runner's two scripts, <c>runner/entrypoint.sh</c> (one agent run) and <c>runner/pool.sh</c>
/// (the pod loop), run for real with stub <c>claude</c>, <c>git</c>, <c>curl</c> and <c>kit-run</c>
/// first on PATH (kit-ui.beh BEH-USERS-9, kit#708). The assertions are about what the agent
/// process and Kit's API actually receive: which credentials reach the model, and what usage
/// is reported when a run is on the subscription. Every directory the scripts could delete from
/// is a temp dir, never <c>/work</c> or <c>/home/runner</c>.
/// </summary>
public class RunnerScriptTests
{
    private const string Plain = "{\"type\":\"result\",\"result\":\"done\",\"usage\":{\"input_tokens\":11,\"output_tokens\":22,"
        + "\"cache_creation_input_tokens\":33,\"cache_read_input_tokens\":44,\"server_tool_use\":{\"web_search_requests\":1},\"service_tier\":\"standard\"}}";

    // ── entrypoint.sh ────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Without_the_OAuth_token_the_agent_goes_through_Kit_with_the_run_token_and_no_usage_is_written()
    {
        using var rig = new Rig();
        rig.EntrypointStubs(Plain, claudeExit: 0);
        var usage = Path.Combine(rig.Rec, "usage.json");

        var r = rig.Entrypoint(new() { ["KIT_USAGE_FILE"] = usage });

        Assert.True(r.Status == 0, r.Stderr);
        var seen = rig.ClaudeEnv();
        Assert.Equal("http://kit.test/kit/api/agent", seen["ANTHROPIC_BASE_URL"]);
        Assert.Equal("run-secret", seen["ANTHROPIC_API_KEY"]);
        Assert.False(seen.ContainsKey("CLAUDE_CODE_OAUTH_TOKEN"), "the subscription token must not exist on the Kit path");
        Assert.False(File.Exists(usage), "Kit's proxy counts this run; nothing is reported from the run");
    }

    [Fact]
    public void The_agents_home_and_temp_are_on_the_runs_scratch_disk_not_the_small_home_volume()
    {
        // claude-code-bot#151: an SDK or browser installed under a 512Mi home evicted the pod, and the run was lost.
        using var rig = new Rig();
        rig.EntrypointStubs(Plain, claudeExit: 0);

        var r = rig.Entrypoint(new());

        Assert.True(r.Status == 0, r.Stderr);
        var seen = rig.ClaudeEnv();
        var work = Path.GetFullPath(rig.Work) + Path.DirectorySeparatorChar;
        Assert.StartsWith(work, seen["HOME"]);
        Assert.StartsWith(work, seen["TMPDIR"]);
        Assert.NotEqual(seen["HOME"], seen["TMPDIR"]);
        Assert.Empty(Directory.GetFileSystemEntries(rig.Work).Where(p => Path.GetFileName(p).StartsWith("run.", StringComparison.Ordinal)));
    }

    [Fact]
    public void Without_the_OAuth_token_a_parent_token_is_dropped_so_it_cannot_leak_into_a_proxied_run()
    {
        using var rig = new Rig();
        rig.EntrypointStubs(Plain, claudeExit: 0);

        var r = rig.Entrypoint(new() { ["ANTHROPIC_AUTH_TOKEN"] = "stray" });

        Assert.True(r.Status == 0, r.Stderr);
        Assert.False(rig.ClaudeEnv().ContainsKey("ANTHROPIC_AUTH_TOKEN"));
    }

    [Fact]
    public void With_the_OAuth_token_the_agent_gets_it_and_no_API_key_or_base_url_and_the_four_counts_are_written()
    {
        using var rig = new Rig();
        rig.EntrypointStubs(Plain, claudeExit: 0);
        var usage = Path.Combine(rig.Rec, "usage.json");

        var r = rig.Entrypoint(new()
        {
            ["CLAUDE_CODE_OAUTH_TOKEN"] = "oauth-secret",
            ["ANTHROPIC_API_KEY"] = "parent-key",
            ["ANTHROPIC_BASE_URL"] = "http://parent.invalid",
            ["KIT_USAGE_FILE"] = usage,
        });

        Assert.True(r.Status == 0, r.Stderr);
        var seen = rig.ClaudeEnv();
        Assert.Equal("oauth-secret", seen["CLAUDE_CODE_OAUTH_TOKEN"]);
        Assert.False(seen.ContainsKey("ANTHROPIC_API_KEY"), "an API key would win over the OAuth token");
        Assert.False(seen.ContainsKey("ANTHROPIC_BASE_URL"), "the subscription goes straight to Anthropic");
        // Exactly the four counts, in this order; server_tool_use and service_tier are dropped.
        Assert.Equal("{\"input_tokens\":11,\"output_tokens\":22,\"cache_creation_input_tokens\":33,\"cache_read_input_tokens\":44}",
            File.ReadAllText(usage));
    }

    [Fact]
    public void A_missing_negative_or_non_integer_count_is_written_as_zero()
    {
        using var rig = new Rig();
        rig.EntrypointStubs("{\"type\":\"result\",\"result\":\"done\",\"usage\":{\"input_tokens\":5,\"output_tokens\":-1,"
            + "\"cache_creation_input_tokens\":2.5,\"extra\":9}}", claudeExit: 0);
        var usage = Path.Combine(rig.Rec, "usage.json");

        var r = rig.Entrypoint(new() { ["CLAUDE_CODE_OAUTH_TOKEN"] = "t", ["KIT_USAGE_FILE"] = usage });

        Assert.True(r.Status == 0, r.Stderr);
        Assert.Equal("{\"input_tokens\":5,\"output_tokens\":0,\"cache_creation_input_tokens\":0,\"cache_read_input_tokens\":0}",
            File.ReadAllText(usage));
    }

    [Fact]
    public void A_string_count_is_written_as_zero_rather_than_trusted()
    {
        using var rig = new Rig();
        rig.EntrypointStubs("{\"result\":\"x\",\"usage\":{\"input_tokens\":\"7\",\"output_tokens\":3}}", claudeExit: 0);
        var usage = Path.Combine(rig.Rec, "usage.json");

        rig.Entrypoint(new() { ["CLAUDE_CODE_OAUTH_TOKEN"] = "t", ["KIT_USAGE_FILE"] = usage });

        Assert.Equal("{\"input_tokens\":0,\"output_tokens\":3,\"cache_creation_input_tokens\":0,\"cache_read_input_tokens\":0}",
            File.ReadAllText(usage));
    }

    [Fact]
    public void The_agents_result_text_is_printed_on_stdout()
    {
        using var rig = new Rig();
        rig.EntrypointStubs(Plain, claudeExit: 0);

        var r = rig.Entrypoint(new());

        Assert.True(r.Status == 0, r.Stderr);
        Assert.Contains("\ndone\n", "\n" + r.Stdout);
    }

    [Fact]
    public void A_failing_agent_makes_the_script_exit_with_its_code_and_its_usage_is_still_written()
    {
        using var rig = new Rig();
        rig.EntrypointStubs(Plain, claudeExit: 3);
        var usage = Path.Combine(rig.Rec, "usage.json");

        var r = rig.Entrypoint(new() { ["CLAUDE_CODE_OAUTH_TOKEN"] = "t", ["KIT_USAGE_FILE"] = usage });

        Assert.Equal(3, r.Status);
        Assert.Contains("claude exited 3", r.Stderr);
        Assert.Equal("{\"input_tokens\":11,\"output_tokens\":22,\"cache_creation_input_tokens\":33,\"cache_read_input_tokens\":44}",
            File.ReadAllText(usage));
    }

    // ── pool.sh ──────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The pool runs as either program (BEH-ORCH-7, slice 2): pool.sh under bash, or the C# one, which is a reference
    /// of this project and so sits beside the test assembly. Both face every pool case below, against the same fake
    /// claimer over HTTP, so what is compared is what each does, not how it is written.
    /// </summary>
    public static TheoryData<string> Impls => ["bash", "csharp"];

    [Theory]
    [InlineData("bash", 15)]
    [InlineData("bash", 100)]
    [InlineData("bash", null)]
    [InlineData("csharp", 15)]
    [InlineData("csharp", 100)]
    [InlineData("csharp", null)]
    public void BEH_ORCH_5_The_pool_gives_a_run_the_claims_turn_limit_and_none_when_the_claim_has_none(string impl, int? maxTurns)
    {
        using var rig = new Rig();
        // The claim body is what the server itself writes for this PoolClaim, not typed by hand.
        var claim = new PoolClaim("r1", "tok", "o/r", "t", "", "sonnet", maxTurns);
        rig.PoolStubs([200], writesUsage: false, claimJson: JsonSerializer.Serialize(claim, new EngineJsonSerialiser().Options));

        var r = rig.Pool(impl);

        Assert.True(r.Status == 0, r.Stderr);
        var seen = rig.KitRunEnv();
        if (maxTurns is null)
        {
            Assert.False(seen.ContainsKey("KIT_MAX_TURNS"), "a run with no limit must not be given an empty one");
        }
        else
        {
            Assert.Equal(maxTurns.ToString(), seen["KIT_MAX_TURNS"]);
        }
    }

    [Theory]
    [InlineData("bash", 1800)]
    [InlineData("bash", null)]
    [InlineData("csharp", 1800)]
    [InlineData("csharp", null)]
    public void BEH_ORCH_17_The_pool_gives_a_run_the_claims_time_limit_and_none_when_the_claim_has_none(string impl, int? maxSeconds)
    {
        using var rig = new Rig();
        // The claim body is what the server itself writes for this PoolClaim, not typed by hand.
        var claim = new PoolClaim("r1", "tok", "o/r", "t", "", "sonnet", 15, "test", maxSeconds);
        rig.PoolStubs([200], writesUsage: false, claimJson: JsonSerializer.Serialize(claim, new EngineJsonSerialiser().Options));

        var r = rig.Pool(impl);

        Assert.True(r.Status == 0, r.Stderr);
        var seen = rig.KitRunEnv();
        Assert.Equal(("15", "test"), (seen["KIT_MAX_TURNS"], seen["KIT_STAGE"]));
        if (maxSeconds is null)
        {
            Assert.False(seen.ContainsKey("KIT_RUN_MAX_SECONDS"), "a run with no limit must keep kit-run's own, not be given an empty one");
        }
        else
        {
            Assert.Equal(maxSeconds.ToString(), seen["KIT_RUN_MAX_SECONDS"]);
        }
    }

    [Theory, MemberData(nameof(Impls))]
    public void A_subscription_run_is_reported_finished_with_its_usage_and_never_sees_the_pool_token(string impl)
    {
        using var rig = new Rig();
        rig.PoolStubs([200], writesUsage: true);

        var r = rig.Pool(impl);

        Assert.True(r.Status == 0, r.Stderr);
        var reports = rig.Finished();
        Assert.Single(reports);
        Assert.Equal("{\"status\":\"finished\",\"usage\":{\"input_tokens\":1,\"output_tokens\":2,"
            + "\"cache_creation_input_tokens\":3,\"cache_read_input_tokens\":4}}", reports[0]);
        var seen = rig.KitRunEnv();
        Assert.False(seen.ContainsKey("KIT_RUNNER_POOL_TOKEN"), "a run must never see the pool credential");
        Assert.Equal("r1", seen["KIT_RUN_ID"]);
        Assert.Equal("tok", seen["KIT_RUN_TOKEN"]);
        Assert.Equal("o/r", seen["KIT_REPO"]);
        Assert.Equal("sonnet", seen["KIT_MODEL"]);
        Assert.True(seen.ContainsKey("KIT_USAGE_FILE"));
    }

    [Theory, MemberData(nameof(Impls))]
    public void When_Kit_refuses_a_report_that_carries_usage_it_is_sent_again_without_it(string impl)
    {
        using var rig = new Rig();
        rig.PoolStubs([400, 200], writesUsage: true);

        var r = rig.Pool(impl);

        Assert.True(r.Status == 0, r.Stderr);
        var reports = rig.Finished();
        Assert.Equal(2, reports.Length);
        Assert.Contains("\"usage\"", reports[0]);
        Assert.Equal("{\"status\":\"finished\"}", reports[1]);
        Assert.Contains("Kit answered 400 to r1's report, sending less", r.Stderr);
    }

    [Theory, MemberData(nameof(Impls))]
    public void A_run_that_wrote_no_usage_is_reported_finished_exactly_once_and_plain(string impl)
    {
        using var rig = new Rig();
        rig.PoolStubs([200], writesUsage: false);

        var r = rig.Pool(impl);

        Assert.True(r.Status == 0, r.Stderr);
        Assert.Equal(["{\"status\":\"finished\"}"], rig.Finished());
    }

    [Theory, MemberData(nameof(Impls))]
    public void A_failed_run_reports_the_step_and_exit_code_its_runner_wrote(string impl)
    {
        using var rig = new Rig();
        rig.PoolStubs([200], writesUsage: false, runExit: 128, writesFailure: "clone exit 128");

        var r = rig.Pool(impl);

        Assert.True(r.Status == 0, r.Stderr);
        Assert.Equal(["{\"status\":\"failed\",\"failure\":\"clone exit 128\"}"], rig.Finished());
    }

    [Theory, MemberData(nameof(Impls))]
    public void A_failed_run_that_wrote_no_failure_is_reported_as_the_run_failing_with_its_status(string impl)
    {
        using var rig = new Rig();
        rig.PoolStubs([200], writesUsage: false, runExit: 3);

        var r = rig.Pool(impl);

        Assert.True(r.Status == 0, r.Stderr);
        Assert.Equal(["{\"status\":\"failed\",\"failure\":\"run exit 3\"}"], rig.Finished());
    }

    [Theory, MemberData(nameof(Impls))]
    public void A_refused_failed_report_is_sent_again_as_the_status_alone(string impl)
    {
        using var rig = new Rig();
        rig.PoolStubs([400, 200], writesUsage: false, runExit: 3);

        var r = rig.Pool(impl);

        Assert.True(r.Status == 0, r.Stderr);
        Assert.Equal(["{\"status\":\"failed\",\"failure\":\"run exit 3\"}", "{\"status\":\"failed\"}"], rig.Finished());
    }

    // Behaviours pool.sh has always had and no test held, added with the C# port so both programs answer to them.

    [Theory, MemberData(nameof(Impls))]
    public void A_report_Kit_never_accepts_is_tried_three_ways_and_then_named_as_not_reported(string impl)
    {
        using var rig = new Rig();
        rig.PoolStubs([500, 500, 500], writesUsage: true, BundlesJson);

        var r = rig.Pool(impl);

        // Ending the run matters more than counting it, so a lost report is not a failure of the pool itself.
        Assert.True(r.Status == 0, r.Stderr);
        Assert.Equal(3, rig.Finished().Length);
        Assert.Contains("could not report r1 to Kit (500)", r.Stderr);
    }

    [Theory, MemberData(nameof(Impls))]
    public void A_claim_that_is_not_a_200_or_a_204_is_asked_for_again_after_a_pause(string impl)
    {
        using var rig = new Rig();
        rig.PoolStubs([200], writesUsage: false, nextFirst: [409, 502]);

        var r = rig.Pool(impl);

        Assert.True(r.Status == 0, r.Stderr);
        Assert.Contains("claim answered 409, retrying in 10s", r.Stderr);
        Assert.Contains("claim answered 502, retrying in 10s", r.Stderr);
        Assert.Equal(["POST /next", "POST /next", "POST /next", "POST /finished"], rig.Claimer!.Requests());
    }

    [Theory, MemberData(nameof(Impls))]
    public void Nothing_queued_is_asked_again_at_once_and_does_not_use_up_a_run(string impl)
    {
        using var rig = new Rig();
        rig.PoolStubs([200], writesUsage: false, nextFirst: [204, 204]);

        var r = rig.Pool(impl);

        Assert.True(r.Status == 0, r.Stderr);
        Assert.DoesNotContain("retrying", r.Stderr);
        Assert.Equal(["POST /next", "POST /next", "POST /next", "POST /finished"], rig.Claimer!.Requests());
    }

    /// <summary>
    /// The C# claimer listens with HttpListener, which answers 411 to a POST with no Content-Length, and curl sends none
    /// for a bare --request POST. Each pool must send a length on every request, so either claimer serves either pool
    /// (claude-code-bot#151, found porting the pool: the slice-1 claimer would have refused pool.sh outright).
    /// </summary>
    [Theory, MemberData(nameof(Impls))]
    public void Every_request_to_the_claimer_carries_a_length_so_the_csharp_claimer_accepts_it(string impl)
    {
        using var rig = new Rig();
        rig.PoolStubs([200], writesUsage: false, nextFirst: [204]);

        var r = rig.Pool(impl);

        Assert.True(r.Status == 0, r.Stderr);
        Assert.Equal(["POST /next", "POST /next", "POST /finished"], rig.Claimer!.Requests());
        Assert.Equal(0, rig.Claimer.Unlengthed);
    }

    [Theory, MemberData(nameof(Impls))]
    public void An_unreachable_claimer_is_the_same_as_any_other_refusal(string impl)
    {
        using var rig = new Rig();
        rig.PoolStubs([200], writesUsage: false);
        // A port nothing listens on: the connection is refused, which curl reports as 000.
        var refused = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        refused.Start();
        var port = ((IPEndPoint)refused.LocalEndpoint).Port;
        refused.Stop();

        var r = rig.PoolFor(impl, TimeSpan.FromSeconds(1.5), env => env["KIT_CLAIMER_URL"] = $"http://127.0.0.1:{port}");

        Assert.Contains("claim answered 000, retrying in 10s", r.Stderr);
        Assert.False(File.Exists(Path.Combine(rig.Rec, "kit-run.env")), "a pool that cannot reach its claimer has nothing to run");
    }

    [Theory, MemberData(nameof(Impls))]
    public void A_pool_told_to_do_no_runs_exits_at_once_without_asking_for_one(string impl)
    {
        using var rig = new Rig();
        rig.PoolStubs([200], writesUsage: false);

        var r = rig.Pool(impl, env => env["KIT_RUNS_PER_CONTAINER"] = "0");

        Assert.True(r.Status == 0, r.Stderr);
        Assert.Empty(rig.Claimer!.Requests());
    }

    [Theory, MemberData(nameof(Impls))]
    public void A_claim_that_cannot_be_read_is_retried_and_does_not_use_up_a_run(string impl)
    {
        using var rig = new Rig();
        rig.PoolStubs([200], writesUsage: false, claimJson: "this is not json");

        // The fake answers the unreadable claim for ever, so give the pool one second to ask twice and then end it.
        var r = rig.PoolFor(impl, TimeSpan.FromSeconds(2));

        Assert.Contains("could not read the claim, retrying in 10s", r.Stderr);
        Assert.False(File.Exists(Path.Combine(rig.Rec, "kit-run.env")), "no run may start from a claim nobody could read");
        Assert.Empty(rig.Finished());
    }

    [Theory, MemberData(nameof(Impls))]
    public void A_pool_with_no_Kit_url_or_a_runs_count_that_is_not_a_number_refuses_to_start(string impl)
    {
        using var rig = new Rig();
        rig.PoolStubs([200], writesUsage: false);

        var noUrl = rig.Pool(impl, env => env.Remove("KIT_URL"));
        var badCount = rig.Pool(impl, env => env["KIT_RUNS_PER_CONTAINER"] = "twenty");

        Assert.Equal(1, noUrl.Status);
        Assert.Contains("KIT_URL is required", noUrl.Stderr);
        Assert.Equal(64, badCount.Status);
        Assert.Contains("KIT_RUNS_PER_CONTAINER must be a whole number", badCount.Stderr);
        Assert.Empty(rig.Claimer!.Requests());
    }

    [Theory, MemberData(nameof(Impls))]
    public void The_scratch_disks_are_emptied_after_a_run_but_the_disks_themselves_stay(string impl)
    {
        using var rig = new Rig();
        rig.PoolStubs([200], writesUsage: false, leavesFiles: true);

        var r = rig.Pool(impl);

        Assert.True(r.Status == 0, r.Stderr);
        Assert.True(File.Exists(Path.Combine(rig.Rec, "kit-run.env")));
        Assert.True(Directory.Exists(rig.Work) && Directory.Exists(rig.Home));
        Assert.Empty(Directory.GetFileSystemEntries(rig.Work));
        Assert.Empty(Directory.GetFileSystemEntries(rig.Home));
    }

    [Theory, MemberData(nameof(Impls))]
    public void A_run_is_given_its_claim_the_usage_and_failure_files_and_runs_the_one_command(string impl)
    {
        using var rig = new Rig();
        rig.PoolStubs([200], writesUsage: false);

        var r = rig.Pool(impl);

        Assert.True(r.Status == 0, r.Stderr);
        var seen = rig.KitRunEnv();
        Assert.Equal("http://kit.test/kit", seen["KIT_URL"]);
        foreach (var name in new[] { "KIT_USAGE_FILE", "KIT_FAILURE_FILE", "KIT_BUNDLES_FILE", "KIT_COST_FILE" })
            Assert.True(seen[name].EndsWith(name switch { "KIT_USAGE_FILE" => "usage.json", "KIT_FAILURE_FILE" => "failure.txt", "KIT_BUNDLES_FILE" => "bundles.json", _ => "cost.json" }, StringComparison.Ordinal), name);
        Assert.Contains("kit-pool: running r1 on o/r", r.Stdout);
        Assert.Contains("kit-pool: r1 finished (exit 0)", r.Stdout);
    }

    [Theory, MemberData(nameof(Impls))]
    public void A_failure_reason_with_awkward_characters_reaches_Kit_as_the_runner_wrote_it(string impl)
    {
        using var rig = new Rig();
        rig.PoolStubs([200], writesUsage: false, runExit: 2, writesFailure: "café <b> & q exit 2");

        var r = rig.Pool(impl);

        Assert.True(r.Status == 0, r.Stderr);
        Assert.Equal(["{\"status\":\"failed\",\"failure\":\"café <b> & q exit 2\"}"], rig.Finished());
    }

    // ── entrypoint.sh: where a failed run stopped ─────────────────────────────────────────────

    [Fact]
    public void A_run_failing_at_the_clone_writes_only_the_step_and_the_exit_code()
    {
        using var rig = new Rig();
        rig.EntrypointStubs(Plain, claudeExit: 0);
        Executable(System.IO.Path.Combine(rig.Bin, "git"),
            "#!/bin/sh",
            "echo 'fatal: could not read from https://x-access-token:SECRET@github.com/o/r.git' >&2",
            "exit 128");
        var failure = Path.Combine(rig.Rec, "failure.txt");

        var r = rig.Entrypoint(new() { ["KIT_FAILURE_FILE"] = failure });

        Assert.Equal(128, r.Status);
        Assert.Equal("clone exit 128\n", File.ReadAllText(failure));
    }

    // ── entrypoint.sh: the credential helper ───────────────────────────────────────────────────

    [Fact]
    public void The_credential_helper_gives_git_the_token_from_the_answer_Kit_actually_serialises()
    {
        using var rig = new Rig();
        rig.EntrypointStubs(Plain, claudeExit: 0);
        // The grant exactly as the server writes it: through the engine's options, which indent (kit#714).
        var grant = new Balenthiran.Kit.Services.EngineJsonSerialiser()
            .Serialise(new Balenthiran.Kit.Services.GitHubTokenGrant("ghs_minted", DateTimeOffset.Parse("2026-11-06T18:00:00Z")));
        Assert.Contains("\"token\": \"ghs_minted\"", grant);
        File.WriteAllText(Path.Combine(rig.Rec, "grant.json"), grant);
        var cred = Path.Combine(rig.Rec, "cred.out");
        Executable(System.IO.Path.Combine(rig.Bin, "git"),
            "#!/bin/sh",
            "case \"$1\" in",
            "  clone) printf 'protocol=https\\nhost=github.com\\n\\n' | sh -c \"${GIT_CONFIG_VALUE_0#!} get\" > '" + cred + "' || exit 128",
            "         for a; do d=\"$a\"; done; mkdir -p \"$d\";;",
            "  rev-list) echo 0;;",
            "esac",
            "exit 0");
        Executable(System.IO.Path.Combine(rig.Bin, "curl"),
            "#!/bin/sh",
            "url=",
            "while [ $# -gt 0 ]; do",
            "  case \"$1\" in",
            "    --config) cat > '" + Path.Combine(rig.Rec, "curl.config") + "';;",
            "    --output|-o) echo 'the process' > \"$2\"; shift;;",
            "    *) url=\"$1\";;",
            "  esac",
            "  shift",
            "done",
            "case \"$url\" in */api/runs/github-token) cat '" + Path.Combine(rig.Rec, "grant.json") + "';; esac",
            "exit 0");

        var r = rig.Entrypoint(new());

        Assert.True(r.Status == 0, r.Stderr);
        Assert.Equal(["username=x-access-token", "password=ghs_minted"], File.ReadAllLines(cred));
        Assert.Contains("x-api-key: run-secret", File.ReadAllText(Path.Combine(rig.Rec, "curl.config")));
    }

    [Fact]
    public void The_credential_helper_gives_git_nothing_and_says_so_when_Kit_answers_without_a_token()
    {
        using var rig = new Rig();
        rig.EntrypointStubs(Plain, claudeExit: 0);
        var cred = Path.Combine(rig.Rec, "cred.out");
        Executable(System.IO.Path.Combine(rig.Bin, "git"),
            "#!/bin/sh",
            "case \"$1\" in",
            "  clone) printf 'protocol=https\\nhost=github.com\\n\\n' | sh -c \"${GIT_CONFIG_VALUE_0#!} get\" > '" + cred + "' || exit 128;;",
            "esac",
            "exit 0");
        Executable(System.IO.Path.Combine(rig.Bin, "curl"),
            "#!/bin/sh",
            "cat > /dev/null",
            "printf '{\\n  \"expiresAt\": \"x\"\\n}'",
            "exit 0");

        var r = rig.Entrypoint(new());

        Assert.Equal(128, r.Status);
        Assert.Equal("", File.ReadAllText(cred));
        Assert.Contains("kit-run: Kit's github-token answer held no token", r.Stderr);
    }

    [Fact]
    public void The_credential_helper_says_which_refusal_Kit_gave_when_it_will_not_mint()
    {
        using var rig = new Rig();
        rig.EntrypointStubs(Plain, claudeExit: 0);
        var cred = Path.Combine(rig.Rec, "cred.out");
        Executable(System.IO.Path.Combine(rig.Bin, "git"),
            "#!/bin/sh",
            "case \"$1\" in",
            "  clone) printf 'protocol=https\\nhost=github.com\\n\\n' | sh -c \"${GIT_CONFIG_VALUE_0#!} get\" > '" + cred + "' || exit 128;;",
            "esac",
            "exit 0");
        // What curl --fail-with-body does with a 403: the body on stdout, exit 22 (kit#714).
        Executable(System.IO.Path.Combine(rig.Bin, "curl"),
            "#!/bin/sh",
            "cat > /dev/null",
            "printf '{\\n  \"error\": \"repo-unknown\",\\n  \"reason\": \"Kit does not know which repo this run is for\"\\n}'",
            "echo 'curl: (22) The requested URL returned error: 403' >&2",
            "exit 22");

        var r = rig.Entrypoint(new());

        Assert.Equal(128, r.Status);
        Assert.Equal("", File.ReadAllText(cred));
        Assert.Contains("kit-run: Kit refused a GitHub token: repo-unknown (Kit does not know which repo this run is for)", r.Stderr);
    }

    [Fact]
    public void A_failing_agent_writes_the_claude_step()
    {
        using var rig = new Rig();
        rig.EntrypointStubs(Plain, claudeExit: 3);
        var failure = Path.Combine(rig.Rec, "failure.txt");

        rig.Entrypoint(new() { ["KIT_FAILURE_FILE"] = failure });

        Assert.Equal("claude exit 3\n", File.ReadAllText(failure));
    }

    // BEH-ORCH-21: a run that ended on the subscription's usage limit reports when it resets, and only that, so Kit
    // waits for it instead of counting the run failed. claude's final message, or its stderr, says so.
    private static string LimitFailure(string resultText, int claudeExit = 1, string? stderr = null)
    {
        using var rig = new Rig();
        rig.EntrypointStubs(System.Text.Json.JsonSerializer.Serialize(new { type = "result", is_error = true, result = resultText }), claudeExit);
        if (stderr is not null)
        {
            File.WriteAllText(Path.Combine(rig.Rec, "claude.err"), stderr);
            Executable(Path.Combine(rig.Bin, "claude"),
                "#!/bin/sh",
                "cat '" + Path.Combine(rig.Rec, "claude.json") + "'",
                "cat '" + Path.Combine(rig.Rec, "claude.err") + "' >&2",
                "exit " + claudeExit);
        }

        var failure = Path.Combine(rig.Rec, "failure.txt");
        rig.Entrypoint(new() { ["KIT_FAILURE_FILE"] = failure });
        return File.ReadAllText(failure);
    }

    private static DateTimeOffset ResetIn(string failure)
    {
        var m = System.Text.RegularExpressions.Regex.Match(failure, "^limit exit [0-9]+ resets ([0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}Z)\n$");
        Assert.True(m.Success, failure);
        return UsageLimit.ResetOf(failure.TrimEnd('\n')) ?? throw new Xunit.Sdk.XunitException($"Kit would not read {failure}");
    }

    [Fact]
    public void BEH_ORCH_21_The_classic_limit_message_reports_its_epoch_as_the_reset()
    {
        Assert.Equal("limit exit 1 resets 2026-11-24T19:46:40Z\n", LimitFailure("Claude AI usage limit reached|1795549600"));
    }

    [Fact]
    public void BEH_ORCH_21_A_limit_on_stderr_with_an_ISO_time_is_read_and_given_seconds()
    {
        Assert.Equal("limit exit 1 resets 2026-11-25T13:00:00Z\n", LimitFailure("", stderr: "API Error: usage limit; limit will reset at 2026-11-25T13:00Z\n"));
    }

    [Fact]
    public void BEH_ORCH_21_A_clock_alone_is_the_next_time_that_clock_comes_round()
    {
        var at = ResetIn(LimitFailure("You've hit your session limit · resets 1:50pm (UTC)"));
        Assert.Equal((13, 50), (at.UtcDateTime.Hour, at.UtcDateTime.Minute));
        Assert.InRange(at - DateTimeOffset.UtcNow, TimeSpan.FromMinutes(-3), TimeSpan.FromHours(24));
    }

    [Fact]
    public void BEH_ORCH_21_A_weekly_limit_with_a_date_resets_on_that_date_not_today()
    {
        var at = ResetIn(LimitFailure("You've hit your weekly limit · resets Aug 19, 1pm (UTC)"));
        Assert.Equal((8, 19, 13, 0), (at.UtcDateTime.Month, at.UtcDateTime.Day, at.UtcDateTime.Hour, at.UtcDateTime.Minute));
        Assert.True(at > DateTimeOffset.UtcNow.AddDays(-1));
    }

    [Fact]
    public void BEH_ORCH_21_A_limit_with_no_time_waits_half_an_hour()
    {
        var at = ResetIn(LimitFailure("You've hit your session limit"));
        Assert.InRange(at - DateTimeOffset.UtcNow, TimeSpan.FromMinutes(25), TimeSpan.FromMinutes(31));
    }

    [Fact]
    public void BEH_ORCH_21_An_error_result_that_exited_0_on_the_limit_reports_it_at_its_exit_code()
    {
        Assert.Equal("limit exit 3 resets 2026-11-24T19:46:40Z\n", LimitFailure("Claude AI usage limit reached|1795549600", claudeExit: 0));
    }

    [Fact]
    public void BEH_ORCH_21_A_run_that_worked_while_talking_about_the_usage_limit_writes_no_failure()
    {
        using var rig = new Rig();
        rig.EntrypointStubs("{\"type\":\"result\",\"subtype\":\"success\",\"is_error\":false,\"result\":\"Fixed limit_reset: usage limit reached|1795549600\"}", claudeExit: 0);
        var failure = Path.Combine(rig.Rec, "failure.txt");

        var r = rig.Entrypoint(new() { ["KIT_FAILURE_FILE"] = failure });

        Assert.True(r.Status == 0, r.Stderr);
        Assert.False(File.Exists(failure));
    }

    [Fact]
    public void BEH_ORCH_21_A_failure_that_is_not_the_limit_stays_the_claude_step()
    {
        Assert.Equal("claude exit 1\n", LimitFailure("Error: the build broke"));
    }

    // BEH-ORCH-1: no triage pushed a bundle after the 15-turn limit went live. Running out of turns can still exit 0.
    [Fact]
    public void BEH_ORCH_1_An_agent_that_ran_out_of_turns_but_exited_0_fails_the_run_at_the_turns_step()
    {
        using var rig = new Rig();
        rig.EntrypointStubs("{\"type\":\"result\",\"subtype\":\"error_max_turns\",\"is_error\":true,\"num_turns\":16}", claudeExit: 0);
        var failure = Path.Combine(rig.Rec, "failure.txt");

        var r = rig.Entrypoint(new() { ["KIT_FAILURE_FILE"] = failure, ["KIT_MAX_TURNS"] = "15" });

        Assert.Equal(3, r.Status);
        Assert.Equal("turns exit 3\n", File.ReadAllText(failure));
        Assert.Contains("claude ended with an error result (turns, max turns 15)", r.Stderr);
        Assert.DoesNotContain("pushed", r.Stdout);
    }

    [Fact]
    public void BEH_ORCH_1_Any_other_error_result_that_exited_0_fails_the_run_at_the_result_step()
    {
        using var rig = new Rig();
        rig.EntrypointStubs("{\"type\":\"result\",\"subtype\":\"error_during_execution\",\"is_error\":true}", claudeExit: 0);
        var failure = Path.Combine(rig.Rec, "failure.txt");

        var r = rig.Entrypoint(new() { ["KIT_FAILURE_FILE"] = failure });

        Assert.Equal(3, r.Status);
        Assert.Equal("result exit 3\n", File.ReadAllText(failure));
    }

    [Fact]
    public void BEH_ORCH_1_A_success_result_is_not_mistaken_for_an_error()
    {
        using var rig = new Rig();
        rig.EntrypointStubs("{\"type\":\"result\",\"subtype\":\"success\",\"is_error\":false,\"result\":\"done\"}", claudeExit: 0);
        var failure = Path.Combine(rig.Rec, "failure.txt");

        var r = rig.Entrypoint(new() { ["KIT_FAILURE_FILE"] = failure });

        Assert.True(r.Status == 0, r.Stderr);
        Assert.False(File.Exists(failure));
    }

    // BEH-ORCH-14: a build that hangs held its pod and its project with nothing to end it; the claimer's limit acts only
    // when the pod asks for the next run. The child sleep holds stderr open, so Run would wait it out if it survived.
    [Fact]
    public void BEH_ORCH_14_An_agent_that_outlives_the_limit_fails_the_run_at_the_time_step_and_its_children_end_with_it()
    {
        using var rig = new Rig();
        rig.EntrypointStubs(Plain, claudeExit: 0);
        Executable(Path.Combine(rig.Bin, "claude"), "#!/bin/sh", "sleep 20 &", "sleep 20");
        var failure = Path.Combine(rig.Rec, "failure.txt");
        var clock = Stopwatch.StartNew();

        var r = rig.Entrypoint(new() { ["KIT_FAILURE_FILE"] = failure, ["KIT_RUN_MAX_SECONDS"] = "1" });

        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(15), $"took {clock.Elapsed}");
        Assert.Equal(124, r.Status);
        Assert.Equal("time exit 124\n", File.ReadAllText(failure));
        Assert.Contains("claude ran out of time (1s)", r.Stderr);
        Assert.DoesNotContain("pushed", r.Stdout);
    }

    // BEH-ORCH-14: an agent that ignores SIGTERM is killed once the grace runs out; timeout then exits 137, not 124.
    [Fact]
    public void BEH_ORCH_14_An_agent_that_ignores_the_stop_signal_is_killed_and_still_fails_at_the_time_step()
    {
        using var rig = new Rig();
        rig.EntrypointStubs(Plain, claudeExit: 0);
        Executable(Path.Combine(rig.Bin, "claude"), "#!/bin/sh", "trap '' TERM", "sleep 20");
        var failure = Path.Combine(rig.Rec, "failure.txt");
        var clock = Stopwatch.StartNew();

        var r = rig.Entrypoint(new() { ["KIT_FAILURE_FILE"] = failure, ["KIT_RUN_MAX_SECONDS"] = "1", ["KIT_RUN_KILL_AFTER"] = "1" });

        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(15), $"took {clock.Elapsed}");
        Assert.Equal(124, r.Status);
        Assert.Equal("time exit 124\n", File.ReadAllText(failure));
    }

    // BEH-ORCH-14: a run that ended well can leave a server behind; nothing signals it then, so only the group kill ends it.
    // This is also the half that does not depend on how a coreutils version delivers timeout's SIGKILL.
    [Fact]
    public void BEH_ORCH_14_A_process_the_agent_left_running_is_killed_when_the_agent_ends()
    {
        using var rig = new Rig();
        rig.EntrypointStubs(Plain, claudeExit: 0);
        Executable(Path.Combine(rig.Bin, "claude"), "#!/bin/sh", "sleep 20 &", "echo '{\"result\":\"done\"}'");
        var clock = Stopwatch.StartNew();

        var r = rig.Entrypoint(new() { ["KIT_RUN_MAX_SECONDS"] = "60" });

        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(15), $"took {clock.Elapsed}");
        Assert.True(r.Status == 0, r.Stderr);
    }

    // BEH-ORCH-14: 137 is what a kill from elsewhere (out of memory) looks like too; inside the limit it is the agent failing.
    [Fact]
    public void BEH_ORCH_14_An_agent_killed_inside_the_limit_is_a_claude_failure_not_a_timeout()
    {
        using var rig = new Rig();
        rig.EntrypointStubs(Plain, claudeExit: 137);
        var failure = Path.Combine(rig.Rec, "failure.txt");

        var r = rig.Entrypoint(new() { ["KIT_FAILURE_FILE"] = failure });

        Assert.Equal(137, r.Status);
        Assert.Equal("claude exit 137\n", File.ReadAllText(failure));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("00")] // timeout 0 is no limit at all
    [InlineData("-5")]
    [InlineData("1.5")]
    [InlineData("soon")]
    public void BEH_ORCH_14_A_limit_that_is_not_a_whole_number_of_seconds_refuses_the_run_before_the_agent_starts(string limit)
    {
        using var rig = new Rig();
        rig.EntrypointStubs(Plain, claudeExit: 0);

        var r = rig.Entrypoint(new() { ["KIT_RUN_MAX_SECONDS"] = limit });

        Assert.Equal(64, r.Status);
        Assert.Contains("KIT_RUN_MAX_SECONDS must be a whole number", r.Stderr);
        Assert.False(File.Exists(Path.Combine(rig.Rec, "claude.env")));
    }

    [Fact]
    public void A_missing_env_var_writes_the_setup_step_and_a_success_writes_nothing()
    {
        using var rig = new Rig();
        rig.EntrypointStubs(Plain, claudeExit: 0);
        var failure = Path.Combine(rig.Rec, "failure.txt");

        var bad = rig.Entrypoint(new() { ["KIT_FAILURE_FILE"] = failure, ["KIT_REPO"] = "norepo" });
        Assert.Equal(64, bad.Status);
        Assert.Equal("setup exit 64\n", File.ReadAllText(failure));

        File.Delete(failure);
        var ok = rig.Entrypoint(new() { ["KIT_FAILURE_FILE"] = failure });
        Assert.True(ok.Status == 0, ok.Stderr);
        Assert.False(File.Exists(failure));
    }

    private const string UsageJson = "{\"input_tokens\":1,\"output_tokens\":2,\"cache_creation_input_tokens\":3,\"cache_read_input_tokens\":4}";
    private const string BundlesJson = "[{\"slug\":\"a\",\"text\":\"hi\"},{\"slug\":\"b\",\"text\":null}]";

    // ── BEH-COST-1: the cost a run reports ───────────────────────────────────────────────────

    [Fact]
    public void BEH_COST_1_the_run_writes_the_dollar_cost_its_own_result_reports_and_not_what_is_under_home()
    {
        using var rig = new Rig();
        // The result's total_cost_usd is the cost; a session record under HOME claims a different one, and is not read.
        rig.EntrypointStubs("{\"type\":\"result\",\"result\":\"done\",\"total_cost_usd\":0.42,\"usage\":" + UsageJson + "}", claudeExit: 0);
        var projects = Path.Combine(rig.Home, ".claude", "projects", "p");
        Directory.CreateDirectory(projects);
        File.WriteAllText(Path.Combine(projects, "s.jsonl"), "{\"costUSD\":9.99}\n");
        var cost = Path.Combine(rig.Rec, "cost.json");

        var r = rig.Entrypoint(new() { ["KIT_COST_FILE"] = cost });

        Assert.True(r.Status == 0, r.Stderr);
        Assert.Equal("0.42", File.ReadAllText(cost));
    }

    [Fact]
    public void BEH_COST_1_a_result_with_no_reported_cost_writes_no_cost_file()
    {
        using var rig = new Rig();
        rig.EntrypointStubs(Plain, claudeExit: 0);
        var cost = Path.Combine(rig.Rec, "cost.json");

        var r = rig.Entrypoint(new() { ["KIT_COST_FILE"] = cost });

        Assert.True(r.Status == 0, r.Stderr);
        Assert.False(File.Exists(cost));
    }

    [Theory, MemberData(nameof(Impls))]
    public void BEH_COST_1_the_pool_reports_the_run_cost_with_its_usage_and_bundles(string impl)
    {
        using var rig = new Rig();
        rig.PoolStubs([200], writesUsage: true, writesCost: "0.42");

        var r = rig.Pool(impl);

        Assert.True(r.Status == 0, r.Stderr);
        Assert.Equal(["{\"status\":\"finished\",\"usage\":" + UsageJson + ",\"costUsd\":0.42}"], rig.Finished());
    }

    [Theory, MemberData(nameof(Impls))]
    public void A_run_with_usage_and_bundles_sends_one_report_carrying_both(string impl)
    {
        using var rig = new Rig();
        rig.PoolStubs([200], writesUsage: true, BundlesJson);

        var r = rig.Pool(impl);

        Assert.True(r.Status == 0, r.Stderr);
        Assert.Equal(["{\"status\":\"finished\",\"usage\":" + UsageJson + ",\"bundles\":" + BundlesJson + "}"], rig.Finished());
    }

    [Theory, MemberData(nameof(Impls))]
    public void A_refused_report_is_sent_again_without_usage_but_with_bundles_and_then_with_the_status_alone(string impl)
    {
        using var rig = new Rig();
        rig.PoolStubs([400, 400, 200], writesUsage: true, BundlesJson);

        var r = rig.Pool(impl);

        Assert.True(r.Status == 0, r.Stderr);
        Assert.Equal(
        [
            "{\"status\":\"finished\",\"usage\":" + UsageJson + ",\"bundles\":" + BundlesJson + "}",
            "{\"status\":\"finished\",\"bundles\":" + BundlesJson + "}",
            "{\"status\":\"finished\"}",
        ], rig.Finished());
    }

    [Theory, MemberData(nameof(Impls))]
    public void Bundles_without_usage_refused_once_are_followed_by_the_status_alone_not_by_the_same_body_twice(string impl)
    {
        // body.2 would equal body.1 (there is no usage to drop), so it is skipped.
        using var rig = new Rig();
        rig.PoolStubs([400, 200], writesUsage: false, BundlesJson);

        var r = rig.Pool(impl);

        Assert.True(r.Status == 0, r.Stderr);
        Assert.Equal(["{\"status\":\"finished\",\"bundles\":" + BundlesJson + "}", "{\"status\":\"finished\"}"], rig.Finished());
    }

    // ── entrypoint.sh: the bundles a triage pushed (BEH-ORCH-3) ──────────────────────────────

    private static string Bundles_(Rig rig, string[] setup, out Ran ran)
    {
        rig.BundleStubs(setup);
        var file = Path.Combine(rig.Rec, "bundles.json");
        ran = rig.Entrypoint(new() { ["KIT_BUNDLES_FILE"] = file });
        return file;
    }

    [Fact]
    public void Pushed_work_branches_are_sent_with_the_exact_text_of_their_bundle_files()
    {
        using var rig = new Rig();
        var file = Bundles_(rig, ["mk alpha 'first text'", "mk beta \"$(printf 'two\\nlines')\""], out var r);

        Assert.True(r.Status == 0, r.Stderr);
        Assert.Equal([("alpha", "first text"), ("beta", "two\nlines")], rig.Bundles(file));
    }

    [Fact]
    public void A_branch_whose_tip_differs_from_origin_or_that_was_never_pushed_is_left_out()
    {
        using var rig = new Rig();
        var file = Bundles_(rig,
        [
            "mk good 'kept'",
            "mk moved 'pushed then moved'",
            "git checkout -q kit/work/moved",
            "git -c user.name=t -c user.email=t@t commit -q --allow-empty -m local-only",
            "git checkout -q kit/run-r1",
            "mk unpushed 'never pushed' no",
        ], out var r);

        Assert.True(r.Status == 0, r.Stderr);
        Assert.Equal([("good", "kept")], rig.Bundles(file));
    }

    [Fact]
    public void A_pushed_branch_with_no_bundle_file_has_empty_text()
    {
        using var rig = new Rig();
        var file = Bundles_(rig, ["mk bare ''"], out var r);

        Assert.True(r.Status == 0, r.Stderr);
        Assert.Equal([("bare", "")], rig.Bundles(file));
    }

    [Fact]
    public void A_bundle_over_16000_bytes_is_withheld_as_null()
    {
        using var rig = new Rig();
        var file = Bundles_(rig, ["mk big \"$(head -c 17000 /dev/zero | tr '\\0' a)\"", "mk small ok"], out var r);

        Assert.True(r.Status == 0, r.Stderr);
        Assert.Equal([("big", (string?)null), ("small", "ok")], rig.Bundles(file));
    }

    [Fact]
    public void A_12000_byte_bundle_is_sent_whole()
    {
        // claude-code-bot#152: the backlog bundle reached 11.7KB and was withheld under the old 8000 cap.
        using var rig = new Rig();
        var file = Bundles_(rig, ["mk backlog \"$(head -c 12000 /dev/zero | tr '\\0' a)\""], out var r);

        Assert.True(r.Status == 0, r.Stderr);
        var got = Assert.Single(rig.Bundles(file));
        Assert.Equal(12000, got.Text?.Length);
    }

    [Fact]
    public void Bundles_past_48000_bytes_in_total_have_the_later_ones_withheld()
    {
        using var rig = new Rig();
        // Each is ~7930 bytes as sent, under the 16000 each-limit; six fit in 48000, the seventh does not.
        var setup = Enumerable.Range(1, 7).Select(i => $"mk b{i} \"$(head -c 7900 /dev/zero | tr '\\0' a)\"").ToArray();
        var file = Bundles_(rig, setup, out var r);

        Assert.True(r.Status == 0, r.Stderr);
        var got = rig.Bundles(file);
        Assert.Equal(7, got.Count);
        Assert.All(got.Take(6), b => Assert.NotNull(b.Text));
        Assert.Null(got[6].Text);
    }

    [Fact]
    public void A_branch_with_an_invalid_slug_is_left_out()
    {
        using var rig = new Rig();
        var file = Bundles_(rig, ["mk Bad_Slug nope", "mk fine-slug yes"], out var r);

        Assert.True(r.Status == 0, r.Stderr);
        Assert.Equal([("fine-slug", "yes")], rig.Bundles(file));
    }

    [Fact]
    public void With_no_bundles_file_named_nothing_is_written()
    {
        using var rig = new Rig();
        rig.BundleStubs("mk alpha 'x'");

        var r = rig.Entrypoint(new());

        Assert.True(r.Status == 0, r.Stderr);
        Assert.Empty(Directory.GetFiles(rig.Rec, "bundles*"));
    }

    // ── entrypoint.sh: a test run's verdict is checked by the runner (BEH-ORCH-12) ────────────

    private sealed record Tested(Ran Ran, string Sha, string Failure, string Pushed, bool BundlesWritten);

    // Real git and a real origin (as BundleStubs); the stub claude prints message(sha) as its final message, then runs `leave`
    // (shell, inside the clone) as the agent's leftovers. The task names the sha unless task says otherwise.
    private static Tested TestRun_(Rig rig, string? stage, Func<string, string> message, string leave = "true", Func<string, string>? task = null)
    {
        rig.BundleStubs();
        var origin = System.IO.Path.Combine(rig.Root, "origin.git");
        var env = new Dictionary<string, string> { ["PATH"] = rig.Bin + ":" + Environment.GetEnvironmentVariable("PATH"), ["HOME"] = rig.Home };
        var sha = Run("git", ["--git-dir", origin, "rev-parse", "main"], env).Stdout.Trim();
        File.WriteAllText(System.IO.Path.Combine(rig.Rec, "claude.json"), JsonSerializer.Serialize(new { result = message(sha) }));
        Executable(System.IO.Path.Combine(rig.Bin, "claude"), "#!/bin/sh", "cat '" + System.IO.Path.Combine(rig.Rec, "claude.json") + "'", leave);
        var failure = System.IO.Path.Combine(rig.Rec, "failure.txt");
        var bundles = System.IO.Path.Combine(rig.Rec, "bundles.json");
        var extra = new Dictionary<string, string> { ["KIT_TASK"] = task?.Invoke(sha) ?? $"run the tests at {sha}", ["KIT_FAILURE_FILE"] = failure, ["KIT_BUNDLES_FILE"] = bundles };
        if (stage is not null) extra["KIT_STAGE"] = stage;
        var ran = rig.Entrypoint(extra);
        var pushed = Run("git", ["--git-dir", origin, "for-each-ref", "refs/heads/kit/run-r1"], env).Stdout.Trim();
        return new Tested(ran, sha, File.Exists(failure) ? File.ReadAllText(failure) : "", pushed, File.Exists(bundles));
    }

    private static string Pass(string sha) => $"Ran everything.\nKIT-TEST: PASS {sha}\n";

    [Fact]
    public void BEH_ORCH_12_a_test_run_with_the_pass_line_at_the_named_commit_succeeds_and_pushes_nothing_even_from_a_dirty_tree()
    {
        using var rig = new Rig();

        var t = TestRun_(rig, "test", Pass, "echo left > dirty.txt");

        Assert.True(t.Ran.Status == 0, t.Ran.Stderr);
        Assert.Equal("", t.Pushed);
        Assert.False(t.BundlesWritten, "a test run reports no bundles");
        Assert.Equal("", t.Failure);
    }

    [Fact]
    public void BEH_ORCH_12_a_test_run_whose_agent_said_FAIL_or_failures_in_prose_fails_at_the_verdict_step()
    {
        foreach (var message in new Func<string, string>[] { _ => "3 tests failed.\nKIT-TEST: FAIL\n", _ => "Ran the suite: 3 failures, sorry.\n" })
        {
            using var rig = new Rig();

            var t = TestRun_(rig, "test", message);

            Assert.Equal(1, t.Ran.Status);
            Assert.Equal("verdict exit 1\n", t.Failure);
            Assert.Equal("", t.Pushed);
        }
    }

    [Fact]
    public void BEH_ORCH_12_a_pass_line_that_is_not_the_last_or_not_exact_fails()
    {
        foreach (var message in new Func<string, string>[]
        {
            sha => $"KIT-TEST: PASS {sha}\nactually, one test failed.\n",
            sha => $"KIT-TEST: PASS {sha} \n",
            sha => $"kit-test: pass {sha}\n",
            sha => $"KIT-TEST: PASS {sha[..39]}\n",
            sha => $"KIT-TEST: PASS {sha.ToUpperInvariant()}\n",
        })
        {
            using var rig = new Rig();

            var t = TestRun_(rig, "test", message);

            Assert.Equal(1, t.Ran.Status);
            Assert.Equal("verdict exit 1\n", t.Failure);
        }
    }

    [Fact]
    public void BEH_ORCH_12_a_pass_for_a_commit_the_task_did_not_name_fails()
    {
        using var rig = new Rig();

        // HEAD is that commit, but the agent was asked about another one.
        var t = TestRun_(rig, "test", Pass, task: _ => "run the tests at " + new string('a', 40));

        Assert.Equal(1, t.Ran.Status);
        Assert.Equal("verdict exit 1\n", t.Failure);
    }

    [Fact]
    public void BEH_ORCH_12_a_pass_while_the_working_directory_is_at_another_commit_fails_and_pushes_nothing()
    {
        using var rig = new Rig();

        var t = TestRun_(rig, "test", Pass, "git -c user.name=t -c user.email=t@t commit -q --allow-empty -m moved");

        Assert.Equal(1, t.Ran.Status);
        Assert.Equal("verdict exit 1\n", t.Failure);
        Assert.Equal("", t.Pushed);
    }

    [Fact]
    public void BEH_ORCH_12_a_test_run_with_no_result_text_fails()
    {
        using var rig = new Rig();

        var t = TestRun_(rig, "test", _ => "");

        Assert.Equal(1, t.Ran.Status);
        Assert.Equal("verdict exit 1\n", t.Failure);
    }

    [Fact]
    public void BEH_ORCH_12_a_run_of_another_stage_or_none_is_unchanged_and_still_pushes_what_it_left()
    {
        foreach (var stage in new string?[] { "build", null })
        {
            using var rig = new Rig();

            var t = TestRun_(rig, stage, Pass, "echo left > dirty.txt");

            Assert.True(t.Ran.Status == 0, t.Ran.Stderr);
            Assert.Contains("refs/heads/kit/run-r1", t.Pushed);
            Assert.True(t.BundlesWritten);
        }
    }

    [Theory]
    [InlineData("bash", "test")]
    [InlineData("bash", null)]
    [InlineData("csharp", "test")]
    [InlineData("csharp", null)]
    public void BEH_ORCH_12_The_pool_gives_a_run_its_stage_only_when_the_claim_has_one(string impl, string? stage)
    {
        using var rig = new Rig();
        var claim = new PoolClaim("r1", "tok", "o/r", "t", "", "sonnet", null, stage);
        rig.PoolStubs([200], writesUsage: false, claimJson: JsonSerializer.Serialize(claim, new EngineJsonSerialiser().Options));

        var r = rig.Pool(impl);

        Assert.True(r.Status == 0, r.Stderr);
        var seen = rig.KitRunEnv();
        if (stage is null)
        {
            Assert.False(seen.ContainsKey("KIT_STAGE"), "a run started by hand must not be given an empty stage");
        }
        else
        {
            Assert.Equal(stage, seen["KIT_STAGE"]);
        }
    }

    // ── entrypoint.sh: a project's own suite, run with no model (BEH-ORCH-18 slice 2) ─────────

    private sealed record Suite(Ran Ran, string Sha, string Failure, string Pushed, bool ClaudeRan, string Env);

    // Real git and a real origin (as BundleStubs). The command runs inside the clone; claude, if it is ever started, leaves a mark.
    // sha and branch default to origin's main head and "main"; KIT_TEST_COMMAND is the command.
    private static Suite SuiteRun_(Rig rig, string command, Func<string, string>? sha = null, string branch = "main", string? stage = "test", Dictionary<string, string>? more = null)
    {
        rig.BundleStubs();
        var origin = System.IO.Path.Combine(rig.Root, "origin.git");
        var env = new Dictionary<string, string> { ["PATH"] = rig.Bin + ":" + Environment.GetEnvironmentVariable("PATH"), ["HOME"] = rig.Home };
        var head = Run("git", ["--git-dir", origin, "rev-parse", "main"], env).Stdout.Trim();
        var mark = System.IO.Path.Combine(rig.Rec, "claude.ran");
        File.WriteAllText(System.IO.Path.Combine(rig.Rec, "claude.json"), JsonSerializer.Serialize(new { result = $"KIT-TEST: PASS {head}" }));
        Executable(System.IO.Path.Combine(rig.Bin, "claude"), "#!/bin/sh", "touch '" + mark + "'", "cat '" + System.IO.Path.Combine(rig.Rec, "claude.json") + "'");
        var failure = System.IO.Path.Combine(rig.Rec, "failure.txt");
        var seen = System.IO.Path.Combine(rig.Rec, "suite.env");
        var extra = new Dictionary<string, string>
        {
            ["KIT_TASK"] = $"run the tests at {head}",
            ["KIT_FAILURE_FILE"] = failure,
            ["KIT_TEST_COMMAND"] = command.Replace("$SEEN", "'" + seen + "'"),
            ["KIT_TEST_BRANCH"] = branch,
            ["KIT_TEST_SHA"] = sha?.Invoke(head) ?? head,
            ["GITHUB_TOKEN"] = "gh-secret",
            ["CLAUDE_CODE_OAUTH_TOKEN"] = "oauth-secret",
        };
        if (stage is not null) extra["KIT_STAGE"] = stage;
        foreach (var (k, v) in more ?? []) extra[k] = v;
        var ran = rig.Entrypoint(extra);
        var pushed = Run("git", ["--git-dir", origin, "for-each-ref", "refs/heads/kit/run-r1"], env).Stdout.Trim();
        return new Suite(ran, head, File.Exists(failure) ? File.ReadAllText(failure) : "", pushed, File.Exists(mark), File.Exists(seen) ? File.ReadAllText(seen) : "");
    }

    [Fact]
    public void BEH_ORCH_18_a_test_run_with_a_command_runs_it_at_the_commit_with_no_model_and_passes_on_exit_0_pushing_nothing()
    {
        using var rig = new Rig();

        var s = SuiteRun_(rig, "git rev-parse HEAD > $SEEN && test -f README && echo left > dirty.txt");

        Assert.True(s.Ran.Status == 0, s.Ran.Stderr);
        Assert.False(s.ClaudeRan, "a run with the project's own command must not start the model");
        Assert.Equal(s.Sha, s.Env.Trim());
        Assert.Equal("", s.Failure);
        Assert.Equal("", s.Pushed);
    }

    [Fact]
    public void BEH_ORCH_18_a_command_that_fails_fails_the_run_at_the_verdict_step_like_a_red_agent_verdict()
    {
        using var rig = new Rig();

        var s = SuiteRun_(rig, "exit 3");

        Assert.Equal(1, s.Ran.Status);
        Assert.Equal("verdict exit 1\n", s.Failure);
        Assert.False(s.ClaudeRan);
        Assert.Equal("", s.Pushed);
    }

    [Fact]
    public void BEH_ORCH_18_a_command_killed_by_a_signal_is_not_a_red_verdict()
    {
        using var rig = new Rig();

        var s = SuiteRun_(rig, "kill -9 $$");

        Assert.Equal(137, s.Ran.Status);
        Assert.Equal("suite exit 137\n", s.Failure);
    }

    [Theory]
    [InlineData(255)]
    [InlineData(130)]
    public void BEH_ORCH_18_a_suite_that_exits_high_on_its_own_is_a_red_verdict_not_a_kill(int code)
    {
        using var rig = new Rig();

        var s = SuiteRun_(rig, "exit " + code);

        Assert.Equal(1, s.Ran.Status);
        Assert.Equal("verdict exit 1\n", s.Failure);
    }

    [Fact]
    public void BEH_ORCH_18_a_command_that_outlives_the_limit_fails_at_the_time_step()
    {
        using var rig = new Rig();

        var s = SuiteRun_(rig, "sleep 30", more: new() { ["KIT_RUN_MAX_SECONDS"] = "1", ["KIT_RUN_KILL_AFTER"] = "1" });

        Assert.Equal(124, s.Ran.Status);
        Assert.Equal("time exit 124\n", s.Failure);
    }

    [Fact]
    public void BEH_ORCH_18_the_command_is_given_no_token_and_no_git_credential_helper()
    {
        using var rig = new Rig();

        var s = SuiteRun_(rig, "env > $SEEN");

        Assert.True(s.Ran.Status == 0, s.Ran.Stderr);
        foreach (var name in new[] { "KIT_RUN_TOKEN", "GITHUB_TOKEN", "CLAUDE_CODE_OAUTH_TOKEN", "ANTHROPIC_API_KEY", "ANTHROPIC_BASE_URL", "GIT_CONFIG_COUNT", "GIT_CONFIG_VALUE_0" })
        {
            Assert.DoesNotContain("\n" + name + "=", "\n" + s.Env);
        }

        foreach (var secret in new[] { "run-secret", "gh-secret", "oauth-secret" })
        {
            Assert.DoesNotContain(secret, s.Env);
        }

        Assert.Contains("\nKIT_RUN_ID=r1", "\n" + s.Env);
    }

    [Fact]
    public void BEH_ORCH_18_a_commit_that_is_not_a_full_lowercase_hash_or_a_bad_branch_refuses_the_run_before_the_command()
    {
        foreach (var (sha, branch) in new (Func<string, string>, string)[]
        {
            (h => h[..39], "main"),
            (h => h.ToUpperInvariant(), "main"),
            (h => h[..39] + "g", "main"),
            (_ => "", "main"),
            (h => h, "bad..branch"),
            (h => h, "-x"),
        })
        {
            using var rig = new Rig();

            var s = SuiteRun_(rig, "touch $SEEN", sha, branch);

            Assert.Equal(64, s.Ran.Status);
            Assert.Equal("fetch exit 64\n", s.Failure);
            Assert.Equal("", s.Env);
            Assert.False(s.ClaudeRan);
        }
    }

    [Fact]
    public void BEH_ORCH_18_a_commit_the_branch_does_not_have_fails_the_run_at_the_fetch_step_not_as_a_red_verdict()
    {
        using var rig = new Rig();

        var s = SuiteRun_(rig, "touch $SEEN", _ => new string('a', 40));

        Assert.NotEqual(0, s.Ran.Status);
        Assert.StartsWith("fetch exit ", s.Failure);
        Assert.Equal("", s.Env);
    }

    [Fact]
    public void BEH_ORCH_18_a_command_on_a_run_of_another_stage_is_ignored_and_the_agent_works_as_before()
    {
        using var rig = new Rig();

        var s = SuiteRun_(rig, "touch $SEEN", stage: "build");

        Assert.True(s.Ran.Status == 0, s.Ran.Stderr);
        Assert.True(s.ClaudeRan);
        Assert.Equal("", s.Env);
    }

    [Theory]
    [InlineData("bash", true)]
    [InlineData("bash", false)]
    [InlineData("csharp", true)]
    [InlineData("csharp", false)]
    public void BEH_ORCH_18_The_pool_gives_a_run_the_claims_test_command_branch_and_commit_only_when_it_has_them(string impl, bool has)
    {
        using var rig = new Rig();
        var sha = new string('c', 40);
        var claim = has
            ? new PoolClaim("r1", "tok", "o/r", "t", "", "sonnet", null, "test", null, "./ci.sh \"a b\" && echo $X", "kit/train/dev", sha)
            : new PoolClaim("r1", "tok", "o/r", "t", "", "sonnet", null, "test");
        rig.PoolStubs([200], writesUsage: false, claimJson: JsonSerializer.Serialize(claim, new EngineJsonSerialiser().Options));

        var r = rig.Pool(impl);

        Assert.True(r.Status == 0, r.Stderr);
        var seen = rig.KitRunEnv();
        if (has)
        {
            // The stub claimer hands the JSON over inside single quotes, so the command here has none; quoting and $ still survive.
            Assert.Equal(("./ci.sh \"a b\" && echo $X", "kit/train/dev", sha), (seen["KIT_TEST_COMMAND"], seen["KIT_TEST_BRANCH"], seen["KIT_TEST_SHA"]));
        }
        else
        {
            Assert.False(seen.ContainsKey("KIT_TEST_COMMAND"), "a run with no command must not be given an empty one");
            Assert.False(seen.ContainsKey("KIT_TEST_SHA"));
        }
    }

    // ── the rig ──────────────────────────────────────────────────────────────────────────────

    private sealed record Ran(int Status, string Stdout, string Stderr);

    /// <summary>A temp tree: stubs on PATH, scratch dirs the scripts may delete from, and a place stubs record to.</summary>
    private sealed class Rig : IDisposable
    {
        public string Root { get; } = Directory.CreateTempSubdirectory("kit-runner-").FullName;
        public string Bin => Path.Combine(Root, "bin");
        public string Work => Path.Combine(Root, "work");
        public string Home => Path.Combine(Root, "home");
        public string Rec => Path.Combine(Root, "rec");

        public Rig()
        {
            foreach (var d in new[] { Bin, Work, Home, Rec }) Directory.CreateDirectory(d);
        }

        public void Dispose()
        {
            Claimer?.Dispose();
            Directory.Delete(Root, recursive: true);
        }

        private string Path_ => Bin + ":" + Environment.GetEnvironmentVariable("PATH");

        public void EntrypointStubs(string claudeJson, int claudeExit)
        {
            File.WriteAllText(System.IO.Path.Combine(Rec, "claude.json"), claudeJson);
            Executable(System.IO.Path.Combine(Bin, "claude"),
                "#!/bin/sh",
                "env > '" + System.IO.Path.Combine(Rec, "claude.env") + "'",
                "cat '" + System.IO.Path.Combine(Rec, "claude.json") + "'",
                "exit " + claudeExit);
            Executable(System.IO.Path.Combine(Bin, "git"),
                "#!/bin/sh",
                "case \"$1\" in",
                "  clone) for a; do d=\"$a\"; done; mkdir -p \"$d\";;",
                "  rev-list) echo 0;;",
                "  status) ;;",
                "esac",
                "exit 0");
            Executable(System.IO.Path.Combine(Bin, "curl"),
                "#!/bin/sh",
                "while [ $# -gt 0 ]; do",
                "  case \"$1\" in --output|-o) echo 'the process' > \"$2\"; shift;; esac",
                "  shift",
                "done",
                "exit 0");
        }

        public Ran Entrypoint(Dictionary<string, string> extra)
        {
            var env = new Dictionary<string, string>
            {
                ["PATH"] = Path_,
                ["HOME"] = Home,
                // The run moves HOME onto its scratch disk, so the fixture's stand-in for GitHub (a url.insteadOf in
                // the rig's .gitconfig, see BundleStubs) is named directly: production's home holds no git config.
                ["GIT_CONFIG_GLOBAL"] = System.IO.Path.Combine(Home, ".gitconfig"),
                ["KIT_WORK_DIR"] = Work,
                ["KIT_RUN_ID"] = "r1",
                ["KIT_URL"] = "http://kit.test/kit",
                ["KIT_RUN_TOKEN"] = "run-secret",
                ["KIT_REPO"] = "o/r",
                ["KIT_TASK"] = "do a thing",
            };
            foreach (var (k, v) in extra) env[k] = v;
            return Run("bash", [System.IO.Path.Combine(RepoLayout.Root, "runner", "entrypoint.sh")], env);
        }

        /// <summary>
        /// <paramref name="answers"/> is what Kit says to the 1st, 2nd, ... finished report (the last repeats).
        /// The body is read from the <c>@file</c> given to <c>--data-binary</c>, as curl would send it.
        /// </summary>
        public void PoolStubs(int[] answers, bool writesUsage, string? bundlesJson = null, int runExit = 0, string? writesFailure = null, string? claimJson = null, string? writesCost = null, int[]? nextFirst = null, bool leavesFiles = false)
        {
            Executable(System.IO.Path.Combine(Bin, "kit-run"),
                "#!/bin/sh",
                "env > '" + System.IO.Path.Combine(Rec, "kit-run.env") + "'",
                leavesFiles
                    ? "mkdir -p \"$KIT_WORK_DIR/deep/er\" \"$KIT_HOME_DIR/.cache\"; echo x > \"$KIT_WORK_DIR/a.txt\"; echo x > \"$KIT_WORK_DIR/deep/er/b.txt\"; echo x > \"$KIT_HOME_DIR/.cache/c\"; echo x > \"$KIT_HOME_DIR/.hidden\""
                    : "true",
                writesUsage
                    ? "printf '%s' '{\"input_tokens\":1,\"output_tokens\":2,\"cache_creation_input_tokens\":3,\"cache_read_input_tokens\":4}' > \"$KIT_USAGE_FILE\""
                    : "true",
                writesCost is null ? "true" : "printf '%s' '" + writesCost + "' > \"$KIT_COST_FILE\"",
                bundlesJson is null ? "true" : "printf '%s' '" + bundlesJson + "' > \"$KIT_BUNDLES_FILE\"",
                writesFailure is null ? "true" : "printf '%s\\n' '" + writesFailure + "' > \"$KIT_FAILURE_FILE\"",
                "exit " + runExit);
            // The claimer sidecar is a real HTTP listener, not a curl stub: the C# pool (BEH-ORCH-7) does not shell out
            // to curl, so the only thing both programs can be held to is what arrives over the wire.
            Claimer = new FakeClaimer(nextFirst ?? [], claimJson ?? "{\"id\":\"r1\",\"token\":\"tok\",\"repo\":\"o/r\",\"task\":\"t\",\"baseBranch\":\"\",\"model\":\"sonnet\"}", answers);
        }

        /// <summary>The claimer the pool talks to; made by <see cref="PoolStubs"/>.</summary>
        public FakeClaimer? Claimer { get; private set; }

        /// <summary>
        /// A claude stub that, from inside the clone, runs <paramref name="setup"/> (shell) to leave work branches
        /// behind; origin is a REAL bare repo that "https://github.com/o/r.git" is rewritten to, and git is real.
        /// </summary>
        public void BundleStubs(params string[] setup)
        {
            var origin = System.IO.Path.Combine(Root, "origin.git");
            var seed = System.IO.Path.Combine(Root, "seed");
            var id = "-c user.name=t -c user.email=t@t";
            var seeded = Run("sh", ["-c", string.Join(" && ",
                $"git init -q --bare -b main '{origin}'",
                $"git init -q -b main '{seed}'",
                $"cd '{seed}'",
                "echo hi > README",
                "git add -A",
                $"git {id} commit -q -m seed",
                $"git push -q '{origin}' main")], new() { ["PATH"] = Path_, ["HOME"] = Home });
            Assert.True(seeded.Status == 0, "fixture: " + seeded.Stderr);
            File.WriteAllText(System.IO.Path.Combine(Home, ".gitconfig"),
                $"[url \"file://{origin}\"]\n\tinsteadOf = https://github.com/o/r.git\n");
            File.WriteAllLines(System.IO.Path.Combine(Rec, "setup.sh"), [
                "set -e",
                "mk() { # slug, text (empty = no bundle file), push yes/no",
                "  git checkout -q -b \"kit/work/$1\" kit/run-r1",
                "  if [ -n \"$2\" ]; then mkdir -p .kit/bundles; printf %s \"$2\" > \".kit/bundles/$1.md\"; git add -A; fi",
                $"  git {id} commit -q --allow-empty -m \"$1\"",
                "  [ \"$3\" = no ] || git push -q origin \"kit/work/$1\"",
                "  git checkout -q kit/run-r1",
                "}",
                .. setup]);
            Executable(System.IO.Path.Combine(Bin, "claude"),
                "#!/bin/sh",
                "echo '{\"result\":\"done\"}'",
                "sh '" + System.IO.Path.Combine(Rec, "setup.sh") + "' >&2");
            Executable(System.IO.Path.Combine(Bin, "curl"),
                "#!/bin/sh",
                "while [ $# -gt 0 ]; do",
                "  case \"$1\" in --output|-o) echo 'the process' > \"$2\"; shift;; esac",
                "  shift",
                "done",
                "exit 0");
        }

        /// <summary>The (slug, text) pairs the script wrote to the bundles file; text is null where it was withheld.</summary>
        public List<(string Slug, string? Text)> Bundles(string file)
        {
            Assert.True(File.Exists(file), "no bundles file was written");
            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(file));
            return doc.RootElement.EnumerateArray()
                .Select(e => (e.GetProperty("slug").GetString()!, e.GetProperty("text").GetString())).ToList();
        }

        /// <summary>Runs the pool to its end, as <paramref name="impl"/> ("bash" is pool.sh, "csharp" the C# program).</summary>
        public Ran Pool(string impl, Action<Dictionary<string, string>>? tweak = null)
        {
            var (file, args, env) = PoolCommand(impl, tweak);
            return Run(file, args, env);
        }

        /// <summary>Runs the pool for a while and stops it, for a loop that has no end of its own (a claim that never comes good).</summary>
        public Ran PoolFor(string impl, TimeSpan howLong, Action<Dictionary<string, string>>? tweak = null)
        {
            var (file, args, env) = PoolCommand(impl, tweak);
            var psi = new ProcessStartInfo(file) { RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true };
            foreach (var a in args) psi.ArgumentList.Add(a);
            psi.Environment.Clear();
            foreach (var (k, v) in env) psi.Environment[k] = v;
            using var p = Process.Start(psi)!;
            p.StandardInput.Close();
            var stderr = p.StandardError.ReadToEndAsync();
            var stdout = p.StandardOutput.ReadToEndAsync();
            if (!p.WaitForExit(howLong)) p.Kill(entireProcessTree: true);
            p.WaitForExit();
            return new Ran(p.ExitCode, stdout.Result, stderr.Result);
        }

        private (string File, string[] Args, Dictionary<string, string> Env) PoolCommand(string impl, Action<Dictionary<string, string>>? tweak)
        {
            var env = new Dictionary<string, string>
            {
                ["PATH"] = Path_,
                ["HOME"] = Home,
                ["KIT_URL"] = "http://kit.test/kit",
                // No pool token: the runner container does not have one (kit#701); the sidecar does.
                ["KIT_CLAIMER_URL"] = Claimer!.Url,
                ["KIT_RUNS_PER_CONTAINER"] = "1",
                // pool.sh waits ten seconds after a refusal; a test cannot (the message still says ten).
                ["KIT_POOL_RETRY_SECONDS"] = "0.05",
                ["KIT_RUN_BIN"] = System.IO.Path.Combine(Bin, "kit-run"),
                // The loop deletes the contents of these; they must never default to /work or /home/runner.
                ["KIT_WORK_DIR"] = Work,
                ["KIT_HOME_DIR"] = Home,
            };
            tweak?.Invoke(env);
            if (impl == "bash") return ("bash", [System.IO.Path.Combine(RepoLayout.Root, "runner", "pool.sh")], env);
            // The C# one is started like the claimer is (ClaimerSidecarTests): dotnet needs its own HOME and DOTNET_ROOT.
            // The invariant flag is passed on when test-suite.sh sets it (no ICU here), or the pool aborts at start.
            foreach (var name in new[] { "HOME", "DOTNET_ROOT", "DOTNET_SYSTEM_GLOBALIZATION_INVARIANT" })
                if (Environment.GetEnvironmentVariable(name) is { } v) env[name] = v;
            return ("dotnet", [System.IO.Path.Combine(AppContext.BaseDirectory, "Balenthiran.Kit.Pool.dll")], env);
        }

        public Dictionary<string, string> ClaudeEnv() => ReadEnv("claude.env");

        public Dictionary<string, string> KitRunEnv() => ReadEnv("kit-run.env");

        /// <summary>The bodies the claimer was sent on /finished, in order.</summary>
        public string[] Finished() => Claimer!.Finished();

        private Dictionary<string, string> ReadEnv(string name)
        {
            var file = System.IO.Path.Combine(Rec, name);
            Assert.True(File.Exists(file), $"the stub never ran: {name} was not written");
            return File.ReadAllLines(file).Where(l => l.Contains('='))
                .GroupBy(l => l[..l.IndexOf('=')])
                .ToDictionary(g => g.Key, g => g.Last()[(g.Last().IndexOf('=') + 1)..]);
        }
    }

    /// <summary>
    /// A stand-in for the claimer sidecar (kit-claimer) on a free local port: answers POST /next from a script (the
    /// statuses in <c>nextFirst</c>, then the claim for ever) and POST /finished from <c>finishedAnswers</c> (the
    /// last repeats), and records what it was asked. Requests are handled one at a time, as the pool asks them.
    /// </summary>
    private sealed class FakeClaimer : IDisposable
    {
        // A raw socket, not HttpListener: HttpListener answers 411 to a POST with no Content-Length, which is exactly
        // what curl (pool.sh) sends to /next, so it would stand in for a claimer that does not exist.
        private readonly System.Net.Sockets.TcpListener _listener;
        private readonly Queue<int> _next;
        private readonly string _claim;
        private readonly int[] _finishedAnswers;
        private readonly List<string> _finished = [];
        private readonly List<string> _log = [];
        private readonly object _gate = new();

        public string Url { get; }

        /// <summary>POSTs that came with no Content-Length: the C# claimer's HttpListener refuses those with 411.</summary>
        public int Unlengthed { get; private set; }

        public FakeClaimer(int[] nextFirst, string claim, int[] finishedAnswers)
        {
            _next = new Queue<int>(nextFirst);
            _claim = claim;
            _finishedAnswers = finishedAnswers;
            // Port 0: the kernel hands out a free one and keeps it, so there is no window for another test to take it.
            _listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
            _listener.Start();
            Url = $"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}";
            _ = Task.Run(Serve);
        }

        private async Task Serve()
        {
            while (true)
            {
                System.Net.Sockets.TcpClient client;
                try { client = await _listener.AcceptTcpClientAsync(); } catch { return; }
                try { await Answer(client); } catch { }
                finally { client.Dispose(); }
            }
        }

        private async Task Answer(System.Net.Sockets.TcpClient client)
        {
            var stream = client.GetStream();
            // Headers end at a blank line; whatever follows is the body, Content-Length bytes of it.
            var head = new List<byte>();
            var one = new byte[1];
            while (!(head.Count >= 4 && head[^4] == '\r' && head[^3] == '\n' && head[^2] == '\r' && head[^1] == '\n'))
            {
                if (await stream.ReadAsync(one) == 0) return;
                head.Add(one[0]);
            }
            var lines = System.Text.Encoding.ASCII.GetString([.. head]).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
            var request = lines[0].Split(' ');
            var lengths = lines.Skip(1).Select(l => l.Split(':', 2)).Where(p => p[0].Equals("content-length", StringComparison.OrdinalIgnoreCase))
                .Select(p => int.Parse(p[1].Trim())).ToList();
            var length = lengths.FirstOrDefault();
            if (request[0] == "POST" && lengths.Count == 0) lock (_gate) Unlengthed++;
            var buf = new byte[length];
            for (var got = 0; got < length;)
            {
                var n = await stream.ReadAsync(buf.AsMemory(got));
                if (n == 0) return;
                got += n;
            }
            var body = System.Text.Encoding.UTF8.GetString(buf);
            (int Status, string Body) answer;
            lock (_gate)
            {
                _log.Add(request[0] + " " + request[1]);
                if (request[0] != "POST") answer = (405, "");
                else if (request[1] == "/next") answer = _next.Count > 0 ? (_next.Dequeue(), "") : (200, _claim);
                else if (request[1] == "/finished")
                {
                    _finished.Add(body);
                    answer = (_finishedAnswers[Math.Min(_finished.Count, _finishedAnswers.Length) - 1], "");
                }
                else answer = (404, "");
            }
            var bytes = System.Text.Encoding.UTF8.GetBytes(answer.Body);
            var reply = System.Text.Encoding.ASCII.GetBytes($"HTTP/1.1 {answer.Status} X\r\nContent-Length: {bytes.Length}\r\nConnection: close\r\n\r\n");
            await stream.WriteAsync(reply);
            await stream.WriteAsync(bytes);
            await stream.FlushAsync();
        }

        public string[] Finished() { lock (_gate) return [.. _finished]; }

        /// <summary>Every request, as "METHOD /path", in order.</summary>
        public string[] Requests() { lock (_gate) return [.. _log]; }

        public void Dispose()
        {
            _listener.Stop();
        }
    }

    // Copied from ContainerTests (private there): the environment is cleared, so only what the rig
    // names reaches the script and the host's KIT_* or ANTHROPIC_* cannot answer for it.
    private static Ran Run(string file, string[] args, Dictionary<string, string> env)
    {
        var psi = new ProcessStartInfo(file) { RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true };
        foreach (var a in args) psi.ArgumentList.Add(a);
        psi.Environment.Clear();
        foreach (var (k, v) in env) psi.Environment[k] = v;
        using var p = Process.Start(psi)!;
        p.StandardInput.Close();
        var stderr = p.StandardError.ReadToEndAsync();
        var stdout = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        return new Ran(p.ExitCode, stdout, stderr.Result);
    }

    // See ContainerTests.Executable: a stub is exec'd directly until the kernel accepts it (ETXTBSY),
    // because dash would otherwise fall through to the real binary on PATH.
    private static void Executable(string path, params string[] lines)
    {
        if (!lines[0].StartsWith("#!")) throw new ArgumentException("a stub starts with its shebang", nameof(lines));
        string[] probed = [lines[0], "[ \"${1-}\" = --exec-probe ] && exit 0", .. lines[1..]];
        File.WriteAllText(path, string.Join('\n', probed) + "\n");
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        var budget = Stopwatch.StartNew();
        while (true)
        {
            try
            {
                using var p = Process.Start(new ProcessStartInfo(path, "--exec-probe") { RedirectStandardOutput = true, RedirectStandardError = true })!;
                p.WaitForExit();
                if (p.ExitCode != 0) throw new InvalidOperationException($"stub {path} failed its probe: exit {p.ExitCode}");
                return;
            }
            catch (System.ComponentModel.Win32Exception) when (budget.Elapsed < TimeSpan.FromSeconds(10))
            {
                Thread.Sleep(10);
            }
        }
    }
}
