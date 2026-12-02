using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

// BEH-USERS-9, runner pool: one pod's loop, as a C# program (BEH-ORCH-7 slice 2, claude-code-bot#151). Instead of a
// Job per run, a fixed Deployment of pods asks the claimer sidecar for the next queued run, runs it with kit-run,
// reports how it ended, and asks again. After KIT_RUNS_PER_CONTAINER runs it exits 0 and the pod restarts fresh.
// It does exactly what runner/pool.sh does, and the same tests face both (RunnerScriptTests): where the two could
// differ, pool.sh is the oracle and this file follows it.
//
// Environment:
//   KIT_URL                 required  Kit's base URL, passed on to each run (kit-run)
//   KIT_CLAIMER_URL         optional  the claimer sidecar (kit-claimer) in this pod (default: http://127.0.0.1:8787)
//   KIT_RUNS_PER_CONTAINER  optional  runs to do before exiting (default: 20)
//   CLAUDE_CODE_OAUTH_TOKEN optional  passed to each run (see kit-run) by simply being inherited
//   KIT_WORK_DIR, KIT_HOME_DIR, KIT_RUN_BIN, KIT_POOL_RETRY_SECONDS  overrides so a test can run the loop outside
//                           the image (default /work, /home/runner, /usr/local/bin/kit-run, 10)
//
// This container never holds the pool token (kit#701): the claimer sidecar does. The claim answer (which holds the
// run token) is held in memory only, and the run's own scratch files live in a 0700 directory removed on exit.

const string Retry = "10s";

var kitUrl = Environment.GetEnvironmentVariable("KIT_URL");
if (string.IsNullOrEmpty(kitUrl))
{
    // `: "${KIT_URL:?...}"` under `set -e` makes bash exit 1, not 64.
    Console.Error.WriteLine("kit-pool: KIT_URL is required");
    return 1;
}

var runsEnv = Environment.GetEnvironmentVariable("KIT_RUNS_PER_CONTAINER");
var runsText = string.IsNullOrEmpty(runsEnv) ? "20" : runsEnv;
if (!runsText.All(c => c is >= '0' and <= '9'))
{
    Console.Error.WriteLine("kit-pool: KIT_RUNS_PER_CONTAINER must be a whole number");
    return 64;
}
var runsLeft = long.TryParse(runsText, out var parsedRuns) ? parsedRuns : long.MaxValue;

var claimer = (Environment.GetEnvironmentVariable("KIT_CLAIMER_URL") is { Length: > 0 } cu ? cu : "http://127.0.0.1:8787").TrimEnd('/');
var workDir = Env("KIT_WORK_DIR", "/work");
var homeDir = Env("KIT_HOME_DIR", "/home/runner");
var runBin = Env("KIT_RUN_BIN", "/usr/local/bin/kit-run");
var retryMs = double.Parse(Env("KIT_POOL_RETRY_SECONDS", "10"), System.Globalization.CultureInfo.InvariantCulture) * 1000;

// umask 077, so the scratch files, and whatever a run creates, are the pool user's alone.
Umask(0x3F);
var tmp = Directory.CreateTempSubdirectory("kit-pool-").FullName;
using var http = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false }) { Timeout = Timeout.InfiniteTimeSpan };

