namespace Balenthiran.Kit.Services;

/// <summary>BEH-HOOKOUT-1: calls out on a project event. Fire-and-forget, so no event waits on an integration.</summary>
public interface IOutboundHooks
{
    /// <summary>Starts the call for <paramref name="event"/> on <paramref name="app"/>'s item <paramref name="item"/>, if the project names an integration.</summary>
    void Fire(string app, string @event, string item);

    /// <summary>The calls started so far, finished. For tests and for a shutdown that wants to wait.</summary>
    Task Idle();

    /// <summary>What went wrong on the project: each refused or timed-out call, oldest first.</summary>
    IReadOnlyList<HookFailure> Failures(string app);
}
