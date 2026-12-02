using System.Text.Json;
using Balenthiran.Kit.Abstractions.Services;
using Balenthiran.Kit.Database;
using Balenthiran.Kit.DataModels.Models;
using Balenthiran.Kit.Services;

namespace Balenthiran.Kit.Tests;

/// <summary>
/// kit-ui.beh <c>BEH-USERS-7</c>: a signed-in user sees the tokens and cost of their own runs, never another
/// user's, and is charged nothing while no payment has been taken.
/// </summary>
public class UserUsageTests
{
    private const string Operator = "operator-pw";
    private const string Password = "a-long-enough-password";

    [Fact]
    public void BEH_USERS_7_a_signed_in_user_sees_the_tokens_and_cost_of_their_own_runs_only()
    {
        var store = new MemoryAgentRunStore();
        var router = Router(store);
        var ann = SignIn(router, "ann");
        var bob = SignIn(router, "bob");

        var annRun = store.Create("ann", "kit", "claude-sonnet-5-5", "hash-ann", DateTimeOffset.UtcNow);
        store.AddUsage(annRun.Id, new AgentUsage(100, 50, 10, 1000), 0.25m);
        var bobRun = store.Create("bob", "kit", "claude-opus-5-5", "hash-bob", DateTimeOffset.UtcNow);
        store.AddUsage(bobRun.Id, new AgentUsage(900, 900, 900, 9000), 9m);

        var usage = Assert.IsType<UserUsage>(router.Route("GET", "/api/me/usage", ann).Body);

        Assert.Equal(new[] { annRun.Id }, usage.Runs.Select(r => r.Id).ToArray());
        Assert.Equal(100, usage.InputTokens);
        Assert.Equal(50, usage.OutputTokens);
        Assert.Equal(10, usage.CacheWriteTokens);
        Assert.Equal(1000, usage.CacheReadTokens);
        Assert.Equal(0.25m, usage.CostUsd);

        // Bob sees only his own, and nothing of Ann's.
        var bobsUsage = Assert.IsType<UserUsage>(router.Route("GET", "/api/me/usage", bob).Body);
        Assert.Equal(new[] { bobRun.Id }, bobsUsage.Runs.Select(r => r.Id).ToArray());
        Assert.Equal(9m, bobsUsage.CostUsd);
    }

    [Fact]
    public void BEH_USERS_7_with_no_payment_taken_nothing_is_charged_and_the_cost_is_shown_as_a_bill_to_come()
    {
        var store = new MemoryAgentRunStore();
        var router = Router(store);
        var ann = SignIn(router, "ann");
        var run = store.Create("ann", "kit", "claude-sonnet-5-5", "hash-ann", DateTimeOffset.UtcNow);
        store.AddUsage(run.Id, new AgentUsage(1, 1, 0, 0), 2m);

        var usage = Assert.IsType<UserUsage>(router.Route("GET", "/api/me/usage", ann).Body);

        Assert.Equal(0m, usage.ChargedUsd);
        Assert.Equal("none", usage.Billing);
        Assert.Equal(2m, usage.CostUsd);
    }

    [Fact]
    public void BEH_USERS_7_a_run_is_costed_at_its_token_cost_and_no_compute_share_is_added()
    {
        var store = new MemoryAgentRunStore();
        var router = Router(store);
        var ann = SignIn(router, "ann");
        var tokenCost = AgentPrices.Cost("claude-sonnet-5-5", 100, 50, 10, 0, 1000);
        var run = store.Create("ann", "kit", "claude-sonnet-5-5", "hash-ann", DateTimeOffset.UtcNow);
        store.AddUsage(run.Id, new AgentUsage(100, 50, 10, 1000), tokenCost);

        var usage = Assert.IsType<UserUsage>(router.Route("GET", "/api/me/usage", ann).Body);

        Assert.Equal(tokenCost, usage.Runs.Single().CostUsd);
        Assert.Equal(tokenCost, usage.CostUsd);
    }

    [Fact]
    public void BEH_USERS_7_usage_is_refused_without_a_session()
    {
        var router = Router(new MemoryAgentRunStore());

        Assert.Equal(401, router.Route("GET", "/api/me/usage").Status);
        Assert.Equal(401, router.Route("GET", "/api/me/usage", "kit_session=forged").Status);
    }

    private static string SignIn(KitRouter router, string name)
    {
        var r = router.Route("POST", "/api/session", body: Json(new { username = name, password = Password }));
        Assert.Equal(200, r.Status);
        return r.SetCookie!.Split(';')[0];
    }

    private static JsonElement Json(object value) => JsonSerializer.SerializeToElement(value);

    private static KitRouter Router(IAgentRunStore runs)
    {
        var users = new AccountsTests.MemoryUsers();
        users.Add("ann", PasswordHash.Hash(Password, iterations: 1000));
        users.Add("bob", PasswordHash.Hash(Password, iterations: 1000));
        var corpora = new CorpusDirectory(RepoLayout.FrozenBehaviours, RepoLayout.FrozenRoot);
        var viewer = new ProjectViewer(corpora, new CorpusParser(), new BehaviourResolver(), new TestGenerator(), new ProjectReporter());
        return new KitRouter(
            corpora,
            viewer,
            new UiBundle(Path.Combine(RepoLayout.Root, "no-bundle-here")),
            Operator,
            new OriginPolicy(new UrlParser(), null),
            new SessionStore(),
            new SignInThrottle(),
            users: users,
            runStore: runs);
    }
}
