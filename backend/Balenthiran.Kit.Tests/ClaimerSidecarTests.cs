using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Balenthiran.Kit.Services;

namespace Balenthiran.Kit.Tests;

/// <summary>
/// <c>runner/claimer.js</c>, the sidecar that alone holds the runner pool's token (kit#701), run for real under
/// node against a fake Kit. The claim it relays is the one the server itself serialises for a PoolClaim, and the
/// assertions are about what Kit receives (which credential on which route) and what a runner can get back.
/// </summary>
public sealed class ClaimerSidecarTests : IDisposable
{
    private readonly HttpListener _kit;
    private readonly string _kitUrl;
    private readonly List<(string Path, string? Pool, string? Key, string Body)> _seen = [];
    private readonly Queue<(int Status, string Body)> _claims = new();
    private int _finishedStatus = 200;
    private Process? _claimer;
    private string _claimerUrl = "";
    private readonly CancellationTokenSource _stop = new();

    public ClaimerSidecarTests()
    {
        (_kit, var port) = BoundListener();
        _kitUrl = $"http://127.0.0.1:{port}/kit";
        _ = Task.Run(async () =>
        {
            while (!_stop.IsCancellationRequested)
            {
                HttpListenerContext c;
                try { c = await _kit.GetContextAsync(); } catch { return; }
                var body = await new StreamReader(c.Request.InputStream).ReadToEndAsync();
                (int Status, string Body) answer;
                lock (_seen)
                {
                    var path = c.Request.Url!.AbsolutePath;
                    _seen.Add((path, c.Request.Headers["x-kit-runner-pool"], c.Request.Headers["x-api-key"], body));
                    answer = path.EndsWith("/claim") ? (_claims.Count > 0 ? _claims.Dequeue() : (204, "")) : (_finishedStatus, "");
                }
                c.Response.StatusCode = answer.Status;
                var bytes = Encoding.UTF8.GetBytes(answer.Body);
                await c.Response.OutputStream.WriteAsync(bytes);
                c.Response.Close();
            }
        });
    }

    public void Dispose()
    {
        _stop.Cancel();
        _kit.Close();
        if (_claimer is { HasExited: false }) { _claimer.Kill(); _claimer.WaitForExit(); }
        _claimer?.Dispose();
    }