try
{
    while (runsLeft > 0)
    {
        // The sidecar holds the pool token; asking it needs none. It answers 409 while the last claim is unreported.
        var (code, claimBody) = await Post("/next", null, 70);
        if (code == 204) continue;
        if (code != 200)
        {
            Console.Error.WriteLine($"kit-pool: claim answered {Show(code)}, retrying in {Retry}");
            await Task.Delay(TimeSpan.FromMilliseconds(retryMs));
            continue;
        }

        string[] f;
        try { f = ReadClaim(claimBody); }
        catch (JsonException)
        {
            Console.Error.WriteLine($"kit-pool: could not read the claim, retrying in {Retry}");
            await Task.Delay(TimeSpan.FromMilliseconds(retryMs));
            continue;
        }
        var (runId, runToken, runRepo, runTask, runBase, runModel, runTurns, runStage, runSeconds, testCommand, testBranch, testSha) =
            (f[0], f[1], f[2], f[3], f[4], f[5], f[6], f[7], f[8], f[9], f[10], f[11]);

        runsLeft--;
        Console.WriteLine($"kit-pool: running {runId} on {runRepo}");

        var usageFile = Path.Combine(tmp, "usage.json");
        var failureFile = Path.Combine(tmp, "failure.txt");
        var bundlesFile = Path.Combine(tmp, "bundles.json");
        var costFile = Path.Combine(tmp, "cost.json");

        // A run never sees the pool credential: it is not in this container at all.
        var psi = new ProcessStartInfo(runBin) { UseShellExecute = false };
        psi.Environment["KIT_RUN_ID"] = runId;
        psi.Environment["KIT_RUN_TOKEN"] = runToken;
        psi.Environment["KIT_REPO"] = runRepo;
        psi.Environment["KIT_TASK"] = runTask;
        psi.Environment["KIT_BASE_BRANCH"] = runBase;
        psi.Environment["KIT_MODEL"] = runModel;
        psi.Environment["KIT_USAGE_FILE"] = usageFile;
        psi.Environment["KIT_FAILURE_FILE"] = failureFile;
        psi.Environment["KIT_BUNDLES_FILE"] = bundlesFile;
        psi.Environment["KIT_COST_FILE"] = costFile;
        // BEH-ORCH-5, BEH-ORCH-12, BEH-ORCH-17: a stage's turn limit, its name and its time limit, only when the claim
        // has them; a run started by hand has none, so kit-run's own defaults apply.
        if (runTurns.Length > 0) psi.Environment["KIT_MAX_TURNS"] = runTurns;
        if (runStage.Length > 0) psi.Environment["KIT_STAGE"] = runStage;
        if (runSeconds.Length > 0) psi.Environment["KIT_RUN_MAX_SECONDS"] = runSeconds;
        // BEH-ORCH-18 slice 2: a test run of a project that names its suite runs that command, with no model call.
        if (testCommand.Length > 0)
        {
            psi.Environment["KIT_TEST_COMMAND"] = testCommand;
            psi.Environment["KIT_TEST_BRANCH"] = testBranch;
            psi.Environment["KIT_TEST_SHA"] = testSha;
        }

        var status = RunIt(psi);
        Clean();

        var outcome = status == 0 ? "finished" : "failed";
        Console.WriteLine($"kit-pool: {runId} {outcome} (exit {status})");

        // A failed run says which step failed (the run writes "<step> exit <code>"); if it wrote nothing, only its status is known.
        var failure = "";
        if (outcome == "failed")
        {
            failure = FirstLine(failureFile);
            if (failure.Length == 0) failure = $"run exit {status}";
        }

        // The usage (only written for a run on the subscription) and the bundles (only a triage pushes any) go with the
        // report. If Kit refuses it, the run is reported again without the usage, then with the status alone: ending
        // the run matters more than counting it, and its bundles matter more than its count.
        var bodies = Bodies(outcome, failure, usageFile, bundlesFile, costFile);
        foreach (var p in new[] { usageFile, bundlesFile, failureFile, costFile }) TryDelete(p);
        var reported = 0;
        foreach (var body in bodies)
        {
            // pool.sh says "sending less" only after an answer; a failed call (000) has no answer to name.
            if (reported != 0) Console.Error.WriteLine($"kit-pool: Kit answered {reported} to {runId}'s report, sending less");
            reported = (await Post("/finished", body, 40)).Code;
            if (reported == 200) break;
        }
        if (reported != 200) Console.Error.WriteLine($"kit-pool: could not report {runId} to Kit ({Show(reported)})");
        runToken = "";
    }
    return 0;
}
finally
{
    try { Directory.Delete(tmp, recursive: true); } catch { }
}

static string Env(string name, string fallback) =>
    Environment.GetEnvironmentVariable(name) is { Length: > 0 } v ? v : fallback;

// curl's %{http_code} is three digits, and 000 when nothing was answered.
static string Show(int code) => code.ToString("000");

[DllImport("libc", EntryPoint = "umask")]
static extern uint Umask(uint mask);

// Empties the scratch disks' contents, never the mount points themselves. A link is removed, never followed.
void Clean()
{
    foreach (var dir in new[] { workDir, homeDir })
    {
        try
        {
            foreach (var entry in new DirectoryInfo(dir).EnumerateFileSystemInfos())
            {
                try
                {
                    if (entry is DirectoryInfo d && d.LinkTarget is null) d.Delete(recursive: true);
                    else entry.Delete();
                }
                catch { }
            }
        }
        catch { }
    }
}

static void TryDelete(string path)
{
    try { File.Delete(path); } catch { }
}

