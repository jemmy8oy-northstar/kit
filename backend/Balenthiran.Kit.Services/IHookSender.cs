namespace Balenthiran.Kit.Services;

/// <summary>BEH-HOOKOUT-1: posts one outbound call to an integration. A fake in tests; <see cref="HttpHookSender"/> in production.</summary>
public interface IHookSender
{
    /// <summary>Posts <paramref name="body"/> to <paramref name="to"/> and answers the HTTP status the integration sent.</summary>
    Task<int> SendAsync(Uri to, string body, CancellationToken cancellationToken);
}
