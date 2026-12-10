namespace Balenthiran.Kit.Tests;

/// <summary>
/// Where the corpora and the goldens are, found rather than configured.
///
/// The test binary runs from <c>backend/Balenthiran.Kit.Tests/bin/&lt;cfg&gt;/net10.0/</c>, and
/// the fixtures it needs live under <c>prototypes/behaviour-ast/</c>. Copying them
/// into the output directory would make a second copy of the oracle, which is the
/// thing a golden-file harness most needs not to have — so the directory is
/// located by walking up to the repository root.
/// </summary>
internal static class RepoLayout
{
    /// <summary>
    /// The LIVE corpora: <c>&lt;corpus&gt;.beh</c>, the ones he edits. Only a test about a committed
    /// artefact that must track them (the sheets, the bindings files) reads these.
    /// </summary>
    internal static string Behaviours => Path.Combine(Root, "prototypes", "behaviour-ast", "behaviours");

    /// <summary>Kit's OWN live spec, a feature tree since claude-code-bot#151: <c>project.kit</c>, <c>features/</c> and its sidecars.</summary>
    internal static string KitSpec => Path.Combine(Root, ".kit");

    /// <summary>Kit's own spec composed into one corpus text, as Kit reads it (<see cref="Balenthiran.Kit.Database.FeatureTree.Compose"/>).</summary>
    internal static string KitSpecText() =>
        Balenthiran.Kit.Database.FeatureTree.Compose(
            Balenthiran.Kit.Database.FeatureTree.ReadFiles(new Balenthiran.Kit.Database.CheckFileSystem(), KitSpec));

    /// <summary>
    /// A copy of the corpora the goldens were recorded from, laid out as a repository so a view's
    /// <c>corpus</c> path (relative to the root) reads exactly as the goldens recorded it
    /// (kit#182). Every golden is scored against THIS, so a spec edit — his first hosted one
    /// included — can never turn the conformance suite red. Never edit it to match a corpus.
    /// </summary>
    internal static string FrozenRoot => Path.Combine(Fixtures, "FrozenRepo");

    /// <summary>The frozen corpora, inside <see cref="FrozenRoot"/>.</summary>
    internal static string FrozenBehaviours => Path.Combine(FrozenRoot, "prototypes", "behaviour-ast", "behaviours");

    /// <summary>The committed goldens: <c>&lt;corpus&gt;.json</c>.</summary>
    internal static string Conformance => Path.Combine(Root, "prototypes", "behaviour-ast", "conformance");

    /// <summary>
    /// ⚠️ Throws rather than returning a default. A locator that silently
    /// answered "not found" would give every fixture-reading test an empty
    /// population, and a suite that iterates an empty population reports green —
    /// the failure mode where moving a directory makes the conformance check pass
    /// unconditionally instead of failing loudly.
    /// </summary>
    internal static string Fixtures => Path.Combine(Root, "backend", "Balenthiran.Kit.Tests", "Fixtures");

    internal static string Root { get; } = FindRoot();

    private static string FindRoot()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        var looked = new List<string>();
        while (d is not null)
        {
            looked.Add(d.FullName);
            if (Directory.Exists(Path.Combine(d.FullName, "prototypes", "behaviour-ast", "conformance")))
            {
                return d.FullName;
            }

            d = d.Parent;
        }

        throw new DirectoryNotFoundException(
            "cannot look: no prototypes/behaviour-ast/conformance in any parent of "
            + $"{AppContext.BaseDirectory}. Looked in: {string.Join(", ", looked)}");
    }
}
