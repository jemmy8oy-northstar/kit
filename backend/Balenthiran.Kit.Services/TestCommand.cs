namespace Balenthiran.Kit.Services;

/// <summary>BEH-ORCH-18 slice 2: the suite a test run runs as a command (<see cref="TestDirective"/>), and the branch and commit it runs it at.</summary>
public sealed record TestCommand(string Command, string Branch, string Sha);
