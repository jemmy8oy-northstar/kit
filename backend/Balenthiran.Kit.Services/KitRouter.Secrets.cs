using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Balenthiran.Kit.Abstractions.Services;
using Balenthiran.Kit.DataModels.Models;

namespace Balenthiran.Kit.Services;

/// <summary>
/// BEH-PROJCONF-1: each project's integrations page reads that project's secrets through
/// <see cref="ISecretStore"/> and writes one value at a time. A value is never read back: the read
/// returns names, key names and when each key was written, and the write answers with no value.
/// </summary>
public sealed partial class KitRouter
{
    /// <summary>The most one secret value may hold, in UTF-8 bytes.</summary>
    public const int MaxSecretBytes = 16 * 1024;

    private static readonly Regex IntegrationsRoute = new(@"^/api/projects/([^/]+)/integrations\z", RegexOptions.Compiled);
    private static readonly Regex SecretsRoute = new(@"^/api/projects/([^/]+)/secrets\z", RegexOptions.Compiled);
    private static readonly Regex SecretNameShape = new(@"^[A-Za-z0-9][A-Za-z0-9._-]{0,127}\z", RegexOptions.Compiled);

    /// <summary><c>GET /api/projects/{app}/integrations</c>: the project's secrets, with no value in them.</summary>
    private KitResponse IntegrationsRead(string rawApp)
    {
        if (DecodeUriComponent(rawApp) is not { } app)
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
            return Json(200, new { App = app, Secrets = secrets.List(app) });
        }
        catch (SecretStoreUnavailableException e)
        {
            return Json(503, new ApiError { Error = "no-vault", Reason = e.Message });
        }
    }

    /// <summary>
    /// <c>POST /api/projects/{app}/secrets</c> with <c>{ "secret", "key", "value" }</c>: writes the value
    /// through the seam. The answer names the secret and key, never the value.
    /// </summary>
    private KitResponse SecretWrite(string app, JsonElement body)
    {
        if (Str(body, "secret") is not { } secret || !SecretNameShape.IsMatch(secret))
        {
            return Json(400, new ApiError { Error = "bad-request", Reason = "a secret's name is a letter or digit, then letters, digits, dots, dashes or underscores" });
        }

        if (Str(body, "key") is not { } key || !SecretNameShape.IsMatch(key))
        {
            return Json(400, new ApiError { Error = "bad-request", Reason = "a key's name is a letter or digit, then letters, digits, dots, dashes or underscores" });
        }

        if (Str(body, "value") is not { Length: > 0 } value)
        {
            return Json(400, new ApiError { Error = "bad-request", Reason = "the value is required" });
        }

        if (Encoding.UTF8.GetByteCount(value) > MaxSecretBytes)
        {
            return Json(413, new ApiError { Error = "too-large", Reason = $"a value holds at most {MaxSecretBytes / 1024} KB" });
        }

        try
        {
            secrets.Write(app, secret, key, value);
        }
        catch (SecretStoreUnavailableException e)
        {
            return Json(503, new ApiError { Error = "no-vault", Reason = e.Message });
        }

        return Json(200, new { App = app, Secret = secret, Key = key, Written = true });
    }
}