    /// <summary>
    /// The port is free when asked and released before anything binds it, so a test running in parallel can take
    /// it in between (kit CI on 2026-11-20: "Address already in use"). Whoever binds it must try another on a clash.
    /// </summary>
    private static int FreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var p = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return p;
    }

    private const int BindAttempts = 10;

    private static (HttpListener Listener, int Port) BoundListener()
    {
        for (var attempt = 1; ; attempt++)
        {
            var port = FreePort();
            var l = new HttpListener();
            l.Prefixes.Add($"http://127.0.0.1:{port}/");
            try { l.Start(); return (l, port); }
            catch (HttpListenerException) when (attempt < BindAttempts) { l.Close(); }
        }
    }

    /// <summary>
    /// The sidecar runs as either program (BEH-ORCH-7): claimer.js under node, or the C# one, which is a reference of
    /// this project and so sits beside the test assembly. Both face every case below, with an empty environment.
    /// </summary>
    public static TheoryData<string> Impls => ["node", "csharp"];

    private static ProcessStartInfo ClaimerStartInfo(string impl)
    {
        var psi = impl == "node"
            ? new ProcessStartInfo("node", [Path.Combine(RepoLayout.Root, "runner", "claimer.js")])
            : new ProcessStartInfo("dotnet", [Path.Combine(AppContext.BaseDirectory, "Balenthiran.Kit.Claimer.dll")]);
        psi.Environment.Clear();
        psi.Environment["PATH"] = Environment.GetEnvironmentVariable("PATH")!;
        if (impl != "node")
        {
            // The invariant flag is passed on when test-suite.sh sets it (no ICU here), or the claimer aborts at start.
            foreach (var name in new[] { "HOME", "DOTNET_ROOT", "DOTNET_SYSTEM_GLOBALIZATION_INVARIANT" })
                if (Environment.GetEnvironmentVariable(name) is { } v) psi.Environment[name] = v;
        }
        return psi;
    }

    private static string ClaimJson(string id, string token) =>
        new EngineJsonSerialiser().Serialise(new PoolClaim(id, token, "o/r", "t", "", "sonnet", null));

    /// <summary>
    /// Waits for the claimer's own "listening" line, its only stdout. Answering a GET is not proof: on a port it
    /// lost, the GET can reach another test's listener while the claimer dies with EADDRINUSE.
    /// </summary>
    private void StartClaimer(string impl, string? env = null)
    {
        for (var attempt = 1; ; attempt++)
        {
            var port = FreePort();
            var psi = ClaimerStartInfo(impl);
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.Environment["KIT_URL"] = _kitUrl;
            psi.Environment["KIT_RUNNER_POOL_TOKEN"] = "pool-secret";
            psi.Environment["KIT_CLAIMER_PORT"] = port.ToString();
            if (env is not null) psi.Environment["KIT_CLAIM_MAX_SECONDS"] = env;
            _claimer = Process.Start(psi)!;
            _claimerUrl = $"http://127.0.0.1:{port}";
            var line = _claimer.StandardOutput.ReadLineAsync();
            if (line.Wait(TimeSpan.FromSeconds(10)) && line.Result?.StartsWith("kit-claimer: listening") == true) return;
            if (!_claimer.HasExited) _claimer.Kill();
            _claimer.WaitForExit();
            var stderr = _claimer.StandardError.ReadToEnd();
            _claimer.Dispose();
            _claimer = null;
            if (attempt == BindAttempts) throw new InvalidOperationException($"claimer never listened: {stderr}");
        }
    }

    private async Task<(int Status, string Body)> Post(string path, string body = "")
    {
        using var http = new HttpClient();
        var r = await http.PostAsync(_claimerUrl + path, new StringContent(body, Encoding.UTF8, "application/json"));
        return ((int)r.StatusCode, await r.Content.ReadAsStringAsync());
    }

    [Theory, MemberData(nameof(Impls))]
    public async Task A_claim_is_made_with_the_pool_token_and_handed_over_exactly_as_Kit_wrote_it(string impl)
    {
        _claims.Enqueue((200, ClaimJson("r1", "run-tok-1")));
        StartClaimer(impl);

        var (status, body) = await Post("/next");

        Assert.Equal(200, status);
        Assert.Equal(ClaimJson("r1", "run-tok-1"), body);
        var claim = Assert.Single(_seen);
        Assert.EndsWith("/api/runs/claim", claim.Path);
        Assert.Equal("pool-secret", claim.Pool);
    }

    [Theory, MemberData(nameof(Impls))]
    public async Task Nothing_queued_is_a_204_and_leaves_the_sidecar_free_to_ask_again(string impl)
    {
        StartClaimer(impl);

        // Back to back, as a runner with nothing to do asks: the C# claimer once freed itself only after answering, so
        // under load the next ask could beat it and be told 409 (claude-code-bot#151, 2026-12-02).
        for (var i = 0; i < 25; i++)
            Assert.Equal(204, (await Post("/next")).Status);
    }

    [Theory, MemberData(nameof(Impls))]
    public async Task Asking_again_while_a_claim_is_unreported_releases_nothing_and_never_reaches_Kit(string impl)
    {
        _claims.Enqueue((200, ClaimJson("r1", "run-tok-1")));
        _claims.Enqueue((200, ClaimJson("r2", "someone-elses-token")));
        StartClaimer(impl);
        await Post("/next");

        var (status, body) = await Post("/next");

        Assert.Equal(409, status);
        Assert.DoesNotContain("someone-elses-token", body);
        Assert.Single(_seen); // Kit was asked once, so the second queued run is untouched
    }

    [Theory, MemberData(nameof(Impls))]
    public async Task The_report_goes_to_Kit_under_the_runs_own_token_never_the_pool_token_and_frees_the_next_claim(string impl)
    {
        _claims.Enqueue((200, ClaimJson("r1", "run-tok-1")));
        _claims.Enqueue((200, ClaimJson("r2", "run-tok-2")));
        StartClaimer(impl);
        await Post("/next");

        var finished = await Post("/finished", "{\"status\":\"finished\"}");

        Assert.Equal(200, finished.Status);
        var report = _seen[1];
        Assert.EndsWith("/api/runs/finished", report.Path);
        Assert.Equal("run-tok-1", report.Key);
        Assert.Null(report.Pool);
        Assert.Equal("{\"status\":\"finished\"}", report.Body);
        Assert.Equal(200, (await Post("/next")).Status);
    }

    [Theory, MemberData(nameof(Impls))]
    public async Task A_report_Kit_refuses_is_relayed_and_the_claim_stays_outstanding_for_the_retry(string impl)
    {
        _claims.Enqueue((200, ClaimJson("r1", "run-tok-1")));
        StartClaimer(impl);
        await Post("/next");
        _finishedStatus = 400;

        Assert.Equal(400, (await Post("/finished", "{\"status\":\"finished\",\"usage\":{}}")).Status);
        Assert.Equal(409, (await Post("/next")).Status);
        _finishedStatus = 200;
        Assert.Equal(200, (await Post("/finished", "{\"status\":\"finished\"}")).Status);
    }

    [Theory, MemberData(nameof(Impls))]
    public async Task A_report_with_no_claim_outstanding_is_refused_and_not_forwarded(string impl)
    {
        StartClaimer(impl);

        Assert.Equal(409, (await Post("/finished", "{\"status\":\"finished\"}")).Status);
        Assert.Empty(_seen);
    }

    [Theory, MemberData(nameof(Impls))]
    public async Task A_claim_never_reported_is_reported_failed_when_the_pod_is_stopped(string impl)
    {
        _claims.Enqueue((200, ClaimJson("r1", "run-tok-1")));
        StartClaimer(impl);
        await Post("/next");

        Kill("SIGTERM");

        Assert.True(_claimer!.WaitForExit(10000), "the sidecar must exit on SIGTERM");
        var report = _seen[1];
        Assert.EndsWith("/api/runs/finished", report.Path);
        Assert.Equal("run-tok-1", report.Key);
        Assert.Equal("{\"status\":\"failed\",\"failure\":\"pod exit 143\"}", report.Body);
    }

    /// <summary>
    /// The other side of the seam. The fake Kit above accepts anything, so for months the sidecar sent "pod stopped",
    /// which the real Kit refuses (400 bad-failure): a dead run held Kit's one slot for its whole 150-minute lease.
    /// Every reason the sidecar can send must pass Kit's own rule.
    /// </summary>
    [Theory, MemberData(nameof(Impls))]
    public void Every_reason_the_sidecar_abandons_with_is_one_Kit_accepts(string impl)
    {
        var file = impl == "node"
            ? Path.Combine(RepoLayout.Root, "runner", "claimer.js")
            : Path.Combine(RepoLayout.Root, "backend", "Balenthiran.Kit.Claimer", "Program.cs");
        var src = File.ReadAllText(file);
        var reasons = System.Text.RegularExpressions.Regex.Matches(src, @"[Aa]bandon\(""([^""]*)""\)").Select(m => m.Groups[1].Value).ToList();

        Assert.Equal(2, reasons.Count); // the stop handler and the age limit; a new call site must be added here
        Assert.All(reasons, r => Assert.True(RunnerPoolRoutes.AcceptsFailure(r), $"Kit refuses the failure \"{r}\""));
        Assert.False(RunnerPoolRoutes.AcceptsFailure("pod stopped"));
    }

    [Theory, MemberData(nameof(Impls))]
    public async Task A_claim_Kit_has_already_ended_is_let_go_and_the_pod_claims_again(string impl)
    {
        _claims.Enqueue((200, ClaimJson("r1", "run-tok-1")));
        _claims.Enqueue((200, ClaimJson("r2", "run-tok-2")));
        StartClaimer(impl, env: "1");
        await Post("/next");
        await Task.Delay(1300);
        _finishedStatus = 409; // Kit failed it as lost already

        var next = await Post("/next");

        Assert.Equal(200, next.Status);
        Assert.Contains("r2", next.Body);
    }

    /// <summary>
    /// The runner only asks /next once it has finished, so a runner hung outside its agent's timeout never asks.
    /// The sidecar must give the claim up by itself, or Kit reaps it at its lease as a bare "lost" with no reason.
    /// </summary>
    [Theory, MemberData(nameof(Impls))]
    public async Task A_claim_whose_runner_never_asks_again_is_reported_failed_by_the_sidecar_itself(string impl)
    {
        _claims.Enqueue((200, ClaimJson("r1", "run-tok-1")));
        StartClaimer(impl, env: "1");
        await Post("/next");

        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (DateTime.UtcNow < deadline)
        {
            lock (_seen) if (_seen.Any(s => s.Path.EndsWith("/finished"))) break;
            await Task.Delay(100);
        }

        lock (_seen)
        {
            var report = Assert.Single(_seen, s => s.Path.EndsWith("/finished"));
            Assert.Equal("run-tok-1", report.Key);
            Assert.Equal("{\"status\":\"failed\",\"failure\":\"claim exit 124\"}", report.Body);
        }
    }

    [Theory, MemberData(nameof(Impls))]
    public async Task A_claim_unreported_past_the_limit_is_reported_failed_and_the_pod_claims_again(string impl)
    {
        _claims.Enqueue((200, ClaimJson("r1", "run-tok-1")));
        _claims.Enqueue((200, ClaimJson("r2", "run-tok-2")));
        StartClaimer(impl, env: "1");
        await Post("/next");
        await Task.Delay(1300);

        var next = await Post("/next");

        Assert.Equal(200, next.Status);
        Assert.Contains("r2", next.Body);
        Assert.Contains(_seen, s => s.Path.EndsWith("/finished") && s.Key == "run-tok-1" && s.Body.Contains("failed"));
    }

    [Theory, MemberData(nameof(Impls))]
    public async Task Without_the_pool_token_the_sidecar_refuses_to_start(string impl)
    {
        var psi = ClaimerStartInfo(impl);
        psi.RedirectStandardError = true;
        psi.Environment["KIT_URL"] = _kitUrl;
        using var p = Process.Start(psi)!;
        var err = await p.StandardError.ReadToEndAsync();
        await p.WaitForExitAsync();

        Assert.Equal(64, p.ExitCode);
        Assert.Contains("KIT_RUNNER_POOL_TOKEN", err);
    }

    [Theory, MemberData(nameof(Impls))]
    public async Task Only_POST_is_answered_and_other_paths_are_not_found(string impl)
    {
        StartClaimer(impl);
        using var http = new HttpClient();

        var get = await http.GetAsync(_claimerUrl + "/next");
        var nope = await http.PostAsync(_claimerUrl + "/nope", new StringContent("", Encoding.UTF8, "application/json"));

        Assert.Equal(405, (int)get.StatusCode);
        Assert.Equal(404, (int)nope.StatusCode);
        Assert.Equal("no-store", nope.Headers.CacheControl?.ToString());
        Assert.Empty(_seen);
    }

    /// <summary>
    /// A claim carrying its own limit (BEH-ORCH-17) is given up at that limit plus five minutes, never sooner, and
    /// never later than KIT_CLAIM_MAX_SECONDS. The five minutes can't be waited out, so the two sides are shown
    /// separately: maxSeconds 1 does not give the claim up after a second, and a long one is cut to the cap.
    /// </summary>
    [Theory, MemberData(nameof(Impls))]
    public async Task A_claims_own_limit_is_its_maxSeconds_plus_five_minutes_capped_at_the_pods_maximum(string impl)
    {
        _claims.Enqueue((200, "{\"id\":\"r1\",\"token\":\"run-tok-1\",\"maxSeconds\":1}"));
        StartClaimer(impl, env: "7200");
        await Post("/next");
        await Task.Delay(1800);

        Assert.Equal(409, (await Post("/next")).Status);
        lock (_seen) Assert.DoesNotContain(_seen, s => s.Path.EndsWith("/finished"));
    }

    [Theory, MemberData(nameof(Impls))]
    public async Task A_claims_limit_never_exceeds_the_pods_maximum(string impl)
    {
        _claims.Enqueue((200, "{\"id\":\"r1\",\"token\":\"run-tok-1\",\"maxSeconds\":100000}"));
        _claims.Enqueue((200, ClaimJson("r2", "run-tok-2")));
        StartClaimer(impl, env: "1");
        await Post("/next");
        await Task.Delay(1300);

        Assert.Equal(200, (await Post("/next")).Status);
        lock (_seen) Assert.Contains(_seen, s => s.Path.EndsWith("/finished") && s.Key == "run-tok-1");
    }

    /// <summary>
    /// Sends the signal by the kill(2) call, not the kill binary: Kit's runner image (node:22-bookworm-slim) has no
    /// procps, so a test that ran /bin/kill failed only there, and Kit's own test runs went red on it (claude-code-bot#151).
    /// </summary>
    private void Kill(string signal)
    {
        var number = signal switch { "SIGTERM" => 15, "SIGINT" => 2, "SIGKILL" => 9, _ => throw new ArgumentOutOfRangeException(nameof(signal)) };
        Assert.Equal(0, SysKill(_claimer!.Id, number));
    }

    [DllImport("libc", EntryPoint = "kill", SetLastError = true)]
    private static extern int SysKill(int pid, int sig);
}
