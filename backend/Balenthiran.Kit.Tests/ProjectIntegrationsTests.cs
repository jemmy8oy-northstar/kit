using System.Text.Json;
using Balenthiran.Kit.Abstractions.Services;
using Balenthiran.Kit.DataModels.Models;
using Balenthiran.Kit.Database;
using Balenthiran.Kit.Services;

namespace Balenthiran.Kit.Tests;

/// <summary>
/// kit-ui.beh <c>BEH-PROJCONF-1</c>: each project has an integrations page where its user configures
/// secrets. A secret is written through <see cref="ISecretStore"/> and never read back: the page, the
/// API and any log see names, key names and times, never a value.
/// </summary>
public class ProjectIntegrationsTests
{
    private const string Operator = "operator-pw";
    private const string Password = "a-long-enough-password";
    private const string Value = "sk_live_0123456789-never-shown";

    [Fact]
    public void BEH_PROJCONF_1_opening_the_integrations_read_lists_each_secret_by_name_key_names_and_time_never_a_value()
    {
        var store = new MemorySecretStore();
        var router = Router(store);
        var op = SignInOperator(router);
        store.Write("kit", "stripe", "API_KEY", Value);
        store.Write("kit", "stripe", "WEBHOOK", "whsec_other");

        var read = router.Route("GET", "/api/projects/kit/integrations", op);
        Assert.Equal(200, read.Status);

        var text = JsonSerializer.Serialize(read.Body);
        Assert.Contains("\"Name\":\"stripe\"", text, StringComparison.Ordinal);
        Assert.Contains("\"Name\":\"API_KEY\"", text, StringComparison.Ordinal);
        Assert.Contains("\"Name\":\"WEBHOOK\"", text, StringComparison.Ordinal);
        Assert.Contains("\"LastWritten\"", text, StringComparison.Ordinal);
        Assert.DoesNotContain(Value, text, StringComparison.Ordinal);
        Assert.DoesNotContain("whsec_other", text, StringComparison.Ordinal);
    }

    [Fact]
    public void BEH_PROJCONF_1_a_saved_value_goes_through_the_seam_and_is_never_read_back()
    {
        var store = new MemorySecretStore();
        var router = Router(store);
        var op = SignInOperator(router);

        var written = router.Route("POST", "/api/projects/kit/secrets", op, body: Json(new { secret = "stripe", key = "API_KEY", value = Value }));
        Assert.Equal(200, written.Status);

        // The value reached the store, under this project, secret and key, and nowhere else in the answer.
        Assert.Equal([("kit", "stripe", "API_KEY", Value)], store.Writes);
        Assert.DoesNotContain(Value, JsonSerializer.Serialize(written.Body), StringComparison.Ordinal);
        Assert.DoesNotContain(Value, JsonSerializer.Serialize(router.Route("GET", "/api/projects/kit/integrations", op).Body), StringComparison.Ordinal);

        // The seam has no way to return a value: its only members are a write and a listing.
        Assert.Equal(["List", "Write"], typeof(ISecretStore).GetMethods().Select(m => m.Name).Order());
    }

    [Fact]
    public void BEH_PROJCONF_1_a_bad_name_an_empty_or_oversized_value_is_refused_and_stores_nothing()
    {
        var store = new MemorySecretStore();
        var router = Router(store);
        var op = SignInOperator(router);

        Assert.Equal(400, router.Route("POST", "/api/projects/kit/secrets", op, body: Json(new { secret = "../etc", key = "K", value = "v" })).Status);
        Assert.Equal(400, router.Route("POST", "/api/projects/kit/secrets", op, body: Json(new { secret = "s", key = "", value = "v" })).Status);
        Assert.Equal(400, router.Route("POST", "/api/projects/kit/secrets", op, body: Json(new { secret = "s", key = "K", value = "" })).Status);
        Assert.Equal(413, router.Route("POST", "/api/projects/kit/secrets", op, body: Json(new { secret = "s", key = "K", value = new string('x', KitRouter.MaxSecretBytes + 1) })).Status);
        Assert.Empty(store.Writes);
    }

