using Balenthiran.Kit.Abstractions.Services;
using Balenthiran.Kit.Database;
using Balenthiran.Kit.Services;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Balenthiran.Kit.WebApi;

/// <summary>
/// Wires the engine, the router and the host. All singletons: the engine is stateless, and
/// the session store and throttle MUST be one per server — a throttle per request throttles nothing.
/// </summary>
public static class ServiceRegistration
{
    public static IServiceCollection AddKitServices(this IServiceCollection services, KitSettings settings)
    {
        services.AddSingleton(settings);
        var disk = new CorpusDirectory(settings.Dir, settings.CorpusRoot);
        if (settings.Projects.Count == 0)
        {
            services.AddSingleton<ICorpusDirectory>(disk);
        }
        else
        {
            // BEH-PULL-1 (kit#88): reads from GitHub, writes to the clone on disk.
            services.AddSingleton(sp => new GitHubCorpusReader(GitHubClient(sp), sp.GetRequiredService<IGitHubTokenSource>()));
            services.AddSingleton(sp => new GitHubCorpusDirectory(disk, settings.Projects, sp.GetRequiredService<GitHubCorpusReader>(), sp.GetRequiredService<GitHubCorpusReader>()));
            services.AddSingleton<ICorpusDirectory>(sp => sp.GetRequiredService<GitHubCorpusDirectory>());

            // BEH-HEALTH-1: hosted Kit reads the tests repos the corpora name; local Kit has no store
            // and keeps reporting coverage unavailable.
            services.AddSingleton<ICoverageCounter>(_ => new CoverageCounter(new TestTitleReader()));
            services.AddSingleton(sp => new CoverageStore(
                sp.GetRequiredService<ICorpusDirectory>(),
                sp.GetRequiredService<GitHubCorpusReader>(),
                sp.GetRequiredService<ICoverageCounter>()));
            services.AddSingleton<ICoverageStore>(sp => sp.GetRequiredService<CoverageStore>());
            services.AddSingleton<ProjectPoller>();
            services.AddHostedService(sp => sp.GetRequiredService<ProjectPoller>());
        }

        services.AddSingleton<ICorpusParser, CorpusParser>();
        services.AddSingleton<IBehaviourResolver, BehaviourResolver>();
        services.AddSingleton<ITestGenerator, TestGenerator>();
        services.AddSingleton<IProjectReporter, ProjectReporter>();
        services.AddSingleton<IEngineJsonSerialiser, EngineJsonSerialiser>();
        services.AddSingleton(new SourceCheckout(settings.RepoRoot, settings.GitRepository));
        services.AddSingleton<IProjectViewer, ProjectViewer>();
        services.AddSingleton<ICorpusWriter, CorpusWriter>();
        services.AddSingleton<ICorpusHistory, GitCorpusHistory>();
        services.AddSingleton<ICompletionReader, CompletionReader>();
        services.AddSingleton<IActivityReader, ActivityReader>();

        // BEH-NOTIFY-1/5: the agent's feed and schedule, read with Kit's own credential; KitServer refreshes them on expiry.
        services.AddSingleton(sp => new NotificationReader(
            settings.AgentFeed is null && settings.AgentSchedule is null ? null : new GitHubCorpusReader(GitHubClient(sp), sp.GetRequiredService<IGitHubTokenSource>()),
            settings.AgentFeed,
            settings.AgentSchedule));
        services.AddSingleton<INotificationReader>(sp => sp.GetRequiredService<NotificationReader>());
        services.AddSingleton<IUiBundle>(new UiBundle(settings.Dist));
        services.AddSingleton<IUrlParser, UrlParser>();
        services.AddSingleton<IOriginPolicy>(sp => new OriginPolicy(sp.GetRequiredService<IUrlParser>(), settings.PublicOrigin));
        // BEH-GATE-H3: a signed token, so a deploy does not sign him out. No password, no sessions.
        services.TryAddSingleton<ISessionStore>(_ => settings.Password is { Length: > 0 } password
            ? new SignedSessionStore(SignedSessionStore.KeyFor(password))
            : new SessionStore());
        services.TryAddSingleton<ISignInThrottle>(_ => new SignInThrottle());

        // BEH-USERS-1: accounts only with a database; without one, Kit has its single password.
        if (settings.Accounts)
        {
            services.TryAddSingleton<IUserStore>(_ => new PostgresUserStore(settings.ConnectionString()!));
        }

        // BEH-USERS-4: a user's memory is the accounts' database when there is one; without, it dies with the pod.
        services.TryAddSingleton<IUserMemoryStore>(_ => settings.Accounts ? new PostgresUserMemoryStore(settings.ConnectionString()!) : new MemoryUserMemoryStore());

        // BEH-USERS-9: runs are recorded in the accounts' database when there is one; without, they die with the pod.
        // No runner exists yet, so a run stays queued; the model proxy is the one way a run reaches the model.
        services.TryAddSingleton<IAgentRunStore>(_ => settings.Accounts ? new PostgresAgentRunStore(settings.ConnectionString()!) : new MemoryAgentRunStore());
        // BEH-COST-1: each session's reported cost is kept in the accounts' database beside the runs, never in a repo.
        services.TryAddSingleton<ISessionCostStore>(_ => settings.Accounts ? new PostgresSessionCostStore(settings.ConnectionString()!) : new MemorySessionCostStore());
        // BEH-USERS-9: with KIT_RUNNER_POOL_TOKEN set, runner pods claim queued runs from Kit; the pool is the launcher.
        if (settings.RunnerPool)
        {
            services.TryAddSingleton(sp => new RunnerPool(sp.GetRequiredService<IAgentRunStore>()));
            services.TryAddSingleton<IAgentRunLauncher>(sp => sp.GetRequiredService<RunnerPool>());
            services.TryAddSingleton(sp => new RunnerPoolRoutes(sp.GetRequiredService<RunnerPool>(), sp.GetRequiredService<IAgentRunStore>(), settings.RunnerPoolSecret(), settings.RunnerClaimWait, sp.GetService<TimeProvider>(), sp.GetService<IGitHubTokenSource>() as GitHubAppTokenSource, settings.AgentRunMaxAge, sp.GetService<Pipeline>(), sp.GetRequiredService<ISessionCostStore>()));
        }

        // BEH-ORCH-3: with KIT_PIPELINE=on a note queues a triage run on the pool. Off, nothing here exists.
        if (settings.Pipeline)
        {
            if (!settings.RunnerPool)
            {
                throw new InvalidOperationException("KIT_PIPELINE is on but KIT_RUNNER_POOL_TOKEN is not set: the pipeline's runs need the runner pool");
            }

            // BEH-ORCH-15: the switch's starting values, for the project viewer. Registered only where a pipeline runs,
            // so a Kit without one (local Kit) reports no switch.
            services.AddSingleton(new PipelineStart(settings.PipelineProjects));
            // BEH-ORCH-8: the notes a triage sorted are the accounts' database when there is one; without, they die with the pod.
            services.TryAddSingleton<ITriagedNoteStore>(_ => settings.Accounts ? new PostgresTriagedNoteStore(settings.ConnectionString()!) : new MemoryTriagedNoteStore());
            // BEH-ORCH-11: so are the tickets, which hold the pipeline's work items across a restart.
            services.TryAddSingleton<ITicketStore>(_ => settings.Accounts ? new PostgresTicketStore(settings.ConnectionString()!) : new MemoryTicketStore());
            services.TryAddSingleton(sp => new Pipeline(
                sp.GetRequiredService<ICorpusDirectory>(),
                sp.GetRequiredService<RunnerPool>(),
                sp.GetRequiredService<IAgentRunStore>(),
                new StageModelSettings(settings.StageModelTriage, settings.StageModelReview, settings.StageModelDesign, settings.StageModelImplement, settings.StageModelReviewLow,settings.StageModelResolve, settings.StageModelTest),
                clock: sp.GetService<TimeProvider>(),
                projects: settings.PipelineProjects,
                pulls: sp.GetService<IPullRequestOpener>(),
                turns: new StageTurnSettings(settings.StageTurnsTriage, settings.StageTurnsReview, settings.StageTurnsDesign, settings.StageTurnsImplement,settings.StageTurnsResolve, settings.StageTurnsTest),
                scheduled: settings.PipelineScheduled,
                sorted: sp.GetRequiredService<ITriagedNoteStore>(),
                merger: sp.GetService<IPullRequestMerger>(),
                merge: settings.PipelineMerge,
                tickets: sp.GetRequiredService<ITicketStore>(),
                jobs: settings.PipelineJobs.ToHashSet(),
                runRetries: Pipeline.RunRetries,
                hooks: sp.GetService<IOutboundHooks>()));
            services.AddHostedService(sp => new PipelineResume(sp.GetRequiredService<Pipeline>()));
            // BEH-TICKET-10: acts on unanswered defaults once a project's `# kit:silence <hours>` has passed; no line, no action.
            services.AddHostedService(sp => new PipelineSilence(sp.GetRequiredService<Pipeline>()));
            // BEH-TICKET-9: every project's open behaviour-board work becomes tickets, once; the boards retire after this.
            services.AddHostedService(sp => new TicketMigrationStart(sp.GetRequiredService<ICorpusDirectory>(), sp.GetRequiredService<ITicketStore>()));

            // BEH-ORCH-11: only a job whose switch is on (KIT_PIPELINE_JOB_DESIGN, KIT_PIPELINE_JOB_IMPLEMENT, KIT_PIPELINE_JOB_MERGE) exists to take a waiting ticket to its run (or, for merge, its pull request to a merge).
            foreach (var stage in settings.PipelineJobs)
            {
                services.AddSingleton<IHostedService>(sp => new PipelineJob(sp.GetRequiredService<Pipeline>(), stage, settings.PipelineJobInterval));
            }

            // BEH-ORCH-10: only with KIT_PIPELINE_MERGE=on does anything look at the built pull requests.
            if (settings.PipelineMerge)
            {
                services.AddHostedService(sp => new PipelineMerger(sp.GetRequiredService<Pipeline>()));
            }
        }

        services.TryAddSingleton<IAgentRunLauncher>(_ => new NoRunnerLauncher());
        services.TryAddSingleton(sp => new AgentProxy(sp.GetRequiredService<IAgentRunStore>(), AgentClient(sp), settings.AnthropicKey(), settings.AgentRunCapUsd, sp.GetService<TimeProvider>(), settings.AgentRunMaxAge));

        // BEH-NOTIFY-3: web push only with the VAPID key pair (the optional kit-push secret). Without
        // it nothing here exists: no store, no sender, no poller, and the routes answer "not switched on".
        // The store is the accounts' database when there is one; without, subscriptions die with the pod.
        if (settings.Push)
        {
            services.TryAddSingleton<IPushStore>(_ => settings.Accounts ? new PostgresPushStore(settings.ConnectionString()!) : new MemoryPushStore());
            services.TryAddSingleton<IPushSender>(sp => new WebPushSender(GitHubClient(sp), settings.PushSubject, settings.PushPublicKey!, settings.PushKey()!));
            services.AddSingleton(sp => new PushNotifier(
                sp.GetRequiredService<INotificationReader>(),
                sp.GetRequiredService<IPushStore>(),
                sp.GetRequiredService<IPushSender>(),
                settings.BasePath));
            services.AddHostedService(sp => new PushPoller(sp.GetRequiredService<PushNotifier>()));
        }

        // BEH-USERS-1's second half: a user connects their GitHub only when the App's OAuth client is set.
        if (settings.GitHubConnect)
        {
            services.TryAddSingleton<IGitHubConnect>(sp => new GitHubConnect(
                GitHubClient(sp),
                settings.GitHubAppSlug!,
                settings.GitHubClientId!,
                settings.ClientSecret()!,
                settings.GitHubRedirect!,
                settings.GitHubInstallationId));
        }

        // BEH-USERS-2: reading a user's repos needs the App's own credential (id + key), which mints
        // a token per user installation; with only a static token there is nothing to mint from.
        if (settings.GitHubApp)
        {
            services.TryAddSingleton<IUserProjects>(sp =>
            {
                var http = GitHubClient(sp);
                var clock = sp.GetRequiredService<TimeProvider>();
                return new UserProjects(http, installation => new GitHubAppTokenSource(http, settings.GitHubAppId!, installation.ToString(System.Globalization.CultureInfo.InvariantCulture), settings.PrivateKey()!, clock));
            });

            // BEH-USERS-15: who works on his repos, asked with his own installation (the one his repos are on).
            services.TryAddSingleton<IRepoCollaborators>(sp => new RepoCollaborators(
                GitHubClient(sp),
                sp.GetRequiredService<IGitHubTokenSource>(),
                sp.GetRequiredService<TimeProvider>()));
        }

        // BEH-SPECAGENT-4: the Inbox chat only with the kit-anthropic key; without it nothing here exists.
        if (settings.Triage)
        {
            services.TryAddSingleton<ITriageChat>(sp => new AnthropicTriageChat(ModelClient(sp), settings.AnthropicKey()!));
        }

        services.AddSingleton<IGitStore>(sp => new GitStore(settings.Git, settings.GitRemote, settings.GitBranch, baseBranch: settings.GitBase, tokens: sp.GetRequiredService<IGitHubTokenSource>()));

        // A test registers a scripted HttpMessageHandler in front of GitHub, so it scores THIS wiring
        // (token, repository, base) by the request GitHub would have received.
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton(sp => TokenSource(settings, GitHubClient(sp), sp.GetRequiredService<TimeProvider>()));
        services.TryAddSingleton<IPullRequestOpener>(sp => new GitHubPullRequestOpener(
            GitHubClient(sp),
            sp.GetRequiredService<IGitHubTokenSource>(),
            settings.GitRepository));
        services.TryAddSingleton<IPullRequestMerger>(sp => new GitHubPullRequestOpener(
            GitHubClient(sp),
            sp.GetRequiredService<IGitHubTokenSource>(),
            settings.GitRepository));
        services.TryAddSingleton<IPendingEditsReader>(sp => new GitHubPullRequestOpener(
            GitHubClient(sp),
            sp.GetRequiredService<IGitHubTokenSource>(),
            settings.GitRepository));
        services.TryAddSingleton<IRemoteCatchUp>(sp => new GitHubPullRequestOpener(
            GitHubClient(sp),
            sp.GetRequiredService<IGitHubTokenSource>(),
            settings.GitRepository));
        // BEH-HOOKOUT-1: one dispatcher for the whole process. A project names its integration in its own file (# kit:hook),
        // so nothing is configured here; with no line a project's events make no call.
        services.TryAddSingleton<IOutboundHooks>(sp => new OutboundHooks(
            sp.GetRequiredService<ICorpusDirectory>(),
            new HttpHookSender(HookClient(sp)),
            timeout: OutboundHooks.DefaultTimeout,
            clock: sp.GetService<TimeProvider>()));
        services.AddSingleton<IKitRouter>(sp => new KitRouter(
            sp.GetRequiredService<ICorpusDirectory>(),
            sp.GetRequiredService<IProjectViewer>(),
            sp.GetRequiredService<IUiBundle>(),
            settings.Password,
            sp.GetRequiredService<IOriginPolicy>(),
            sp.GetRequiredService<ISessionStore>(),
            sp.GetRequiredService<ISignInThrottle>(),
            settings.Host,
            settings.Secure,
            sp.GetRequiredService<ICorpusWriter>(),
            sp.GetRequiredService<IGitStore>(),
            deployed: settings.PublicOrigin is not null,
            offReason: settings.GitOffReason,
            pulls: sp.GetRequiredService<IPullRequestOpener>(),
            head: settings.GitBranch,
            baseBranch: settings.GitBase,
            clock: sp.GetRequiredService<TimeProvider>(),
            pending: sp.GetRequiredService<IPendingEditsReader>(),
            completions: sp.GetRequiredService<ICompletionReader>(),
            activity: sp.GetRequiredService<IActivityReader>(),
            users: sp.GetService<IUserStore>(),
            operatorName: settings.Operator,
            github: sp.GetService<IGitHubConnect>(),
            notifications: sp.GetRequiredService<INotificationReader>(),
            pushStore: sp.GetService<IPushStore>(),
            pushPublicKey: settings.PushPublicKey,
            userProjects: sp.GetService<IUserProjects>(),
            collaborators: sp.GetService<IRepoCollaborators>(),
            userMemory: sp.GetRequiredService<IUserMemoryStore>(),
            triage: sp.GetService<ITriageChat>(),
            triageLimit: settings.TriageLimit,
            runStore: sp.GetRequiredService<IAgentRunStore>(),
            runLauncher: sp.GetRequiredService<IAgentRunLauncher>(),
            agentRunCap: settings.AgentRunCapUsd,
            runnerPool: sp.GetService<RunnerPool>(),
            pipeline: sp.GetService<Pipeline>(),
            botReadToken: settings.BotReadSecret(),
            outbound: sp.GetService<IOutboundHooks>()));
        services.AddSingleton<IKitHost>(sp => new KitHost(
            sp.GetRequiredService<IKitRouter>(),
            sp.GetRequiredService<IUrlParser>(),
            sp.GetRequiredService<IEngineJsonSerialiser>(),
            sp.GetRequiredService<IOriginPolicy>(),
            settings.BasePath));
        return services;
    }

