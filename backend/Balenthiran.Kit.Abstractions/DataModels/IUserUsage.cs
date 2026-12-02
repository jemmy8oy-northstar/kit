namespace Balenthiran.Kit.Abstractions.DataModels;

/// <summary>
/// kit-ui.beh BEH-USERS-7: the body of <c>GET /api/me/usage</c>, the signed-in user's own agent runs with the tokens
/// and cost each used. Only runs that user owns are in it.
/// </summary>
public interface IUserUsage
{
    /// <summary>The user's runs, newest first.</summary>
    IReadOnlyList<IAgentRun> Runs { get; }

    /// <summary>Uncached input tokens across the runs.</summary>
    long InputTokens { get; }

    /// <summary>Output tokens across the runs.</summary>
    long OutputTokens { get; }

    /// <summary>Tokens written to the prompt cache across the runs.</summary>
    long CacheWriteTokens { get; }

    /// <summary>Tokens read from the prompt cache across the runs.</summary>
    long CacheReadTokens { get; }

    /// <summary>What the runs cost at list price, USD: their token cost only, with no compute share added.</summary>
    decimal CostUsd { get; }

    /// <summary>What the user has been charged, USD. Zero until a payment is taken.</summary>
    decimal ChargedUsd { get; }

    /// <summary>How the user is billed: "none" while no payment has been taken, so the cost is a bill to come.</summary>
    string Billing { get; }
}