// What bash does with `exec` in a subshell: the run's own exit status, 127 when there is no such program and 126 when
// it cannot be run, and 128+n when a signal ended it (Process reports that the same way).
static int RunIt(ProcessStartInfo psi)
{
    try
    {
        using var p = Process.Start(psi)!;
        p.WaitForExit();
        return p.ExitCode;
    }
    catch (Win32Exception e)
    {
        Console.Error.WriteLine($"kit-pool: {psi.FileName}: {e.Message}");
        return e.NativeErrorCode == 2 ? 127 : 126;
    }
}

async Task<(int Code, string Body)> Post(string path, byte[]? body, int maxSeconds)
{
    try
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(maxSeconds));
        using var req = new HttpRequestMessage(HttpMethod.Post, claimer + path);
        if (body is not null)
        {
            req.Content = new ByteArrayContent(body);
            req.Content.Headers.TryAddWithoutValidation("content-type", "application/json");
        }
        using var res = await http.SendAsync(req, cts.Token);
        var text = await res.Content.ReadAsStringAsync(cts.Token);
        return ((int)res.StatusCode, text);
    }
    catch (Exception)
    {
        // Anything that stops an answer arriving (refused, reset, timed out, an address curl would not take) is curl's 000.
        return (0, "");
    }
}

// The twelve fields pool.sh reads with `read -r -d ''`, in its order. A field is a string as JS would write it
// (a missing or null one is empty), and `read` with the default IFS drops a field's leading and trailing blanks.
// A claim that is not an object has none of them; one that is null is unreadable, as `c[k]` throws in node.
static string[] ReadClaim(string text)
{
    string[] keys = ["id", "token", "repo", "task", "baseBranch", "model", "maxTurns", "stage", "maxSeconds", "testCommand", "testBranch", "testSha"];
    using var doc = JsonDocument.Parse(text);
    var root = doc.RootElement;
    if (root.ValueKind == JsonValueKind.Null) throw new JsonException("claim is null");
    return keys.Select(k =>
        root.ValueKind == JsonValueKind.Object && root.TryGetProperty(k, out var v) ? Field(v).Trim(' ', '\t', '\n') : "").ToArray();
}

static string Field(JsonElement v) => v.ValueKind switch
{
    JsonValueKind.String => v.GetString()!,
    JsonValueKind.Number => v.TryGetInt64(out var n) ? n.ToString() : v.GetDouble().ToString("R", System.Globalization.CultureInfo.InvariantCulture),
    JsonValueKind.True => "true",
    JsonValueKind.False => "false",
    JsonValueKind.Null or JsonValueKind.Undefined => "",
    _ => v.GetRawText(),
};

// `head -c 100 | head -n 1`: the first line of the first hundred bytes; none when the file is missing.
static string FirstLine(string file)
{
    try
    {
        using var s = File.OpenRead(file);
        var buf = new byte[100];
        var n = s.Read(buf, 0, buf.Length);
        var text = Encoding.UTF8.GetString(buf, 0, n);
        var nl = text.IndexOf('\n');
        return nl < 0 ? text : text[..nl];
    }
    catch { return ""; }
}

// Body 1 is everything, body 2 has no usage (but the reported cost: counting that matters, BEH-COST-1) and body 3 is
// the status alone; one the same as the one before it is skipped. A file the run did not write, or wrote unreadably, is left out.
static List<byte[]> Bodies(string status, string failure, string usageFile, string bundlesFile, string costFile)
{
    using var usage = Read(usageFile);
    using var bundles = Read(bundlesFile);
    using var cost = Read(costFile);
    double? costUsd = cost is { RootElement.ValueKind: JsonValueKind.Number } ? cost.RootElement.GetDouble() : null;

    byte[] Make(bool withUsage, bool full)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            w.WriteStartObject();
            w.WriteString("status", status);
            if (full)
            {
                if (withUsage && usage is not null) { w.WritePropertyName("usage"); usage.RootElement.WriteTo(w); }
                if (costUsd is { } c) w.WriteNumber("costUsd", c);
                if (bundles is not null) { w.WritePropertyName("bundles"); bundles.RootElement.WriteTo(w); }
                if (failure.Length > 0) w.WriteString("failure", failure);
            }
            w.WriteEndObject();
        }
        return ms.ToArray();
    }

    List<byte[]> all = [Make(true, true), Make(false, true), Make(false, false)];
    var kept = new List<byte[]>();
    for (var i = 0; i < all.Count; i++)
        if (i == 0 || !all[i].AsSpan().SequenceEqual(all[i - 1])) kept.Add(all[i]);
    return kept;
}

static JsonDocument? Read(string file)
{
    try { return JsonDocument.Parse(File.ReadAllBytes(file)); }
    catch { return null; }
}
