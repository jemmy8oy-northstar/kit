using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

// BEH-USERS-9, runner pool: the claimer sidecar (kit#701), as a C# program (BEH-ORCH-7). The ONLY process in a
// runner pod that holds the pool token. pool.sh, in the runner container, never sees it: it asks this process for
// the next run on localhost, and reports how the run ended through it. A run executes as the same user as pool.sh,
// so anything pool.sh could read (its environment, /proc/1/environ) a run can read too; the token therefore lives
// in another container.
//
//   POST /next      claims ONE run from Kit with the pool token. 200 + Kit's claim body, or 204 (nothing queued).
//                   409 while a claim is still outstanding, so asking again can never collect a second run.
//   POST /finished  forwards the body to Kit's /api/runs/finished under the outstanding run's token and relays
//                   Kit's status. Only a 200 from Kit frees the pod to claim again.
//
// Anyone in the pod can reach this port, a run included. What a run can get from it is bounded: nothing while its
// own claim is outstanding, and the pool token never. A claim that is never reported (the runner container died)
// is reported failed after KIT_CLAIM_MAX_SECONDS (checked on a timer, not only when asked), and on SIGTERM, so its
// project is not held until its token expires.
//
// Environment: KIT_URL, KIT_RUNNER_POOL_TOKEN (required); KIT_CLAIMER_PORT (8787), KIT_CLAIMER_HOST (127.0.0.1),
// KIT_CLAIM_MAX_SECONDS (7200).

var baseUrl = (Environment.GetEnvironmentVariable("KIT_URL") ?? "").TrimEnd('/');
var poolToken = Environment.GetEnvironmentVariable("KIT_RUNNER_POOL_TOKEN") ?? "";
if (baseUrl.Length == 0 || poolToken.Length == 0)
{
    Console.Error.WriteLine("kit-claimer: KIT_URL and KIT_RUNNER_POOL_TOKEN are required");
    return 64;
}

var claimer = new Claimer(
    baseUrl,
    poolToken,
    Env("KIT_CLAIM_MAX_SECONDS", "7200") * 1000);
var port = (int)Env("KIT_CLAIMER_PORT", "8787");
var host = Environment.GetEnvironmentVariable("KIT_CLAIMER_HOST") is { Length: > 0 } h ? h : "127.0.0.1";

var listener = new HttpListener();
listener.Prefixes.Add($"http://{(host == "0.0.0.0" ? "+" : host)}:{port}/");
listener.Start();

var stopping = new TaskCompletionSource();
void OnSignal(PosixSignalContext c)
{
    c.Cancel = true;
    stopping.TrySetResult();
}
using var term = PosixSignalRegistration.Create(PosixSignal.SIGTERM, OnSignal);
using var intr = PosixSignalRegistration.Create(PosixSignal.SIGINT, OnSignal);

var interval = TimeSpan.FromMilliseconds(Math.Max(1000, Math.Min(60000, claimer.MaxAgeMs / 2)));
using var timer = new PeriodicTimer(interval);
_ = Task.Run(async () =>
{
    while (await timer.WaitForNextTickAsync())
    {
        try { await claimer.AbandonIfOverdue(); } catch { }
    }
});

_ = Task.Run(async () =>
{
    while (true)
    {
        HttpListenerContext ctx;
        try { ctx = await listener.GetContextAsync(); } catch { return; }
        _ = Task.Run(() => claimer.Handle(ctx));
    }
});

Console.WriteLine($"kit-claimer: listening on {host}:{port}");

await stopping.Task;
await claimer.Abandon("pod exit 143");
return 0;

static double Env(string name, string fallback)
{
    var v = Environment.GetEnvironmentVariable(name);
    return double.Parse(string.IsNullOrEmpty(v) ? fallback : v, System.Globalization.CultureInfo.InvariantCulture);
}

internal sealed class Claimer(string baseUrl, string poolToken, double maxAgeMs)
{
    private const int MaxBody = 256 * 1024;

    private sealed record Claim(string Id, string Token, long At, double LimitMs);

    private readonly HttpClient _http = new() { Timeout = Timeout.InfiniteTimeSpan };
    private readonly object _gate = new();

    /// <summary>The one claim handed out and not yet reported.</summary>
    private Claim? _outstanding;
    private bool _claiming;

    public double MaxAgeMs => maxAgeMs;

    private static long Now() => Environment.TickCount64;

    private Claim? Outstanding { get { lock (_gate) return _outstanding; } }

    private static async Task Send(HttpListenerResponse res, int status, string body, string type = "application/json")
    {
        res.StatusCode = status;
        res.ContentType = type;
        res.Headers["cache-control"] = "no-store";
        var bytes = Encoding.UTF8.GetBytes(body);
        res.ContentLength64 = bytes.Length;
        if (bytes.Length > 0) await res.OutputStream.WriteAsync(bytes);
        res.Close();
    }

