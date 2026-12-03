using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Balenthiran.Kit.Abstractions.DataModels;
using Balenthiran.Kit.Abstractions.Exceptions;
using Balenthiran.Kit.Abstractions.Services;
using Balenthiran.Kit.DataModels.Models;
using Balenthiran.Kit.Database;

namespace Balenthiran.Kit.Services;

/// <summary>
/// Ported from <c>ui.js</c>'s <c>route()</c> — the READ half. Everything under
/// <c>/api</c> answers JSON to the end, its 404 included: falling back to a page
/// would hand a broken fetch HTML and report it as a parse error three layers away.
///
/// Everything else is the built UI (<see cref="IUiBundle"/>).
///
/// Every POST passes <c>write()</c>'s gates in its order — the CSRF Origin check, sign-in
/// and sign-out, the lock (a session when a password is set, else a loopback bind), the
/// route, the app, the body — then the edit, and git write-back when it is switched on.
/// </summary>
/// <param name="password"><c>KIT_PASSWORD</c>, or null.</param>
/// <param name="host">The address the server is bound to: with no password, writes are served only on loopback.</param>
/// <param name="secure">Set the cookie's <c>Secure</c> flag (an https public origin).</param>
/// <param name="git">Write-back (<c>--git</c>); off when not given, as <c>ui.js</c> without the flag.</param>
/// <param name="deployed">A public origin is configured (<c>KIT_PUBLIC_ORIGIN</c>): with write-back off, a write says the edit is on the server's disk only.</param>
/// <param name="offReason">Why the entrypoint left write-back off (<c>KIT_GIT_OFF_REASON</c>, kit#233), appended to the deployed warning.</param>
/// <param name="pulls">Commit's door to <c>dev</c> (kit#155): proposes the edits branch as a pull request. None means Commit says so.</param>
/// <param name="head">The branch every edit is pushed to (<c>KIT_GIT_BRANCH</c>, <c>kit/hosted</c> when deployed) — Commit's pull request is FROM it.</param>
/// <param name="baseBranch">What Commit proposes the edits INTO: <c>KIT_GIT_BASE</c>, default <c>dev</c>, the branch the entrypoint starts <paramref name="head"/> from.</param>
/// <param name="pending">Reads what <paramref name="head"/> holds that <paramref name="baseBranch"/> lacks (BEH-COMMIT-5). None means nothing is listed.</param>
/// <param name="users">Early-access accounts (BEH-USERS-1). None means accounts are off: the operator's password is the only way in, as before.</param>
/// <param name="operatorName">The user name the operator signs in with when accounts are on; his password stays <c>KIT_PASSWORD</c>.</param>
/// <param name="github">How a user connects their GitHub (BEH-USERS-1). None means they cannot yet: the session offers no install link.</param>
/// <param name="notifications">The agent's feed (BEH-NOTIFY-1). None means none is configured, and the page says so.</param>
/// <param name="pushStore">Where phones' push subscriptions are kept (BEH-NOTIFY-3). None, or no <paramref name="pushPublicKey"/>, means push is not switched on.</param>
/// <param name="pushPublicKey">The VAPID public key from the optional <c>kit-push</c> secret, which the browser subscribes with.</param>
/// <param name="userProjects">Reads a user's projects from their own GitHub (BEH-USERS-2). None means a user's list stays empty.</param>
/// <param name="userMemory">What Kit remembers about each user (BEH-USERS-4). None means it is kept in memory only.</param>
/// <param name="triage">The spec agent an Inbox card is talked through with (BEH-SPECAGENT-4). None means the optional <c>kit-anthropic</c> key is not set, and the Inbox offers no chat.</param>
/// <param name="triageLimit">How many spec-agent replies this server makes a day, the spend cap (<c>KIT_TRIAGE_DAILY_LIMIT</c>).</param>
/// <param name="runStore">Where a user's agent runs are recorded (BEH-USERS-9). None means they are kept in memory only.</param>
/// <param name="runLauncher">What starts a run (BEH-USERS-9). None means no runner is configured and a run stays queued.</param>
/// <param name="agentRunCap">What one run may spend, USD (<c>KIT_AGENT_RUN_CAP_USD</c>); the model proxy enforces it, the list shows it.</param>
/// <param name="runnerPool">The runner pool (BEH-USERS-9), when <c>KIT_RUNNER_POOL_TOKEN</c> is set: a run started with a repo and a task is queued here for a pod to claim. None means the launcher alone starts runs.</param>
/// <param name="pipeline">The agent pipeline (BEH-ORCH-3), when <c>KIT_PIPELINE</c> is on: a note or a behaviour request queues a triage run. None means a note starts nothing.</param>
/// <param name="collaborators">Who works on each of the operator's repos (BEH-USERS-15). None means no project of his is shared, as before.</param>
public sealed partial class KitRouter(
    ICorpusDirectory corpora,
    IProjectViewer viewer,
    IUiBundle bundle,
    string? password,
    IOriginPolicy? origins = null,
    ISessionStore? sessions = null,
    ISignInThrottle? throttle = null,
    string host = "127.0.0.1",
    bool secure = false,
    ICorpusWriter? writer = null,
    IGitStore? git = null,
    bool deployed = false,
    IPullRequestOpener? pulls = null,
    string? head = null,
    string baseBranch = "dev",
    TimeProvider? clock = null,
    IPendingEditsReader? pending = null,
    ICompletionReader? completions = null,
    string? offReason = null,
    IActivityReader? activity = null,
    IUserStore? users = null,
    string operatorName = KitRouter.DefaultOperator,
    IGitHubConnect? github = null,
    INotificationReader? notifications = null,
    IPushStore? pushStore = null,
    string? pushPublicKey = null,
    IUserProjects? userProjects = null,
    IUserMemoryStore? userMemory = null,
    ITriageChat? triage = null,
    int triageLimit = KitRouter.DefaultTriageLimit,
    IAgentRunStore? runStore = null,
    IAgentRunLauncher? runLauncher = null,
    decimal agentRunCap = AgentProxy.DefaultCapUsd,
    RunnerPool? runnerPool = null,
    Pipeline? pipeline = null,
    string? botReadToken = null,
    IRepoCollaborators? collaborators = null) : IKitRouter
{
    private const string Cookie = "kit_session";

    // BEH-ORCH-6: with KIT_BOT_READ_TOKEN set, a GET bearing it is read as the operator. It is
    // admitted as a session value only this process knows, so it can never arrive in a Cookie header.
    private readonly byte[]? botRead = string.IsNullOrWhiteSpace(botReadToken) ? null : Encoding.UTF8.GetBytes(botReadToken.Trim());

    private readonly string botSession = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));

    // `auth.enabled()`: a password that is more than JavaScript whitespace.
    private readonly bool lockRequired = password is not null && password.Trim(CorpusParser.WsChars).Length > 0;

    private readonly IOriginPolicy origins = origins ?? new OriginPolicy(new UrlParser(), null);

    private readonly ICorpusWriter writer = writer ?? new CorpusWriter(new CorpusParser());

    private readonly IGitStore git = git ?? new GitStore(enabled: false);

    private readonly ICompletionReader completions = completions ?? new CompletionReader(corpora, new GitCorpusHistory());

    private readonly IActivityReader activity = activity ?? new ActivityReader(corpora, new GitCorpusHistory());

    private readonly INotificationReader notifications = notifications ?? new NotificationReader(null, null);

    private readonly IUserMemoryStore userMemory = userMemory ?? new MemoryUserMemoryStore();

    private readonly IAgentRunStore agentRuns = runStore ?? new MemoryAgentRunStore();

    private readonly IAgentRunLauncher agentLauncher = runLauncher ?? new NoRunnerLauncher();

    private static readonly Regex Api = new(@"^/api(/|\z)", RegexOptions.Compiled);
    // Owner and repo as GitHub spells them, so nothing else reaches the API path it is put into.
    private static readonly Regex GitHubHealthRoute = new(@"^/api/github/([A-Za-z0-9._-]+)/([A-Za-z0-9._-]+)/health\z", RegexOptions.Compiled);
    private static readonly Regex OneProject = new(@"^/api/projects/([^/]+)\z", RegexOptions.Compiled);
    private static readonly Regex Bindings = new(@"^/api/projects/([^/]+)/bindings\z", RegexOptions.Compiled);
    private static readonly Regex NotesRoute = new(@"^/api/projects/([^/]+)/notes\z", RegexOptions.Compiled);
    private static readonly Regex PendingRoute = new(@"^/api/projects/([^/]+)/pending\z", RegexOptions.Compiled);
    private static readonly Regex HistoryRoute = new(@"^/api/projects/([^/]+)/history\z", RegexOptions.Compiled);
    private static readonly Regex NoteAction = new(@"^/api/projects/([^/]+)/notes/(reply|dismiss)\z", RegexOptions.Compiled);
    private static readonly Regex ScheduleRoute = new(@"^/api/projects/([^/]+)/schedule\z", RegexOptions.Compiled);
    private static readonly Regex PromoteRoute = new(@"^/api/projects/([^/]+)/promote\z", RegexOptions.Compiled);
    private static readonly Regex PipelineRoute = new(@"^/api/projects/([^/]+)/pipeline\z", RegexOptions.Compiled);
    private static readonly Regex TriageRoute = new(@"^/api/projects/([^/]+)/triage\z", RegexOptions.Compiled);
    private static readonly Regex ChatRoute = new(@"^/api/projects/([^/]+)/chat\z", RegexOptions.Compiled);
    private static readonly Regex GoalRoute = new(@"^/api/projects/([^/]+)/goal\z", RegexOptions.Compiled);
    private static readonly Regex ConflictsRoute = new(@"^/api/projects/([^/]+)/conflicts\z", RegexOptions.Compiled);
    private static readonly Regex DepthRoute = new(@"^/api/projects/([^/]+)/depth\z", RegexOptions.Compiled);
    private static readonly Regex ReviewRoute = new(@"^/api/projects/([^/]+)/review\z", RegexOptions.Compiled);

    private static readonly Regex SecurityRoute = new(@"^/api/projects/([^/]+)/security\z", RegexOptions.Compiled);
    // BEH-ARCH-1 slice B1: a decision is adjudicated exactly as a behaviour is, at its own address.
    private static readonly Regex DecisionReview = new(@"^/api/projects/([^/]+)/decisions/([^/]+)/review\z", RegexOptions.Compiled);
    private static readonly Regex Behaviours =new(@"^/api/projects/([^/]+)/behaviours(?:/([^/]+)/(steps|review|remove|title|paused|priority)(?:/([^/]+))?)?\z", RegexOptions.Compiled);

    /// <inheritdoc />
    public IKitResponse Route(string method, string pathname, string? cookie = null, string? origin = null, JsonElement? body = null, string? bearer = null)
    {
        // BEH-ORCH-6: reads only. A session cookie that is valid wins; otherwise a matching bearer reads as the operator.
        if (method == "GET" && botRead is not null && UserOf(cookie) is null && BotBearer(bearer))
        {
            cookie = $"{Cookie}={botSession}";
        }

        if (method == "POST")
        {
            try
            {
                return Write(pathname, cookie, origin, body);
            }
            catch (NotWritableException e)
            {
                // A project read from a repository this Kit has no clone of: nothing was written, and
                // the sentence says why. Caught here rather than per route, so every write answers alike.
                return Json(409, new ApiError { Error = e.ErrorCode, Reason = e.Message });
            }
        }

        if (method != "GET")
        {
            return Json(405, new ApiError
            {
                Error = "method-not-allowed",
                Reason = $"this server serves GET and POST; {method} reaches no handler",
                Allow = "GET, POST",
            });
        }

        if (!Api.IsMatch(pathname))
        {
            return bundle.Serve(pathname);
        }

        if (pathname == "/api/health")
        {
            return Json(200, new Health { Ok = true });
        }

        // Readable without a session: it reveals only whether a lock exists.
        if (pathname == "/api/session")
        {
            return Json(200, SessionOf(cookie));
        }

        // BEH-USERS-4: one process for every user, so it needs no session: the repo it comes from is public.
        if (pathname == "/api/process")
        {
            return Process();
        }

        // BEH-SETTINGS-5: how busy the agent is when nothing is asked of it; open, as the agent reads it signed out (kit#795).
        if (pathname == "/api/settings/idle")
        {
            var order = corpora.Corpora().Contains(IdleDirective.App, StringComparer.Ordinal)
                ? IdleDirective.ReadOrder(corpora.ReadText(IdleDirective.App))
                : [IdleDirective.Default];
            return Json(200, new IdleSetting { Idle = order.Count > 0 ? order[0] : "idle", Order = order });
        }

        // BEH-GATE-H1 (kit#795): his words, "none of kit should be accessible to anyone that's not
        // signed in". Every read below needs a session, before anything is looked up, so a stranger
        // learns nothing, not even which projects exist.
        if (SignedOut(cookie))
        {
            return Json(401, new ApiError
            {
                Error = "not-signed-in",
                Reason = "Kit is served only to a signed-in session (or to loopback on a Kit with no password)",
            });
        }

        // BEH-USERS-4: the signed-in user's own memory; the id comes from the session, never the request.
        if (pathname == "/api/me/memory")
        {
            return MemoryRead(cookie);
        }

        // BEH-USERS-9: the operator's runs, with what each has cost.
        if (pathname == "/api/runs")
        {
            return RunsList(cookie);
        }

        // BEH-ORCH-9: the pipeline's work items, for the operator only, as runs are.
        if (pathname == "/api/pipeline")
        {
            return PipelineList(cookie);
        }

        // BEH-VIS-1, BEH-VIS-2: the run page's data (running agents, finished items with stage costs), for the operator only.
        if (pathname == "/api/runs/visibility")
        {
            return RunVisibilityView(cookie);
        }

        // BEH-ORCH-16: a project's tickets and their comment threads, for the operator only, as the pipeline is.
        if (TicketsRoute.Match(pathname) is { Success: true } tickets)
        {
            return TicketList(cookie, tickets.Groups[1].Value);
        }

        if (pathname == "/api/projects")
        {
            // BEH-USERS-8: a user's list holds their own projects, and every project this Kit
            // serves is the operator's, so theirs is empty (BEH-USERS-2 adds what their GitHub holds).
            // BEH-SETTINGS-3: the operator keeps the board's projects and gains his personal GitHub's.
            // BEH-USERS-15: plus each of his projects GitHub says they are a collaborator on.
            return IsOtherUser(cookie)
                ? UsersProjects(UserOf(cookie)!, SharedProjects(UserOf(cookie)!))
                : UsersProjects(UserOf(cookie), corpora.Corpora().Select(viewer.Summary).ToList());
        }

        // BEH-SETTINGS-7: when he last asked the agent to wake; a read like the rest.
        if (pathname == "/api/settings/wake")
        {
            return Json(200, new WakeSetting
            {
                Requested = corpora.Corpora().Contains(WakeDirective.App, StringComparer.Ordinal)
                    ? WakeDirective.Read(corpora.ReadText(WakeDirective.App))
                    : null,
            });
        }

        // BEH-FLAGS-1/2: Kit's features switched on and off for him and for testers; a read like the rest.
        if (pathname == "/api/settings/features")
        {
            return Json(200, FeaturesFor(cookie));
        }

        // BEH-ACTIVITY-1: recent commits across every project.
        if (pathname == "/api/activity")
        {
            return Json(200, IsOtherUser(cookie) ? new ActivityFeed { Entries = [], NoHistory = [] } : activity.Recent());
        }

        // BEH-NOTIFY-1: the agent's messages. A user's feed is empty (BEH-USERS-8).
        if (pathname is "/api/notifications" or "/api/push" or "/api/triage")
        {
            // BEH-NOTIFY-3: whether this Kit can push to his phone, behind the same gate as the feed it announces.
            if (pathname == "/api/push")
            {
                return PushState(cookie);
            }

            // BEH-SPECAGENT-4: whether the Inbox can talk a card through, behind the same gate.
            if (pathname == "/api/triage")
            {
                return TriageState(cookie);
            }

            return Json(200, IsOtherUser(cookie) ? new NotificationFeed { Entries = [] } : notifications.Recent());
        }

        // BEH-USERS-8 (kit#795): every project this Kit serves is the operator's, so another user is
        // refused each per-project read before it is looked up, and learns nothing of which exist.
        // BEH-USERS-15: unless GitHub says they are a collaborator on that project's repo.
        if (IsProjectRead(pathname) && IsOtherUser(cookie) && !IsSharedRead(pathname, UserOf(cookie)!))
        {
            return Json(403, new ApiError { Error = "not-yours", Reason = "this project is not in your GitHub" });
        }

        // BEH-LOVABLE-1: the signed-in user's own repos that Lovable has synced and Kit has no corpus for.
        if (pathname == "/api/github/lovable-repos")
        {
            return LovableReposOf(UserOf(cookie));
        }

        // BEH-WELCOME-1: the test health of a repo in the signed-in user's own GitHub.
        var health = GitHubHealthRoute.Match(pathname);
        if (health.Success)
        {
            return UserProjectHealthOf(UserOf(cookie), health.Groups[1].Value, health.Groups[2].Value);
        }

        var match = OneProject.Match(pathname);
        if (match.Success)
        {
            // Decoded FIRST, so an encoded traversal is compared as the string it
            // decodes to — and then only ever looked up, never joined to a path.
            if (DecodeUriComponent(match.Groups[1].Value) is not { } app)
            {
                return Json(400, new ApiError { Error = "bad-request", Reason = "the app name is not valid percent-encoding" });
            }

            var known = corpora.Corpora();
            if (!known.Contains(app, StringComparer.Ordinal))
            {
                return Json(404, new ApiError { Error = "no-such-project", Reason = $"no corpus named '{app}'", Known = known.ToList() });
            }

            try
            {
                return Json(200, viewer.View(app));
            }
            catch (ProjectionFailedException e)
            {
                // A reason, never a stack: the stack names paths inside the pod.
                return Json(500, new ApiError { Error = "projection-failed", Reason = e.Message });
            }
        }

        // kit#118: the open notes, apart from the project view so its shape (and its goldens) stay put.
        var notes = NotesRoute.Match(pathname);
        if (notes.Success)
        {
            if (DecodeUriComponent(notes.Groups[1].Value) is not { } app)
            {
                return Json(400, new ApiError { Error = "bad-request", Reason = "the app name is not valid percent-encoding" });
            }

            var known = corpora.Corpora();
            return known.Contains(app, StringComparer.Ordinal)
                ? Json(200, new NoteList { App = app, File = corpora.RelativeNotesPath(app), Notes = TriagedNotes(app) })
                : Json(404, new ApiError { Error = "no-such-project", Reason = $"no corpus named '{app}'", Known = known.ToList() });
        }

        // BEH-COMMIT-5: this project's edits that have not reached the base, and the pull request
        // they wait in. A read like the rest, so it is gated as the project is (BEH-GATE-H1).
        var pm = PendingRoute.Match(pathname);
        if (pm.Success)
        {
            if (DecodeUriComponent(pm.Groups[1].Value) is not { } app)
            {
                return Json(400, new ApiError { Error = "bad-request", Reason = "the app name is not valid percent-encoding" });
            }

            var known = corpora.Corpora();
            return known.Contains(app, StringComparer.Ordinal)
                ? Json(200, Pending(app))
                : Json(404, new ApiError { Error = "no-such-project", Reason = $"no corpus named '{app}'", Known = known.ToList() });
        }

        // BEH-SCHED-1..3: a route of its own for the same reason as the notes.
        var schedule = ScheduleRoute.Match(pathname);
        if (schedule.Success)
        {
            if (DecodeUriComponent(schedule.Groups[1].Value) is not { } app)
            {
                return Json(400, new ApiError { Error = "bad-request", Reason = "the app name is not valid percent-encoding" });
            }

            var known = corpora.Corpora();
            if (!known.Contains(app, StringComparer.Ordinal))
            {
                return Json(404, new ApiError { Error = "no-such-project", Reason = $"no corpus named '{app}'", Known = known.ToList() });
            }

            try
            {
                return Json(200, ScheduleOf(app));
            }
            catch (ProjectionFailedException e)
            {
                return Json(500, new ApiError { Error = "projection-failed", Reason = e.Message });
            }
        }

        // BEH-BOARD-4: when each built behaviour was completed, apart from the project view as the
        // notes are — a history that cannot be read costs the board its order, never its cards.
        var history = HistoryRoute.Match(pathname);
        if (history.Success)
        {
            if (DecodeUriComponent(history.Groups[1].Value) is not { } app)
            {
                return Json(400, new ApiError { Error = "bad-request", Reason = "the app name is not valid percent-encoding" });
            }

            var known = corpora.Corpora();
            return known.Contains(app, StringComparer.Ordinal)
                ? Json(200, completions.For(app))
                : Json(404, new ApiError { Error = "no-such-project", Reason = $"no corpus named '{app}'", Known = known.ToList() });
        }

        return Json(404, new ApiError { Error = "no-such-route", Reason = $"nothing is served at {pathname}" });
    }

    /// <summary>
    /// The caller is no one in particular: no session on a locked Kit, or not loopback on one with
    /// no password. The same test the agent's feed and every write use.
    /// </summary>
    private bool SignedOut(string? cookie) => lockRequired ? UserOf(cookie) is null : !OriginPolicy.IsLoopback(host);

    /// <summary>A per-project GET, whatever app it names, even one that does not decode.</summary>
    private static bool IsProjectRead(string pathname) =>
        new[] { OneProject, NotesRoute, PendingRoute, ScheduleRoute, HistoryRoute }.Any(route => route.IsMatch(pathname));

    /// <summary>
    /// The edits branch's commits for <paramref name="app"/> only, newest first, with the pull
    /// request they wait in. Off — write-back off, no edits branch, no reader — is an empty list
    /// with the reason, not an error: a page that lists nothing pending must still render.
    /// </summary>
    private PendingView Pending(string app)
    {
        // BEH-USERS-12: an app in its own repository waits on its own edits branch there, whatever the clone's write-back is set to.
        var own = corpora.OwnRepo(app);
        var from = own?.Branch ?? head;
        if (pending is null || (own is null && (!git.Enabled || string.IsNullOrEmpty(head))))
        {
            return new PendingView { App = app, Head = from, Base = baseBranch, Reason = "git write-back is off, so no edit is waiting on a branch" };
        }

        // Sync over async, as Commit does: the host has no synchronisation context to deadlock on.
        var all = pending.PendingAsync(from!, baseBranch, own?.Repository).GetAwaiter().GetResult();
        var mine = all.Edits.Where(e => string.Equals(e.App, app, StringComparison.Ordinal)).ToList();
        return new PendingView
        {
            App = app,
            Head = from,
            Base = baseBranch,
            Edits = mine,
            // The pull request carries every project's edits; it is only worth showing beside this one's.
            PullNumber = mine.Count > 0 ? all.PullNumber : null,
            PullUrl = mine.Count > 0 ? all.PullUrl : null,
            Reason = all.Reason,
        };
    }

    /// <summary><c>ui.js</c>'s <c>write()</c>, up to the write itself.</summary>
    private KitResponse Write(string pathname, string? cookie, string? origin, JsonElement? body)
    {
        // Rule 4 FIRST: the only gate that defends against a caller who is not the developer.
        if (origins.RefuseWrite(origin) is { } refused)
        {
            return Json(403, refused);
        }

        // Below the Origin check (else any page could run a guessing loop through his
        // browser) and above the lock (else the key is locked inside the box it opens).
        if (pathname is "/api/session" or "/api/session/end")
        {
            return Session(pathname, cookie, body);
        }

        // BEH-USERS-10: the other key, under the same Origin check and above the same lock.
        if (pathname == "/api/session/github")
        {
            return SignInWithGitHub(body);
        }

        // Exclusive on purpose: with a password the session decides and the bind address
        // is irrelevant — there is no "loopback, so allow" while a password is set.
        if (lockRequired)
        {
            if (UserOf(cookie) is not { } who)
            {
                return Json(401, new ApiError
                {
                    Error = "not-signed-in",
                    Reason = "this Kit is password-protected and this request carries no valid session. POST the password to /api/session first.",
                });
            }

            // A user's own account is theirs to change; every other write is to a project.
            if (pathname is "/api/users" or "/api/session/password")
            {
                return Account(pathname, who, body);
            }

            if (pathname == "/api/github/connected")
            {
                return ConnectGitHub(who, cookie, body);
            }

            // BEH-USERS-4: a user's memory is theirs to write, whoever they are.
            if (pathname == "/api/me/memory")
            {
                return MemoryWrite(who, body);
            }

            // BEH-USERS-8: every project this Kit serves is the operator's, so only he writes, except
            // the few writes BEH-USERS-15 lets a collaborator on that project's repo make.
            if (who != ISessionStore.Operator)
            {
                return SharedWrite(pathname, who, body)
                    ?? Json(403, new ApiError { Error = "not-yours", Reason = "this project belongs to another user, so this session cannot change it" });
            }
        }
        else if (!OriginPolicy.IsLoopback(host))
        {
            return Json(403, new ApiError
            {
                Error = "not-loopback",
                Reason = $"writes are served only to loopback; this server is bound to {host}. "
                    + "docs/design/ui.md decision 1: Kit's UI is a local developer tool, and an "
                    + "unauthenticated write API on a routable interface is not that.",
            });
        }

        // No password: only loopback got this far, and the one person there is the operator.
        if (pathname == "/api/me/memory")
        {
            return MemoryWrite(ISessionStore.Operator, body);
        }

        // BEH-USERS-9: starting a run, behind the gate above (so the operator's alone); it writes no corpus.
        if (RunsRoute.Match(pathname) is { Success: true } runs)
        {
            return StartRun(lockRequired ? UserOf(cookie)! : ISessionStore.Operator, runs.Groups[1].Value, body);
        }

        // BEH-ORCH-16 slice 3: his reply on a ticket, behind the same gate; it writes no corpus.
        if (TicketCommentRoute.Match(pathname) is { Success: true } reply)
        {
            return TicketReply(lockRequired ? UserOf(cookie)! : ISessionStore.Operator, reply.Groups[1].Value, reply.Groups[2].Value, body);
        }

        // Below the lock like every edit: proposing the edits to `dev` is a write in its own right.
        if (pathname == "/api/commit")
        {
            return Commit(body);
        }

        if (pathname.StartsWith("/api/push/", StringComparison.Ordinal))
        {
            return PushWrite(pathname, body);
        }

        if (pathname == "/api/settings/idle")
        {
            lock (writeGate)
            {
                return SetIdle(body);
            }
        }

        if (pathname == "/api/settings/wake")
        {
            lock (writeGate)
            {
                return SetWake();
            }
        }

        if (pathname == "/api/settings/features")
        {
            lock (writeGate)
            {
                return SetSwitch(body);
            }
        }

        var bm = Bindings.Match(pathname);
        var nm = NotesRoute.Match(pathname);
        var na = NoteAction.Match(pathname);
        var sm = ScheduleRoute.Match(pathname);
        var pm = PromoteRoute.Match(pathname);
        var dm = DecisionReview.Match(pathname);
        var gm = GoalRoute.Match(pathname);
        var tm = TriageRoute.Match(pathname);
        var cm = ChatRoute.Match(pathname);
        var km = ConflictsRoute.Match(pathname);
        var xm = DepthRoute.Match(pathname);
        var wm = PipelineRoute.Match(pathname);
        var rm = ReviewRoute.Match(pathname);
        var secm = SecurityRoute.Match(pathname);
        var m = secm.Success ? secm : rm.Success ? rm : bm.Success ? bm : nm.Success ? nm : na.Success ? na : sm.Success ? sm : pm.Success ? pm : wm.Success ? wm : gm.Success ? gm : km.Success ? km : xm.Success ? xm : dm.Success ? dm : tm.Success ? tm : cm.Success ? cm : Behaviours.Match(pathname);
        if (!m.Success)
        {
            return Json(404, new ApiError { Error = "no-such-route", Reason = $"nothing accepts a POST at {pathname}" });
        }

        if (DecodeUriComponent(m.Groups[1].Value) is not { } app)
        {
            return Json(400, new ApiError { Error = "bad-request", Reason = "the app name is not valid percent-encoding" });
        }

        // Rule 3: looked UP in the listing, never joined to a path.
        var known = corpora.Corpora();
        if (!known.Contains(app, StringComparer.Ordinal))
        {
            return Json(404, new ApiError { Error = "no-such-project", Reason = $"no corpus named '{app}'", Known = known.ToList() });
        }

        // `!body || typeof body !== 'object'`: an object or an array; null and scalars are not.
        if (body is not { ValueKind: JsonValueKind.Object or JsonValueKind.Array })
        {
            return Json(400, new ApiError { Error = "bad-request", Reason = "the body must be a JSON object" });
        }

        var b = body.Value;

        // BEH-SPECAGENT-4: a chat turn writes nothing, so it does not hold the edit lock while the model thinks.
        if (tm.Success)
        {
            return TriageTurn(app, b);
        }

        // BEH-CHAT-1: the Chat page's turn, the same: it writes nothing.
        if (cm.Success)
        {
            return ChatTurn(app, b);
        }

        // ONE edit at a time: read the file, write it, commit, push. Kestrel serves requests in
        // parallel, where ui.js never could (one thread, synchronous git), so two edits at once
        // would race on the same corpus text and on git's index lock (kit#165).
        lock (writeGate)
        {
            return bm.Success ? Bind(app, b)
                : nm.Success ? LeaveNote(app, b)
                : na.Success ? ActOnNote(app, na.Groups[2].Value, b)
                : sm.Success ? Reschedule(app, b)
                : pm.Success ? SetPromote(app, b)
                : wm.Success ? SetPipeline(app, b)
                : gm.Success ? SetGoal(app, b)
                : km.Success ? SetConflictMode(app, b)
                : xm.Success ? SetDepth(app, b)
                : secm.Success ? SetSecurity(app, b)
                : rm.Success ? SetReviewCadence(app, b)
                : dm.Success ? ReviewDecision(app, dm.Groups[2].Value, b)
                : Edit(app, m, b);
        }
    }

    private readonly object writeGate = new();

    /// <inheritdoc />
    public IGitWriteBack CatchUp(string dir)
    {
        // Behind the edits' own lock (BEH-COMMIT-6): a merge that touched the working tree between
        // an edit's write and its commit would be committed as part of the edit, or break it.
        lock (writeGate)
        {
            return git.CatchUp(dir);
        }
    }

    /// <summary>BEH-BOARD-26: a pause asks again in 14 days, counted server-side from today (UTC).</summary>
    private string PausedUntil() =>
        DateOnly.FromDateTime((clock ?? TimeProvider.System).GetUtcNow().UtcDateTime).AddDays(14).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// BEH-ARCH-1 slice B1: approve, deny or reset an architecture decision. The same body as a
    /// behaviour's review, the same lock, write and commit path (<see cref="GitOutcome"/>) — only
    /// the writer method differs, and it rewrites only that decision's review line.
    /// </summary>
    private KitResponse ReviewDecision(string app, string rawId, JsonElement body)
    {
        if (DecodeUriComponent(rawId) is not { } id)
        {
            return Json(400, new ApiError { Error = "bad-request", Reason = "the decision id is not valid percent-encoding" });
        }

        if (TypeError(body, ReviewFields) is { } wrongType)
        {
            return Json(400, new ApiError { Error = "bad-request", Reason = wrongType });
        }

        var result = writer.SetDecisionReview(corpora.ReadText(app), id, Str(body, "state")!, Str(body, "note"));
        if (!result.Ok)
        {
            return Json(409, new ApiError { Error = result.Error!, Reason = result.Reason!, Known = result.Known?.ToList() });
        }

        corpora.WriteText(app, result.Text!);
        return Json(200, GitOutcome(corpora.FullPath(app), $"adjudicate {id}", app, new WriteOutcome { App = app, Behaviour = id, File = corpora.RelativePath(app), Note = NotCommitted }));
    }

    /// <summary><c>write()</c> past its gates: create, add or replace a step, retitle, adjudicate, or remove.</summary>
    private KitResponse Edit(string app, Match m, JsonElement body, string? by = null)
    {
        var kind = m.Groups[3].Value;
        var review = kind == "review";
        var remove = kind == "remove";
        var title = kind == "title";
        var paused = kind == "paused";
        var priority = kind == "priority";

        // `steps/{n}` replaces step n (BEH-ACT-2); bare `steps` appends one. Nothing else takes an index.
        var update = m.Groups[4].Success;
        if (update && kind != "steps")
        {
            return Json(404, new ApiError { Error = "no-such-route", Reason = $"nothing accepts a POST at {m.Value}" });
        }

        var index = -1;
        if (update && !int.TryParse(m.Groups[4].Value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out index))
        {
            return Json(400, new ApiError { Error = "bad-request", Reason = "a step index is a whole number, counted from 0" });
        }

        var step = kind == "steps" && !update;

        // Decoded with a refusal, never a throw — in ui.js this once crashed the process.
        string? id;
        if (m.Groups[2].Success)
        {
            if (DecodeUriComponent(m.Groups[2].Value) is not { } decoded)
            {
                return Json(400, new ApiError { Error = "bad-request", Reason = "the behaviour id is not valid percent-encoding" });
            }

            id = decoded;
        }
        else
        {
            id = Field(body, "id") is { ValueKind: JsonValueKind.String } v ? v.GetString() : null;
        }

        // Removal takes no fields (the id is in the path): any property at all is refused, so a
        // client that thinks it can say more than "remove this" finds out rather than being ignored.
        if (remove && body.ValueKind == JsonValueKind.Object && body.EnumerateObject().Any())
        {
            return Json(400, new ApiError { Error = "bad-request", Reason = "removing a behaviour takes an empty body: the id is in the path" });
        }

        // BEH-BOARD-16: the one boolean body. It is named, not toggled, so a double press is a no-op.
        if (paused && Field(body, "paused") is not { ValueKind: JsonValueKind.True or JsonValueKind.False })
        {
            return Json(400, new ApiError { Error = "bad-request", Reason = "paused must be true or false" });
        }

        // The score is a whole number 1 (first) to 5; anything else is a bad request, not a corpus refusal.
        if (priority && !(Field(body, "priority") is { ValueKind: JsonValueKind.Number } n && n.TryGetInt32(out var score) && score is >= 1 and <= 5))
        {
            return Json(400, new ApiError { Error = "bad-request", Reason = "priority must be a whole number from 1 to 5" });
        }

        if (!remove && !paused && !priority && TypeError(body, review ? ReviewFields : title ? TitleFields : step || update ? StepFields : CreateFields) is { } wrongType)
        {
            return Json(400, new ApiError { Error = "bad-request", Reason = wrongType });
        }

        // BEH-USERS-15: a collaborator approves or denies, nothing else, and the review line names them.
        var reviewNote = Str(body, "note");
        if (review && by is not null)
        {
            if (Str(body, "state")?.Trim() is not ("approved" or "denied"))
            {
                return Json(403, new ApiError { Error = "not-yours", Reason = "a collaborator can approve or deny a card, nothing else" });
            }

            reviewNote = $"(by {by}, a collaborator)" + (string.IsNullOrWhiteSpace(reviewNote) ? "" : " " + reviewNote);
        }

        var text = corpora.ReadText(app);
        var result = remove
            ? writer.RemoveBehaviour(text, id!)
            : update
            ? writer.UpdateStep(text, id!, index, Str(body, "step")!)
            : paused
            ? writer.SetPaused(text, id!, Field(body, "paused")!.Value.GetBoolean(), PausedUntil())
            : priority
            ? writer.SetPriority(text, id!, Field(body, "priority")!.Value.GetInt32())
            : title
            ? writer.Retitle(text, id!, Str(body, "title")!)
            : review
            ? writer.SetReview(text, id!, Str(body, "state")!, reviewNote)
            : step
                ? writer.AddStep(text, id!, Str(body, "step")!)
                : writer.AddBehaviour(text, id!, Str(body, "title")!, Str(body, "actor"), Field(body, "steps") is { ValueKind: JsonValueKind.Array } s ? s.EnumerateArray().Select(x => x.GetString()!).ToList() : null, Str(body, "source"), Str(body, "ref"));

        // 409, not 500: every refusal is a statement about the request.
        if (!result.Ok)
        {
            return Json(409, new ApiError { Error = result.Error!, Reason = result.Reason!, Known = result.Known?.ToList() });
        }

        corpora.WriteText(app, result.Text!);
        var what = remove ? $"remove {id}" : update ? $"update step {index} of {id}" : title ? $"retitle {id}" : priority ? $"set the priority of {id} to {Field(body, "priority")!.Value.GetInt32()}" : paused ? $"{(Field(body, "paused")!.Value.GetBoolean() ? "pause" : "resume")} {id}" : review ? $"adjudicate {id}" : step ? $"add a step to {id}" : $"add {id}";
        return Json(200, GitOutcome(corpora.FullPath(app), ByLine(what, by), app, new WriteOutcome { App = app, Behaviour = id, File = corpora.RelativePath(app), Note = NotCommitted }));
    }

    /// <summary>
    /// Commit (kit#155 slice 2): propose every edit on the edits branch to <c>dev</c> as ONE pull
    /// request, for him or CI to merge. Nothing here touches the corpus or git — each edit was
    /// already pushed when it was made, so Commit only asks GitHub. A second press finds the
    /// open pull request rather than opening another. The body is not read: there is nothing
    /// to choose, because there is one edits branch and one base.
    ///
    /// Every refusal is 409 with the opener's own sentence — GitHub's words where GitHub spoke —
    /// so the UI shows one shape and the reason names the layer.
    /// </summary>
    private KitResponse Commit(JsonElement? body)
    {
        // BEH-USERS-12: the edits of an app in its own repository are proposed there, from the branch they were committed to.
        if (body is { } b && Str(b, "app") is { } app && corpora.OwnRepo(app) is { } own)
        {
            return Propose(own.Branch, own.Repository);
        }

        if (!git.Enabled)
        {
            return Json(409, new ApiError
            {
                Error = "git-off",
                Reason = "git write-back is off, so no edit has been pushed anywhere and there is nothing to propose to " + baseBranch,
            });
        }

        if (string.IsNullOrEmpty(head))
        {
            return Json(409, new ApiError { Error = "no-edits-branch", Reason = "Kit was not told which branch its edits are pushed to (KIT_GIT_BRANCH), so it cannot propose them" });
        }

        return Propose(head!, null);
    }

    private KitResponse Propose(string from, string? repository)
    {
        if (pulls is null)
        {
            return Json(409, new ApiError { Error = "no-pull-request", Reason = "this Kit has no way to open a pull request" });
        }

        // Sync over async, as GitStore runs git synchronously: the host has no synchronisation
        // context to deadlock on. SERIALISED, because Kestrel is not: two presses at once would
        // both find no open pull request and both create one, and the second would come back as
        // GitHub's 422 instead of "already open" (kit#160's blind review). Behind the lock the
        // second press finds the first one's pull request.
        IPullRequestResult r;
        lock (commitGate)
        {
            r = pulls.OpenAsync(from, baseBranch, $"kit: hosted edits ({from} → {baseBranch})", CommitBody, repository).GetAwaiter().GetResult();
        }
        return r.Reason is { } reason
            ? Json(409, new ApiError { Error = "no-pull-request", Reason = reason })
            : Json(200, r);
    }

    private readonly object commitGate = new();

    private const string CommitBody ="Edits made in the hosted Kit. Each one was committed and pushed as it was made; merging this lands them on the base branch.";

    /// <summary><c>postBinding()</c> past its gates: add one binding to the app's bindings file.</summary>
    private KitResponse Bind(string app, JsonElement body)
    {
        if (TypeError(body, BindFields) is { } wrongType)
        {
            return Json(400, new ApiError { Error = "bad-request", Reason = wrongType });
        }

        // No bindings file yet is the NORMAL first bind, not an error.
        var before = corpora.ReadBindingsText(app) ?? "{}";
        var skipped = new List<string>();
        var nouns = writer.CorpusNouns(corpora.Corpora().ToDictionary(a => a, corpora.ReadText, StringComparer.Ordinal), skipped);
        var value = Field(body, "binding") ?? JsonSerializer.SerializeToElement<object?>(null);
        var result = writer.AddBinding(before, Str(body, "noun")!, value, nouns, app);
        if (!result.Ok)
        {
            return Json(409, new ApiError { Error = result.Error!, Reason = result.Reason!, Current = result.Current });
        }

        corpora.WriteBindingsText(app, result.Text!);
        return Json(200, GitOutcome(corpora.FullBindingsPath(app), $"bind {result.Noun}", app, new WriteOutcome
        {
            App = app,
            Noun = result.Noun,
            File = corpora.RelativeBindingsPath(app),
            Note = NotCommitted,
            SharedWith = result.SharedWith!.ToList(),
            UnreadableCorpora = skipped,
        }));
    }

    /// <summary>
    /// kit#118: append one free-text note to <c>&lt;app&gt;.notes.md</c>, then commit and push it like
    /// any edit. A note on a behaviour names it, but the id is not looked up: a note may be about a
    /// behaviour that is being renamed, removed, or does not exist yet.
    /// <para>
    /// <c>kind</c> (kit#118, 2026-10-12): <c>request</c> asks for a behaviour in prose instead of the
    /// id/title/actor form (BEH-NOTE-4); <c>resolution</c> says how a decision on the question sheet
    /// should go, naming it by <c>resolves</c> (BEH-NOTE-8). Neither touches the corpus.
    /// </para>
    /// </summary>
    private KitResponse LeaveNote(string app, JsonElement body, string? by = null)
    {
        if (TypeError(body, NoteFields) is { } wrongType)
        {
            return Json(400, new ApiError { Error = "bad-request", Reason = wrongType });
        }

        var kind = Str(body, "kind") ?? Notes.NoteKind;

        // BEH-USERS-15: a resolution decides one of his open questions, so it stays his.
        if (by is not null && kind == Notes.ResolutionKind)
        {
            return Json(403, new ApiError { Error = "not-yours", Reason = "resolving a decision is the project owner's; leave a note instead" });
        }
        var behaviour = Str(body, "behaviour");
        var resolves = Str(body, "resolves");
        // BEH-NOTE-15: an origin outside the fixed list is ignored, not refused — the note still lands, untagged.
        var from = Str(body, "from") is { } f && Notes.IsOrigin(f) ? f : null;
        if (kind is not (Notes.NoteKind or Notes.RequestKind or Notes.ResolutionKind or Notes.BellKind))
        {
            return Json(400, new ApiError { Error = "bad-request", Reason = "kind must be note, request, resolution or bell" });
        }

        // A bell needs no words (BEH-BELL-1): ringing it is the whole message. Every other kind does.
        var text = Str(body, "text") ?? "";
        var bell = kind == Notes.BellKind;
        if ((!bell || text.Length > 0) && TextError(text) is { } badText)
        {
            return Json(400, new ApiError { Error = "bad-request", Reason = badText });
        }

        if (behaviour is not null && (kind is not (Notes.NoteKind or Notes.BellKind) || !Notes.IsBehaviourId(behaviour)))
        {
            return Json(400, new ApiError
            {
                Error = "bad-request",
                Reason = kind is not (Notes.NoteKind or Notes.BellKind)
                    ? "only a plain note or a bell can name a behaviour"
                    : "behaviour must be an id such as BEH-1: letters, digits, '.', '_' and '-' only",
            });
        }

        if (bell && behaviour is null)
        {
            return Json(400, new ApiError { Error = "bad-request", Reason = "a bell names the item it rings: behaviour must be its id" });
        }

        if ((kind == Notes.ResolutionKind) != (resolves is not null) || (resolves is not null && !Notes.IsQuestionKey(resolves)))
        {
            return Json(400, new ApiError
            {
                Error = "bad-request",
                Reason = kind == Notes.ResolutionKind
                    ? $"a resolution names the decision it resolves: resolves must be its key, one token of at most {Notes.MaxKeyLength} characters"
                    : "only a resolution names a decision to resolve",
            });
        }

        var existing = corpora.ReadNotesText(app);
        if (bell && Notes.IsRung(existing, behaviour!))
        {
            // Ringing again before the agent answers adds nothing (BEH-BELL-1), so nothing is written.
            return Json(409, new ApiError { Error = "already-rung", Reason = $"{behaviour}'s bell is already rung; the agent has not answered it yet" });
        }

        var now = (clock ?? TimeProvider.System).GetUtcNow();
        var (written, summary) = kind switch
        {
            Notes.BellKind => (Notes.AppendBell(existing, app, behaviour!, text, now, by), $"ring {behaviour}'s bell"),
            Notes.RequestKind => (Notes.AppendRequest(existing, app, text, now, from, by), "ask for a behaviour"),
            Notes.ResolutionKind => (Notes.AppendResolution(existing, app, text, resolves!, now, from), $"resolve {resolves}"),
            _ => (Notes.Append(existing, app, text, behaviour, now, from, by), behaviour is null ? "leave a note" : $"leave a note on {behaviour}"),
        };

        // BEH-USERS-15: the commit names the collaborator too, so the history never reads as his.
        summary = ByLine(summary, by);

        corpora.WriteNotesText(app, written);

        // BEH-ORCH-3: his action is what queues the next stage; a bell or a resolution is for the agent, not triage.
        if (kind is Notes.NoteKind or Notes.RequestKind)
        {
            pipeline?.NoteLeft(app);
        }

        return Json(200, GitOutcome(corpora.FullNotesPath(app), summary, app, new WriteOutcome
        {
            App = app,
            Behaviour = behaviour,
            File = corpora.RelativeNotesPath(app),
            Note = NotCommitted,
        }));
    }

    /// <summary>
    /// Answer a note's questions (BEH-NOTE-6) or dismiss it (BEH-NOTE-7). The note is named by its
    /// place in the file AND its date, so an edit that lands between reading the list and pressing
    /// the button cannot redirect the action onto a different note: it is refused with 409 instead.
    /// </summary>
    private KitResponse ActOnNote(string app, string action, JsonElement body)
    {
        var dismiss = action == "dismiss";
        if (TypeError(body, dismiss ? DismissFields : ReplyFields) is { } wrongType)
        {
            return Json(400, new ApiError { Error = "bad-request", Reason = wrongType });
        }

        var index = body.GetProperty("index").GetInt32();
        var at = Str(body, "at")!;
        var text = dismiss ? null : Str(body, "text")!;
        if (text is not null && TextError(text) is { } badText)
        {
            return Json(400, new ApiError { Error = "bad-request", Reason = badText });
        }

        var existing = corpora.ReadNotesText(app);
        var written = dismiss
            ? Notes.Dismiss(existing, index, at)
            : Notes.Reply(existing, index, at, text!, (clock ?? TimeProvider.System).GetUtcNow());
        if (written is null)
        {
            return Json(409, new ApiError
            {
                Error = "no-such-note",
                Reason = $"note {index} left at {at} is no longer in {corpora.RelativeNotesPath(app)} — it may have been folded or dismissed already. Reload to see what is open.",
            });
        }

        corpora.WriteNotesText(app, written);
        return Json(200, GitOutcome(corpora.FullNotesPath(app), dismiss ? $"dismiss the note left at {at}" : $"answer the note left at {at}", app, new WriteOutcome
        {
            App = app,
            File = corpora.RelativeNotesPath(app),
            Note = NotCommitted,
        }));
    }

    /// <summary>
    /// The schedule as BEH-SCHED-1 and -3 describe it: every listed id in order, each pending, done or
    /// missing, the first pending one marked next; then every pending behaviour not listed, in corpus
    /// order. Nothing here falls back to the backlog — with nothing scheduled, nothing is next.
    /// </summary>
    private ScheduleList ScheduleOf(string app)
    {
        var behaviours = viewer.View(app).Behaviours;
        var byId = new Dictionary<string, (string Title, bool Pending)>(StringComparer.Ordinal);
        foreach (var b in behaviours)
        {
            byId.TryAdd(b.Id, (b.Title, b.Pending));
        }

        var ids = Schedule.Parse(corpora.ReadScheduleText(app));
        var scheduled = new List<ScheduleEntry>();
        var nextTaken = false;
        foreach (var id in ids)
        {
            var known = byId.TryGetValue(id, out var b);
            var state = !known ? "missing" : b.Pending ? "pending" : "done";
            var next = state == "pending" && !nextTaken;
            nextTaken |= next;
            scheduled.Add(new ScheduleEntry { Id = id, Title = known ? b.Title : null, State = state, Next = next });
        }

        var backlog = behaviours
            .Where(b => b.Pending && !ids.Contains(b.Id, StringComparer.Ordinal))
            .DistinctBy(b => b.Id, StringComparer.Ordinal)
            .Select(b => new ScheduleEntry { Id = b.Id, Title = b.Title, State = "pending" })
            .ToList();

        return new ScheduleList { App = app, File = corpora.RelativeSchedulePath(app), Scheduled = scheduled, Backlog = backlog };
    }

    /// <summary>
    /// BEH-SETTINGS-4: turn the agent's grant to promote this project's <c>dev</c> to <c>main</c> on or
    /// off — the <c># kit:promote self</c> line in the project's primary file, committed like any edit.
    /// Operator-only, by the gate every write sits behind. Named, not toggled, so a double press is a no-op.
    /// Only the primary file (named for its project) takes it; a secondary file is refused, saying where.
    /// </summary>
    private KitResponse SetPromote(string app, JsonElement body)
    {
        if (Field(body, "promote") is not { ValueKind: JsonValueKind.True or JsonValueKind.False } flag)
        {
            return Json(400, new ApiError { Error = "bad-request", Reason = "promote must be true or false" });
        }

        string project;
        try
        {
            project = viewer.View(app).Project;
        }
        catch (ProjectionFailedException e)
        {
            return Json(500, new ApiError { Error = "projection-failed", Reason = e.Message });
        }

        if (project != app)
        {
            return Json(409, new ApiError { Error = "not-primary", Reason = $"{app} is part of project {project}; the grant lives in {project}'s own file, so set it there" });
        }

        var on = flag.GetBoolean();
        var result = writer.SetPromote(corpora.ReadText(app), on);
        if (!result.Ok)
        {
            return Json(409, new ApiError { Error = result.Error!, Reason = result.Reason! });
        }

        corpora.WriteText(app, result.Text!);
        return Json(200, GitOutcome(corpora.FullPath(app), on ? $"let the agent promote {app} to main" : $"stop the agent promoting {app} to main", app, new WriteOutcome { App = app, File = corpora.RelativePath(app), Note = NotCommitted }));
    }

    /// <summary>
    /// BEH-ORCH-15: switch the pipeline on or off for this project — the <c># kit:pipeline on|off</c>
    /// line in the project's primary file, committed like any edit. Same shape and refusals as
    /// <see cref="SetPromote"/>: named, not toggled, and a secondary file is refused, saying where.
    /// </summary>
    private KitResponse SetPipeline(string app, JsonElement body)
    {
        if (Field(body, "pipeline") is not { ValueKind: JsonValueKind.True or JsonValueKind.False } flag)
        {
            return Json(400, new ApiError { Error = "bad-request", Reason = "pipeline must be true or false" });
        }

        string project;
        try
        {
            project = viewer.View(app).Project;
        }
        catch (ProjectionFailedException e)
        {
            return Json(500, new ApiError { Error = "projection-failed", Reason = e.Message });
        }

        if (project != app)
        {
            return Json(409, new ApiError { Error = "not-primary", Reason = $"{app} is part of project {project}; the switch lives in {project}'s own file, so set it there" });
        }

        var on = flag.GetBoolean();
        var result = writer.SetPipeline(corpora.ReadText(app), on);
        if (!result.Ok)
        {
            return Json(409, new ApiError { Error = result.Error!, Reason = result.Reason! });
        }

        corpora.WriteText(app, result.Text!);
        return Json(200, GitOutcome(corpora.FullPath(app), on ? $"switch the pipeline on for {app}" : $"switch the pipeline off for {app}", app, new WriteOutcome { App = app, File = corpora.RelativePath(app), Note = NotCommitted }));
    }

    /// <summary>
    /// BEH-NARR-2: mark a project as maintained (no goal; fix what breaks, build nothing new), or clear
    /// it — the <c># kit:goal maintained</c> line in the project's primary file, committed like any edit.
    /// Same shape and refusals as <see cref="SetPromote"/>.
    /// </summary>
    private KitResponse SetGoal(string app, JsonElement body)
    {
        if (Field(body, "maintained") is not { ValueKind: JsonValueKind.True or JsonValueKind.False } flag)
        {
            return Json(400, new ApiError { Error = "bad-request", Reason = "maintained must be true or false" });
        }

        string project;
        try
        {
            project = viewer.View(app).Project;
        }
        catch (ProjectionFailedException e)
        {
            return Json(500, new ApiError { Error = "projection-failed", Reason = e.Message });
        }

        if (project != app)
        {
            return Json(409, new ApiError { Error = "not-primary", Reason = $"{app} is part of project {project}; the goal lives in {project}'s own file, so set it there" });
        }

        var on = flag.GetBoolean();
        var result = writer.SetGoalMaintained(corpora.ReadText(app), on);
        if (!result.Ok)
        {
            return Json(409, new ApiError { Error = result.Error!, Reason = result.Reason! });
        }

        corpora.WriteText(app, result.Text!);
        return Json(200, GitOutcome(corpora.FullPath(app), on ? $"mark {app} as maintained" : $"stop treating {app} as maintained", app, new WriteOutcome { App = app, File = corpora.RelativePath(app), Note = NotCommitted }));
    }

    /// <summary>
    /// BEH-CONFLICT-2: choose what the agent does when this project's specs conflict — the
    /// <c># kit:conflicts</c> line in the project's primary file, committed like any edit; build, the
    /// default, is no line. Same shape and refusals as <see cref="SetPromote"/>.
    /// </summary>
    private KitResponse SetConflictMode(string app, JsonElement body)
    {
        if (Field(body, "mode") is not { ValueKind: JsonValueKind.String } mode || !ConflictsDirective.Modes.Contains(mode.GetString()!))
        {
            return Json(400, new ApiError { Error = "bad-request", Reason = $"mode must be one of {string.Join(", ", ConflictsDirective.Modes)}" });
        }

        string project;
        try
        {
            project = viewer.View(app).Project;
        }
        catch (ProjectionFailedException e)
        {
            return Json(500, new ApiError { Error = "projection-failed", Reason = e.Message });
        }

        if (project != app)
        {
            return Json(409, new ApiError { Error = "not-primary", Reason = $"{app} is part of project {project}; the choice lives in {project}'s own file, so set it there" });
        }

        var chosen = mode.GetString()!;
        var result = writer.SetConflictMode(corpora.ReadText(app), chosen);
        if (!result.Ok)
        {
            return Json(409, new ApiError { Error = result.Error!, Reason = result.Reason! });
        }

        corpora.WriteText(app, result.Text!);
        return Json(200, GitOutcome(corpora.FullPath(app), $"set what the agent does when {app}'s specs conflict to {chosen}", app, new WriteOutcome { App = app, File = corpora.RelativePath(app), Note = NotCommitted }));
    }

    /// <summary>
    /// BEH-ORCH-13: choose how often a stronger model reviews this project's pipeline — the <c># kit:review</c> line in
    /// the project's primary file, committed like any edit; off, the default, is no line. Same shape and refusals as
    /// <see cref="SetDepth"/>.
    /// </summary>
    private KitResponse SetReviewCadence(string app, JsonElement body)
    {
        if (Field(body, "cadence") is not { ValueKind: JsonValueKind.String } cadence || !ReviewDirective.Modes.Contains(cadence.GetString()!))
        {
            return Json(400, new ApiError { Error = "bad-request", Reason = $"cadence must be one of {string.Join(", ", ReviewDirective.Modes)}" });
        }

        string project;
        try
        {
            project = viewer.View(app).Project;
        }
        catch (ProjectionFailedException e)
        {
            return Json(500, new ApiError { Error = "projection-failed", Reason = e.Message });
        }

        if (project != app)
        {
            return Json(409, new ApiError { Error = "not-primary", Reason = $"{app} is part of project {project}; the choice lives in {project}'s own file, so set it there" });
        }

        var chosen = cadence.GetString()!;
        var result = writer.SetReviewCadence(corpora.ReadText(app), chosen);
        if (!result.Ok)
        {
            return Json(409, new ApiError { Error = result.Error!, Reason = result.Reason! });
        }

        corpora.WriteText(app, result.Text!);
        return Json(200, GitOutcome(corpora.FullPath(app), $"set how often a stronger model reviews {app}'s pipeline to {chosen}", app, new WriteOutcome { App = app, File = corpora.RelativePath(app), Note = NotCommitted }));
    }

    /// <summary>
    /// BEH-SECAGENT-1: switch the security agent on or off for this project — the <c># kit:security</c> line in the
    /// project's primary file, committed like any edit; off, the default, is no line. Same shape and refusals as
    /// <see cref="SetReviewCadence"/>.
    /// </summary>
    private KitResponse SetSecurity(string app, JsonElement body)
    {
        if (Field(body, "on") is not { ValueKind: JsonValueKind.True or JsonValueKind.False } on)
        {
            return Json(400, new ApiError { Error = "bad-request", Reason = "on must be true or false" });
        }

        string project;
        try
        {
            project = viewer.View(app).Project;
        }
        catch (ProjectionFailedException e)
        {
            return Json(500, new ApiError { Error = "projection-failed", Reason = e.Message });
        }

        if (project != app)
        {
            return Json(409, new ApiError { Error = "not-primary", Reason = $"{app} is part of project {project}; the choice lives in {project}'s own file, so set it there" });
        }

        var turnOn = on.ValueKind == JsonValueKind.True;
        var result = writer.SetSecurity(corpora.ReadText(app), turnOn);
        if (!result.Ok)
        {
            return Json(409, new ApiError { Error = result.Error!, Reason = result.Reason! });
        }

        corpora.WriteText(app, result.Text!);
        return Json(200, GitOutcome(corpora.FullPath(app), $"set the security agent for {app} {(turnOn ? "on" : "off")}", app, new WriteOutcome { App = app, File = corpora.RelativePath(app), Note = NotCommitted }));
    }

    /// <summary>
    /// BEH-ARCH-3: choose how involved the user is in this project — the <c># kit:depth</c> line in the
    /// project's primary file, committed like any edit; behaviours, the default, is no line. Same shape and
    /// refusals as <see cref="SetConflictMode"/>.
    /// </summary>
    private KitResponse SetDepth(string app, JsonElement body)
    {
        if (Field(body, "mode") is not { ValueKind: JsonValueKind.String } mode || !DepthDirective.Modes.Contains(mode.GetString()!))
        {
            return Json(400, new ApiError { Error = "bad-request", Reason = $"mode must be one of {string.Join(", ", DepthDirective.Modes)}" });
        }

        string project;
        try
        {
            project = viewer.View(app).Project;
        }
        catch (ProjectionFailedException e)
        {
            return Json(500, new ApiError { Error = "projection-failed", Reason = e.Message });
        }

        if (project != app)
        {
            return Json(409, new ApiError { Error = "not-primary", Reason = $"{app} is part of project {project}; the choice lives in {project}'s own file, so set it there" });
        }

        var chosen = mode.GetString()!;
        var result = writer.SetDepth(corpora.ReadText(app), chosen);
        if (!result.Ok)
        {
            return Json(409, new ApiError { Error = result.Error!, Reason = result.Reason! });
        }

        corpora.WriteText(app, result.Text!);
        return Json(200, GitOutcome(corpora.FullPath(app), $"set how involved the user is in {app} to {chosen}", app, new WriteOutcome { App = app, File = corpora.RelativePath(app), Note = NotCommitted }));
    }

    /// <summary>
    /// BEH-SETTINGS-5: choose how busy the agent is when nothing is asked of it — the
    /// <c># kit:idle</c> line in Kit's own primary file, committed like any edit. Operator-only, by the
    /// gate every write sits behind. Named, not toggled, so a double press is a no-op.
    /// </summary>
    private KitResponse SetIdle(JsonElement? body)
    {
        IReadOnlyList<string>? chosen = null;
        if (body is { ValueKind: JsonValueKind.Object } b)
        {
            if (Field(b, "order") is { ValueKind: JsonValueKind.Array } arr
                && arr.EnumerateArray().All(e => e.ValueKind == JsonValueKind.String))
            {
                chosen = arr.EnumerateArray().Select(e => e.GetString()!).ToList();
            }
            else if (Field(b, "idle") is { ValueKind: JsonValueKind.String } mode && IdleDirective.Modes.Contains(mode.GetString()!))
            {
                chosen = IdleDirective.OrderOfMode(mode.GetString()!);
            }
        }

        if (chosen is null || chosen.Any(i => !IdleDirective.Items.Contains(i)) || chosen.Distinct().Count() != chosen.Count)
        {
            return Json(400, new ApiError { Error = "bad-request", Reason = $"send order: a list holding each of {string.Join(", ", IdleDirective.Items)} at most once" });
        }

        var app = IdleDirective.App;
        if (!corpora.Corpora().Contains(app, StringComparer.Ordinal))
        {
            return Json(404, new ApiError { Error = "no-such-project", Reason = $"the setting lives in the corpus named '{app}', which this Kit does not serve" });
        }

        var result = writer.SetIdleOrder(corpora.ReadText(app), chosen);
        if (!result.Ok)
        {
            return Json(409, new ApiError { Error = result.Error!, Reason = result.Reason! });
        }

        corpora.WriteText(app, result.Text!);
        return Json(200, GitOutcome(corpora.FullPath(app), $"set the agent's idle work to {(chosen.Count == 0 ? "none" : string.Join(", ", chosen))}", app, new WriteOutcome { App = app, File = corpora.RelativePath(app), Note = NotCommitted }));
    }

    /// <summary>
    /// BEH-SETTINGS-7: record that he asked the agent to wake — the <c># kit:wake</c> line in Kit's own
    /// primary file set to now, committed like any edit. Operator-only, by the gate every write sits behind.
    /// </summary>
    private KitResponse SetWake()
    {
        var app = WakeDirective.App;
        if (!corpora.Corpora().Contains(app, StringComparer.Ordinal))
        {
            return Json(404, new ApiError { Error = "no-such-project", Reason = $"the setting lives in the corpus named '{app}', which this Kit does not serve" });
        }

        var at = (clock ?? TimeProvider.System).GetUtcNow();
        var result = writer.SetWake(corpora.ReadText(app), at);
        if (!result.Ok)
        {
            return Json(409, new ApiError { Error = result.Error!, Reason = result.Reason! });
        }

        corpora.WriteText(app, result.Text!);
        return Json(200, GitOutcome(corpora.FullPath(app), "asked the agent to wake", app, new WriteOutcome { App = app, File = corpora.RelativePath(app), Note = NotCommitted }));
    }

    /// <summary>Kit's own features (the files of project <c>kit</c>), in file order, each id once.</summary>
    private List<(string Id, string Title)> KitFeatures()
    {
        var found = new List<(string, string)>();
        var parser = new CorpusParser();
        foreach (var app in corpora.Corpora().Order(StringComparer.Ordinal))
        {
            try
            {
                var corpus = parser.ParseCorpus(corpora.ReadText(app), app);
                if ((corpus.Project ?? app) != SwitchDirective.App)
                {
                    continue;
                }

                foreach (var f in corpus.Features.Where(f => found.All(x => x.Item1 != f.Id)))
                {
                    found.Add((f.Id, f.Title));
                }
            }
            catch (CorpusParseException)
            {
                // A file that does not parse lists no features; the projects page already says why.
            }
        }

        return found;
    }

    /// <summary>
    /// BEH-FLAGS-1/2: the caller's group, the features switched off for it, and (to the operator only)
    /// every feature with both switches. With a lock, anyone who is not the operator, a caller with no
    /// session included, is a tester; without one the only caller is the operator on loopback.
    /// </summary>
    private FeatureSwitches FeaturesFor(string? cookie)
    {
        var isOperator = !lockRequired || UserOf(cookie) == ISessionStore.Operator;
        var group = isOperator ? SwitchDirective.Operator : SwitchDirective.Testers;
        var switches = corpora.Corpora().Contains(SwitchDirective.App, StringComparer.Ordinal)
            ? SwitchDirective.Read(corpora.ReadText(SwitchDirective.App))
            : [];
        var features = KitFeatures();
        return new FeatureSwitches
        {
            Group = group,
            Off = features.Where(f => !SwitchDirective.IsOn(switches, f.Id, group)).Select(f => f.Id).ToList(),
            Features = isOperator
                ? features.Select(f => (IFeatureSwitch)new FeatureSwitch
                {
                    Id = f.Id,
                    Title = f.Title,
                    Operator = SwitchDirective.IsOn(switches, f.Id, SwitchDirective.Operator),
                    Testers = SwitchDirective.IsOn(switches, f.Id, SwitchDirective.Testers),
                }).ToList()
                : null,
        };
    }

    /// <summary>
    /// BEH-FLAGS-1: switch one of Kit's features on or off for the operator or for testers — a
    /// <c># kit:switch</c> line in Kit's own primary file, committed like any edit. Operator-only, by the
    /// gate every write sits behind. Named, not toggled, so a double press is a no-op.
    /// </summary>
    private KitResponse SetSwitch(JsonElement? body)
    {
        if (body is not { ValueKind: JsonValueKind.Object } b
            || Field(b, "feature") is not { ValueKind: JsonValueKind.String } feature
            || Field(b, "group") is not { ValueKind: JsonValueKind.String } group
            || Field(b, "on") is not { ValueKind: JsonValueKind.True or JsonValueKind.False } on)
        {
            return Json(400, new ApiError { Error = "bad-request", Reason = "send feature (a FEAT- id), group (operator or testers) and on (true or false)" });
        }

        var app = SwitchDirective.App;
        if (!corpora.Corpora().Contains(app, StringComparer.Ordinal))
        {
            return Json(404, new ApiError { Error = "no-such-project", Reason = $"the switches live in the corpus named '{app}', which this Kit does not serve" });
        }

        if (!KitFeatures().Any(f => f.Id == feature.GetString()))
        {
            return Json(404, new ApiError { Error = "no-such-feature", Reason = $"Kit has no feature {feature.GetString()}" });
        }

        var result = writer.SetSwitch(corpora.ReadText(app), feature.GetString()!, group.GetString()!, on.GetBoolean());
        if (!result.Ok)
        {
            return Json(409, new ApiError { Error = result.Error!, Reason = result.Reason! });
        }

        corpora.WriteText(app, result.Text!);
        var who = group.GetString() == SwitchDirective.Operator ? "you" : "testers";
        return Json(200, GitOutcome(corpora.FullPath(app), $"switch {feature.GetString()} {(on.GetBoolean() ? "on" : "off")} for {who}", app, new WriteOutcome { App = app, File = corpora.RelativePath(app), Note = NotCommitted }));
    }

    /// <summary>
    /// BEH-SCHED-2: schedule a backlog behaviour (appended), return one to the backlog, or move one up
    /// or down a place — then commit and push the schedule like any edit. The corpus is never touched.
    /// Only a pending behaviour can be scheduled; anything already listed can be removed or moved,
    /// a built or vanished one included, so a stale entry can always be cleared.
    /// </summary>
    private KitResponse Reschedule(string app, JsonElement body)
    {
        if (TypeError(body, ScheduleFields) is { } wrongType)
        {
            return Json(400, new ApiError { Error = "bad-request", Reason = wrongType });
        }

        var action = Str(body, "action")!;
        var id = Str(body, "id")!;
        if (action is not (Schedule.Add or Schedule.Remove or Schedule.Up or Schedule.Down))
        {
            return Json(400, new ApiError { Error = "bad-request", Reason = "action must be add, remove, up or down" });
        }

        // One word on one line, or it would not read back as the id that was written.
        if (!Notes.IsBehaviourId(id))
        {
            return Json(400, new ApiError { Error = "bad-request", Reason = "id must be a behaviour id such as BEH-1: letters, digits, '.', '_' and '-' only" });
        }

        if (action == Schedule.Add)
        {
            IReadOnlyList<Abstractions.DataModels.IBehaviourView> behaviours;
            try
            {
                behaviours = viewer.View(app).Behaviours;
            }
            catch (ProjectionFailedException e)
            {
                return Json(500, new ApiError { Error = "projection-failed", Reason = e.Message });
            }

            if (behaviours.FirstOrDefault(b => b.Id == id) is not { } found)
            {
                return Json(409, new ApiError { Error = "no-such-behaviour", Reason = $"{app} has no behaviour {id}" });
            }

            if (!found.Pending)
            {
                return Json(409, new ApiError { Error = "not-pending", Reason = $"{id} is already built; only a pending behaviour can be scheduled" });
            }
        }

        var (ids, error, reason) = Schedule.Change(Schedule.Parse(corpora.ReadScheduleText(app)), action, id);
        if (ids is null)
        {
            return Json(409, new ApiError { Error = error!, Reason = reason! });
        }

        corpora.WriteScheduleText(app, Schedule.Render(app, ids));
        if (action == Schedule.Add)
        {
            pipeline?.ScheduleChanged(app);
        }

        return Json(200, GitOutcome(corpora.FullSchedulePath(app), Schedule.Summary(action, id), app, new WriteOutcome
        {
            App = app,
            Behaviour = id,
            File = corpora.RelativeSchedulePath(app),
            Note = NotCommitted,
        }));
    }

    private static string? TextError(string text) =>
        string.IsNullOrWhiteSpace(text) ? "a note needs some text"
        : text.Length > Notes.MaxLength ? $"a note is at most {Notes.MaxLength} characters; this one is {text.Length}"
        : null;

    /// <summary>
    /// <c>gitOutcome()</c>: what git did with this edit, as fields a caller can act on — one
    /// helper for both write paths, so they cannot describe the same outcome two ways. Off,
    /// the answer is <paramref name="plain"/> unchanged (decision 2) — except deployed, where
    /// "commit it yourself" would name a working tree inside a pod nobody can reach (kit#117),
    /// so the note says where the edit really is and a warning says it. On, it becomes a
    /// <see cref="GitWriteOutcome"/>, whose <c>note</c> is git's own reason whenever the edit
    /// did not reach the remote, never a summary of it.
    /// </summary>
    private WriteOutcome GitOutcome(string file, string summary, string app, WriteOutcome plain)
    {
        // BEH-USERS-12: an app in its own repository is committed there, whatever the clone's write-back is set to.
        if (corpora.CommitToOwnRepo(app, GitStore.Message(summary, app)) is { } own)
        {
            return new GitWriteOutcome
            {
                App = plain.App,
                Behaviour = plain.Behaviour,
                Noun = plain.Noun,
                File = plain.File,
                SharedWith = plain.SharedWith,
                UnreadableCorpora = plain.UnreadableCorpora,
                Committed = true,
                Pushed = true,
                Commit = own.Commit,
                Branch = own.Branch,
                Note = $"committed as {own.Commit} on {own.Branch} in the project's own repository.",
            };
        }

        var g = git.WriteBack(file, summary, app);
        if (!git.Enabled)
        {
            return deployed
                ? new WriteOutcome
                {
                    App = plain.App,
                    Behaviour = plain.Behaviour,
                    Noun = plain.Noun,
                    File = plain.File,
                    SharedWith = plain.SharedWith,
                    UnreadableCorpora = plain.UnreadableCorpora,
                    Note = DeployedNote,
                    Warning = offReason is null ? DeployedWarning : $"{DeployedWarning} Why: {offReason}.",
                }
                : plain;
        }

        return new GitWriteOutcome
        {
            App = plain.App,
            Behaviour = plain.Behaviour,
            Noun = plain.Noun,
            File = plain.File,
            SharedWith = plain.SharedWith,
            UnreadableCorpora = plain.UnreadableCorpora,
            Committed = g.Committed,
            Pushed = g.Pushed,
            Commit = g.Commit,
            Branch = g.Branch,
            Note = g.Pushed ? $"committed as {g.Commit} and pushed to {g.Branch}." : g.Reason!,
            Warning = g.Committed && !g.Pushed ? $"this edit is committed locally but did NOT reach {git.Remote}: {g.Reason}" : null,
        };
    }

    // Decision 2: with write-back off, the answer says what was NOT done.
    private const string NotCommitted = "written to the working tree. Kit does not run git — review the diff and commit it yourself.";

    private const string DeployedNote = "written to this server's disk only. Git write-back is off, so the edit has reached no repository.";

    private const string DeployedWarning = "Git write-back is off on this deployed Kit.";

    // ui.js's bodyTypeError specs: `string` is required; `string?` may be null or absent;
    // `strings?` is an array of strings, null or absent.
    private static readonly (string Field, string Type)[] CreateFields = [("id", "string"), ("title", "string"), ("actor", "string?"), ("steps", "strings?"), ("source", "string?"), ("ref", "string?")];
    private static readonly (string Field, string Type)[] StepFields = [("step", "string")];
    private static readonly (string Field, string Type)[] ReviewFields = [("state", "string"), ("note", "string?")];
    private static readonly (string Field, string Type)[] TitleFields = [("title", "string")];
    private static readonly (string Field, string Type)[] BindFields = [("noun", "string")];
    private static readonly (string Field, string Type)[] NoteFields = [("text", "string?"),("behaviour", "string?"), ("kind", "string?"), ("resolves", "string?"), ("from", "string?")];
    private static readonly (string Field, string Type)[] ReplyFields = [("index", "int"), ("at", "string"), ("text", "string")];
    private static readonly (string Field, string Type)[] DismissFields = [("index", "int"), ("at", "string")];
    private static readonly (string Field, string Type)[] ScheduleFields = [("action", "string"), ("id", "string")];

    private static string? TypeError(JsonElement body, (string Field, string Type)[] spec)
    {
        foreach (var (field, type) in spec)
        {
            var v = Field(body, field);
            var absent = v is null || v.Value.ValueKind == JsonValueKind.Null;
            var isString = v is { ValueKind: JsonValueKind.String };
            if (type == "string" && !isString)
            {
                return $"{field} must be a string";
            }

            if (type == "string?" && !absent && !isString)
            {
                return $"{field} must be a string";
            }

            if (type == "int" && !(v is { ValueKind: JsonValueKind.Number } n && n.TryGetInt32(out _)))
            {
                return $"{field} must be a whole number";
            }

            if (type == "strings?" && !absent && !(v!.Value.ValueKind == JsonValueKind.Array && v.Value.EnumerateArray().All(x => x.ValueKind == JsonValueKind.String)))
            {
                return $"{field} must be a list of strings";
            }
        }

        return null;
    }

    /// <summary><c>body[field]</c>: an own property of an object (last duplicate wins); an array has none.</summary>
    private static JsonElement? Field(JsonElement body, string field) =>
        body.ValueKind == JsonValueKind.Object && body.TryGetProperty(field, out var v) ? v : null;

    private static string? Str(JsonElement body, string field) =>
        Field(body, field) is { ValueKind: JsonValueKind.String } v ? v.GetString() : null;

    /// <summary><c>ui.js</c>'s <c>session()</c>: sign in, sign out.</summary>
    private KitResponse Session(string pathname, string? cookie, JsonElement? body)
    {
        // A Kit with no password has no such route — the page learns that from GET /api/session.
        if (!lockRequired)
        {
            return Json(404, new ApiError { Error = "no-such-route", Reason = "this Kit has no password configured, so there is nothing to sign in to" });
        }

        if (pathname == "/api/session/end")
        {
            sessions?.Destroy(ParseCookies(cookie).GetValueOrDefault(Cookie));

            // Cleared even if the token was already unknown, or the page believes it is
            // signed in and every write 401s with no way back to the form.
            return new KitResponse { Status = 200, ContentType = "application/json", Body = new SignInState { Ok = true, SignedIn = false }, SetCookie = ClearCookie() };
        }

        // `typeof given === 'string' ? given : ''` — a missing, numeric or array password is ''.
        var given = body is { ValueKind: JsonValueKind.Object } b && b.TryGetProperty("password", out var p) && p.ValueKind == JsonValueKind.String
            ? p.GetString()!
            : string.Empty;

        // BEH-USERS-1: no name, or his, is the operator signing in exactly as before accounts.
        var name = body is { } nb ? Str(nb, "username") : null;
        var user = string.IsNullOrEmpty(name) || name == operatorName ? ISessionStore.Operator : name;

        // Check, judge and count as ONE step. Separately, guesses sent at once were all checked
        // before any was counted: 200 parallel guesses had 30 judged against 5 free attempts. ui.js
        // never could, being one thread; the port made sign-in concurrent (SignInRaceTests).
        lock (signInGate)
        {
            var wait = throttle?.RetryAfterMs() ?? 0;
            if (wait > 0)
            {
                var seconds = (int)Math.Ceiling(wait / 1000.0);
                return Json(429, new ApiError { Error = "too-many-attempts", Reason = $"too many failed sign-ins; try again in {seconds}s", RetryAfterSeconds = seconds });
            }

            if (!(user == ISessionStore.Operator ? SecretsMatch(given, password!) : IsUsersPassword(user, given)))
            {
                throttle?.Fail();

                // One message for missing and wrong, and for an unknown user: telling them apart helps a guesser.
                return Json(401, new ApiError { Error = "bad-password", Reason = "that is not the password" });
            }

            throttle?.Succeed();
        }

        // BEH-USERS-10: once their GitHub is connected, a user's password signs them in no more.
        // Said only to someone who knew it, so it tells a guesser nothing about who has connected.
        if (user != ISessionStore.Operator && SignsInWithGitHub(user))
        {
            return Json(401, new ApiError { Error = "github-sign-in", Reason = "this account signs in with GitHub now: use Sign in with GitHub" });
        }

        var token = sessions!.Create(user);

        // The token goes out ONLY as an HttpOnly cookie, never in the body.
        return new KitResponse { Status = 200, ContentType = "application/json", Body = new SignInState { Ok = true, SignedIn = true }, SetCookie = CookieFor(token) };
    }

    private readonly object signInGate = new();

    private string CookieFor(string token) =>
        $"{Cookie}={token}; HttpOnly; SameSite=Strict; Path=/; Max-Age={SessionStore.TtlMs / 1000}" + (secure ? "; Secure" : string.Empty);

    private string ClearCookie() => $"{Cookie}=; HttpOnly; SameSite=Strict; Path=/; Max-Age=0" + (secure ? "; Secure" : string.Empty);

    /// <summary>
    /// <c>auth.js</c>'s <c>parseCookies</c>: tolerant, never throws; a value may contain
    /// <c>=</c> (a base64 token ends in one), and a later duplicate wins.
    /// </summary>
    private static Dictionary<string, string> ParseCookies(string? header)
    {
        var output = new Dictionary<string, string>(StringComparer.Ordinal);
        if (string.IsNullOrEmpty(header))
        {
            return output;
        }

        foreach (var part in header.Split(';'))
        {
            var eq = part.IndexOf('=', StringComparison.Ordinal);
            if (eq < 1)
            {
                continue;
            }

            var name = part[..eq].Trim(CorpusParser.WsChars);
            if (name.Length == 0)
            {
                continue;
            }

            output[name] = part[(eq + 1)..].Trim(CorpusParser.WsChars);
        }

        return output;
    }

    /// <summary>Constant-time over inputs of any length: both sides hashed to 32 bytes first.</summary>
    private static bool SecretsMatch(string a, string b) =>
        CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.UTF8.GetBytes(a)), SHA256.HashData(Encoding.UTF8.GetBytes(b)));

    /// <summary>
    /// JavaScript's <c>decodeURIComponent</c>, or null where it would throw a URIError:
    /// a <c>%</c> not followed by two hex digits, or escapes that are not well-formed
    /// UTF-8. .NET's <c>Uri.UnescapeDataString</c> instead leaves both as they are,
    /// which would turn a 400 into a lookup of the raw text.
    /// </summary>
    public static string? DecodeUriComponent(string s)
    {
        var sb = new StringBuilder(s.Length);
        for (var i = 0; i < s.Length;)
        {
            if (s[i] != '%')
            {
                sb.Append(s[i++]);
                continue;
            }

            var bytes = new List<byte>();
            if (Hex(s, i) is not { } lead)
            {
                return null;
            }

            bytes.Add(lead);
            i += 3;

            // How many continuation bytes the lead promises, by the UTF-8 rules
            // ECMA-262's Decode follows (no overlongs, no surrogates, max U+10FFFF).
            var n = lead < 0x80 ? 0 : (lead & 0xE0) == 0xC0 ? 1 : (lead & 0xF0) == 0xE0 ? 2 : (lead & 0xF8) == 0xF0 ? 3 : -1;
            if (n < 0)
            {
                return null;
            }

            for (var k = 0; k < n; k++)
            {
                if (i >= s.Length || s[i] != '%' || Hex(s, i) is not { } cont || (cont & 0xC0) != 0x80)
                {
                    return null;
                }

                bytes.Add(cont);
                i += 3;
            }

            try
            {
                sb.Append(new UTF8Encoding(false, true).GetString(bytes.ToArray()));
            }
            catch (DecoderFallbackException)
            {
                return null;
            }
        }

        return sb.ToString();
    }

    private static byte? Hex(string s, int at) =>
        at + 2 < s.Length && Uri.IsHexDigit(s[at + 1]) && Uri.IsHexDigit(s[at + 2])
            ? Convert.ToByte(s.Substring(at + 1, 2), 16)
            : null;

    /// <summary>BEH-TICKET-12: <paramref name="app"/>'s notes, each marked triaged when the pipeline's record says a triage took it.</summary>
    private List<Note> TriagedNotes(string app)
    {
        var notes = Notes.Parse(corpora.ReadNotesText(app));
        foreach (var note in notes)
        {
            note.Triaged = pipeline?.IsTriaged(app, note) == true;
        }

        return notes;
    }

    private static KitResponse Json(int status, object body) => new() { Status = status, ContentType = "application/json", Body = body };
}
