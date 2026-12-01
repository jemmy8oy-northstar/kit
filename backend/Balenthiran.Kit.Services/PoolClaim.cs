namespace Balenthiran.Kit.Services;

/// <summary>
/// What a runner is handed by <c>POST /api/runs/claim</c>: the run, its token (shown to the runner once), and the work.
/// <paramref name="Stage"/> is the pipeline stage the run is for (BEH-ORCH-9; "test" is checked by the runner itself, BEH-ORCH-12); null for a run started by hand.
/// <paramref name="MaxSeconds"/> is the run's time limit (BEH-ORCH-17); null means the runner keeps its own.
/// <paramref name="TestCommand"/>, <paramref name="TestBranch"/> and <paramref name="TestSha"/> (BEH-ORCH-18 slice 2) are set together, on a test
/// run of a project with a <c># kit:test</c> line: the runner checks out <paramref name="TestSha"/> from <paramref name="TestBranch"/> and runs the
/// command, with no model call. A runner older than this ignores them and runs <paramref name="Task"/>, which still says everything.
/// </summary>
public sealed record PoolClaim(string Id, string Token, string Repo, string Task, string? BaseBranch, string Model, int? MaxTurns = null, string? Stage = null, int? MaxSeconds = null,
    string? TestCommand = null, string? TestBranch = null, string? TestSha = null);

/// <summary>BEH-ORCH-18 slice 2: the suite a test run runs as a command (<see cref="TestDirective"/>), and the branch and commit it runs it at.</summary>
public sealed record TestCommand(string Command, string Branch, string Sha);