    private async Task<int> PostFinished(string token, byte[] body)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var req = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/api/runs/finished");
        req.Headers.TryAddWithoutValidation("x-api-key", token);
        req.Content = new ByteArrayContent(body);
        req.Content.Headers.TryAddWithoutValidation("content-type", "application/json");
        using var r = await _http.SendAsync(req, cts.Token);
        await r.Content.ReadAsByteArrayAsync(cts.Token);
        return (int)r.StatusCode;
    }

    /// <summary>
    /// Ends a claim the runner never reported, so Kit releases the project now rather than when the token expires.
    /// The reason must be one Kit accepts (a step and an exit code, RunnerPoolRoutes.AcceptsFailure): anything else
    /// is a 400, and the run then held Kit's slot for its whole lease. A 409 means Kit already ended the run, so the
    /// claim is over here too: keeping it would refuse every later claim until the pod restarts.
    /// </summary>
    public async Task Abandon(string reason)
    {
        var held = Outstanding;
        if (held is null) return;
        try
        {
            var body = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { status = "failed", failure = reason }));
            var status = await PostFinished(held.Token, body);
            if (status is 200 or 409)
            {
                lock (_gate) if (ReferenceEquals(_outstanding, held)) _outstanding = null;
            }
            Console.Error.WriteLine($"kit-claimer: {held.Id} reported failed ({reason}), Kit answered {status}");
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"kit-claimer: could not report {held.Id} ({reason}): {e.Message}");
        }
    }

    /// <summary>
    /// Gives up a claim held past its limit. This runs on a timer as well as on /next: /next is only asked once the
    /// runner has finished, so a runner that hangs outside its agent's own timeout never asks, and its run used to
    /// sit until Kit's lease reaped it as a bare "lost" (kit/tab-row-scroll-lock, 2026-12-01, 150 minutes, no reason).
    /// </summary>
    public async Task AbandonIfOverdue()
    {
        var held = Outstanding;
        if (held is not null && Now() - held.At > held.LimitMs) await Abandon("claim exit 124");
    }

    private async Task<byte[]> ReadBody(Stream input)
    {
        using var ms = new MemoryStream();
        var buf = new byte[8192];
        int n;
        while ((n = await input.ReadAsync(buf)) > 0)
        {
            if (ms.Length + n > MaxBody) throw new InvalidOperationException("body too large");
            ms.Write(buf, 0, n);
        }
        return ms.ToArray();
    }

    public async Task Handle(HttpListenerContext ctx)
    {
        var req = ctx.Request;
        var res = ctx.Response;
        try
        {
            if (req.HttpMethod != "POST") { await Send(res, 405, ""); return; }
            var path = (req.RawUrl ?? "").Split('?')[0];

            if (path == "/next")
            {
                await AbandonIfOverdue();
                bool free;
                lock (_gate)
                {
                    free = _outstanding is null && !_claiming;
                    if (free) _claiming = true;
                }
                if (!free) { await Send(res, 409, "{\"error\":\"a claim is outstanding\"}"); return; }
                // Free again BEFORE the answer is sent: a runner that asks again the moment it reads a 204 must not find
                // this request still "claiming" and be told 409 (claude-code-bot#151: the ClaimerSidecarTests flake under load).
                (int Status, string Body) answer;
                try { answer = await Next(); }
                finally { lock (_gate) _claiming = false; }
                await Send(res, answer.Status, answer.Body);
                return;
            }

            if (path == "/finished")
            {
                var held = Outstanding;
                if (held is null) { await Send(res, 409, "{\"error\":\"no claim is outstanding\"}"); return; }
                var body = await ReadBody(req.InputStream);
                var status = await PostFinished(held.Token, body);
                if (status == 200) lock (_gate) if (ReferenceEquals(_outstanding, held)) _outstanding = null;
                await Send(res, status, "");
                return;
            }

            await Send(res, 404, "");
        }
        catch (Exception e)
        {
            Console.Error.WriteLine("kit-claimer: " + e.Message);
            try { await Send(res, 502, "{\"error\":\"claimer failed\"}"); } catch { }
        }
    }

    private async Task<(int Status, string Body)> Next()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        using var req = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/api/runs/claim");
        req.Headers.TryAddWithoutValidation("x-kit-runner-pool", poolToken);
        using var r = await _http.SendAsync(req, cts.Token);
        var text = await r.Content.ReadAsStringAsync(cts.Token);
        var code = (int)r.StatusCode;
        if (code == 204) return (204, "");
        if (code != 200) return (502, JsonSerializer.Serialize(new { error = "kit answered " + code }));

        const string unreadable = "{\"error\":\"unreadable claim\"}";
        JsonElement claim;
        try { claim = JsonDocument.Parse(text).RootElement.Clone(); }
        catch (JsonException) { return (502, unreadable); }
        // A JSON null is read as a claim in claimer.js and throws there, so it ends as "claimer failed".
        if (claim.ValueKind == JsonValueKind.Null) throw new InvalidOperationException("claim is null");
        if (claim.ValueKind != JsonValueKind.Object
            || !claim.TryGetProperty("token", out var token) || token.ValueKind != JsonValueKind.String
            || !claim.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.String)
        {
            return (502, unreadable);
        }

        // A stage with its own time limit (BEH-ORCH-17) has a lease of that limit plus ten minutes, so it is given
        // up five minutes after the limit, still inside its lease; anything else at KIT_CLAIM_MAX_SECONDS.
        var limitMs = maxAgeMs;
        if (claim.TryGetProperty("maxSeconds", out var ms) && ms.ValueKind == JsonValueKind.Number
            && ms.TryGetDouble(out var secs) && secs == Math.Floor(secs) && secs > 0)
            limitMs = (secs + 300) * 1000;
        var held = new Claim(id.GetString()!, token.GetString()!, Now(), Math.Min(limitMs, maxAgeMs));
        lock (_gate) _outstanding = held;
        return (200, text);
    }
}
