namespace Balenthiran.Kit.Services;

/// <summary>BEH-HOOKOUT-1: a call that did not reach a 2xx answer, kept on the project it was for.</summary>
public sealed record HookFailure(DateTimeOffset At, string Event, string Reason);