    [Fact]
    public void BEH_PROJCONF_1_one_projects_secrets_are_not_shown_on_another_projects_integrations_page()
    {
        var store = new MemorySecretStore();
        var router = Router(store);
        var op = SignInOperator(router);
        router.Route("POST", "/api/projects/kit/secrets", op, body: Json(new { secret = "stripe", key = "API_KEY", value = Value }));

        var kit = JsonSerializer.Serialize(router.Route("GET", "/api/projects/kit/integrations", op).Body);
        var other = JsonSerializer.Serialize(router.Route("GET", "/api/projects/snip-it/integrations", op).Body);

        Assert.Contains("\"Name\":\"stripe\"", kit, StringComparison.Ordinal);
        Assert.DoesNotContain("stripe", other, StringComparison.Ordinal);
        Assert.Contains("\"Secrets\":[]", other, StringComparison.Ordinal);
    }

    [Fact]
    public void BEH_PROJCONF_1_a_signed_in_non_operator_is_refused_every_write_with_403_and_a_signed_out_request_gets_401()
    {
        var store = new MemorySecretStore();
        var router = Router(store);
        var ann = SignIn(router, "ann");

        var write = router.Route("POST", "/api/projects/kit/secrets", ann, body: Json(new { secret = "stripe", key = "API_KEY", value = Value }));
        Assert.Equal(403, write.Status);
        Assert.Equal("not-yours", Assert.IsType<ApiError>(write.Body).Error);
        Assert.Equal(403, router.Route("GET", "/api/projects/kit/integrations", ann).Status);
        Assert.Empty(store.Writes);

        Assert.Equal(401, router.Route("POST", "/api/projects/kit/secrets", body: Json(new { secret = "s", key = "K", value = Value })).Status);
        Assert.Equal(401, router.Route("GET", "/api/projects/kit/integrations").Status);
        Assert.Empty(store.Writes);
    }

    [Fact]
    public void BEH_PROJCONF_1_with_no_vault_configured_a_secret_is_neither_saved_nor_listed()
    {
        var router = Router(store: null);
        var op = SignInOperator(router);

        var write = router.Route("POST", "/api/projects/kit/secrets", op, body: Json(new { secret = "stripe", key = "API_KEY", value = Value }));
        Assert.Equal(503, write.Status);
        Assert.Equal("no-vault", Assert.IsType<ApiError>(write.Body).Error);

        // A listing that cannot be read is an error, not an empty page.
        Assert.Equal(503, router.Route("GET", "/api/projects/kit/integrations", op).Status);
    }

    private static string SignInOperator(KitRouter router)
    {
        var r = router.Route("POST", "/api/session", body: Json(new { password = Operator }));
        Assert.Equal(200, r.Status);
        return r.SetCookie!.Split(';')[0];
    }

    private static string SignIn(KitRouter router, string name)
    {
        var r = router.Route("POST", "/api/session", body: Json(new { username = name, password = Password }));
        Assert.Equal(200, r.Status);
        return r.SetCookie!.Split(';')[0];
    }

    private static JsonElement Json(object value) => JsonSerializer.SerializeToElement(value);

    private static KitRouter Router(ISecretStore? store)
    {
        var users = new AccountsTests.MemoryUsers();
        users.Add("ann", PasswordHash.Hash(Password, iterations: 1000));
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
            secrets: store);
    }

    /// <summary>A vault stand-in for these tests: it keeps values, but the seam it implements never returns one.</summary>
    private sealed class MemorySecretStore : ISecretStore
    {
        private readonly Dictionary<(string App, string Secret, string Key), (string Value, DateTimeOffset At)> entries = [];

        public List<(string App, string Secret, string Key, string Value)> Writes { get; } = [];

        public void Write(string app, string secret, string key, string value)
        {
            Writes.Add((app, secret, key, value));
            entries[(app, secret, key)] = (value, DateTimeOffset.UtcNow);
        }

        public IReadOnlyList<StoredSecret> List(string app) =>
            entries
                .Where(e => e.Key.App == app)
                .GroupBy(e => e.Key.Secret, StringComparer.Ordinal)
                .OrderBy(g => g.Key, StringComparer.Ordinal)
                .Select(g => new StoredSecret(
                    g.Key,
                    g.OrderBy(e => e.Key.Key, StringComparer.Ordinal)
                        .Select(e => new StoredKey(e.Key.Key, e.Value.At))
                        .ToList()))
                .ToList();
    }
}
