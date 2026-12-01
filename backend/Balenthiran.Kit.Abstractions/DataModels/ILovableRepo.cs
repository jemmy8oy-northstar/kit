namespace Balenthiran.Kit.Abstractions.DataModels;

/// <summary>A repo in a user's own GitHub that Lovable's GitHub sync has written to and that is not yet a Kit project (BEH-LOVABLE-1).</summary>
public interface ILovableRepo
{
    /// <summary>Owner and name, <c>ann-gh/todo-app</c>.</summary>
    string FullName { get; }

    /// <summary>The repo's page on GitHub.</summary>
    string HtmlUrl { get; }

    /// <summary>When the repo was last pushed to, as GitHub spells it, or null when GitHub did not say.</summary>
    string? PushedAt { get; }
}