    /// <summary>The App installation when all three are set, else <c>KIT_GIT_TOKEN</c> — shared by the server and <c>github-token</c>.</summary>
    public static IGitHubTokenSource TokenSource(KitSettings settings, HttpClient http, TimeProvider clock) => settings.GitHubApp
        ? new GitHubAppTokenSource(http, settings.GitHubAppId!, settings.GitHubInstallationId!, settings.PrivateKey()!, clock)
        : new StaticGitHubTokenSource(settings.Token());

    // A model reply takes longer than a GitHub read; a minute, then the page says to try again.
    private static HttpClient ModelClient(IServiceProvider sp) =>
        new(sp.GetService<HttpMessageHandler>() ?? new SocketsHttpHandler()) { Timeout = TimeSpan.FromSeconds(60) };

    // An agent's call can think for minutes before its first byte; the timeout covers the wait for headers, not a stream.
    // Redirects are never followed: Kit's key rides every request, and a redirect could carry it to another host.
    private static HttpClient AgentClient(IServiceProvider sp) =>
        new(sp.GetService<HttpMessageHandler>() ?? AgentHandler()) { Timeout = TimeSpan.FromMinutes(10) };

    /// <summary>The handler the model proxy talks to Anthropic through: it never follows a redirect.</summary>
    public static SocketsHttpHandler AgentHandler() => new() { AllowAutoRedirect = false };

    // A project's integration answers within the timeout or is recorded as failed; no redirect is followed, as for the agent.
    private static HttpClient HookClient(IServiceProvider sp) =>
        new(sp.GetService<HttpMessageHandler>() ?? new SocketsHttpHandler { AllowAutoRedirect = false }) { Timeout = OutboundHooks.DefaultTimeout + TimeSpan.FromSeconds(5) };

    private static HttpClient GitHubClient(IServiceProvider sp) =>
        new(sp.GetService<HttpMessageHandler>() ?? new SocketsHttpHandler()) { Timeout = TimeSpan.FromSeconds(20) };
}
