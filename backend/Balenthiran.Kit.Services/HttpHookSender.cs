using System.Text;

namespace Balenthiran.Kit.Services;

/// <summary>
/// BEH-HOOKOUT-1: the production sender, one HTTP POST of JSON. No redirect is followed, since the address is his to
/// name and a redirect could move the call somewhere he did not name.
/// </summary>
public sealed class HttpHookSender(HttpClient http) : IHookSender
{
    public async Task<int> SendAsync(Uri to, string body, CancellationToken cancellationToken)
    {
        using var content = new StringContent(body, Encoding.UTF8, "application/json");
        using var answer = await http.PostAsync(to, content, cancellationToken);
        return (int)answer.StatusCode;
    }
}
