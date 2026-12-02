namespace Balenthiran.Kit.Services;

/// <summary>
/// <c>KIT_PIPELINE_PROJECTS</c> as the starting values of the per-project switch (BEH-ORCH-15), registered so
/// the project viewer can report a project's switch before any <c>kit:pipeline</c> line exists. Null is unset.
/// </summary>
public sealed record PipelineStart(IReadOnlySet<string>? Projects);
