using System.Text;

namespace Balenthiran.Kit.Services;

/// <summary>
/// kit-ui.beh <c>BEH-ORCH-3</c>: the task text of the implement stage, a run that starts from a specced
/// <see cref="ContextBundle"/>, writes the tests its test plan names first, then the code, until they and the
/// project's suite pass, says what it built in the bundle, pushes the work item's branch and ends. Kit opens the
/// pull request, not the run. Pure: nothing here starts a run.
/// </summary>
public static class ImplementStage
{
    /// <summary>The heading the implement stage writes what it built under, inside the bundle's Context.</summary>
    public const string BuiltHeading = "Built:";

    /// <summary>
    /// claude-code-bot#151: the run that rightly built nothing (beh-users-13, 2026-12-02: the card waits on work not in the
    /// repo) flagged it but wrote no Built line, so Kit stopped it as "left no list of what was built" instead of sending
    /// its flag to review. The heading is how Kit tells a run that finished from one that did not, so it is always written.
    /// </summary>
    /// <summary>
    /// kit#986: a build named its cards in 14 test titles, linked none and left each <c>pending</c>, so the Queue offered
    /// all three cards again. The gate now refuses that (KitCheck), and the task says it first.
    /// </summary>
    public const string CloseCards = "A card is built only when its tests are linked to it where the project links tests to cards (its .tests.json beside the cards) and its `pending` line is deleted. If you build only part of a card, keep `pending` and add a line \"contract left: <what is not built>\" to it, or the gate fails.";

    /// <summary>
    /// kit#1003, his 2026-12-11 07:55Z note: Chat v2 puts a review request to him as buttons, so its two choices must
    /// each name an implementation ("Keep the inbox button in the nav bar" / "Move it to the menu"). Notes reading
    /// "keep this reading; deny to say which is true" left him with generic Keep it / Change it.
    /// </summary>
    public const string ReviewChoices = "If you raise a review request (a `review requested` line), end it \"Approve to <the reading you built>; deny to <the other reading>\", each a short choice that names the implementation in under ten words, e.g. \"Approve to keep the Inbox in the top bar; deny to move the Inbox into the menu\". He answers it with one tap, so never write \"keep this reading\" or \"say which is true\". The request replaces the card's existing `review` line; never add a second one beside it.";

    public const string BuiltNothing = "Write the Built line even if you built nothing: then the one line under it is \"- nothing: <one-line reason>\", and step 6's Flag says why.";

    /// <summary>
    /// BEH-ORCH-6, 2026-12-01: code only its own test calls is not built. kit#948 met the test plan line "the wake logic
    /// names the weakest stage" with a function nothing in Kit called, because the wake it named is the bot's, not Kit's.
    /// </summary>
    /// <summary>
    /// claude-code-bot#151, 2026-12-03: beh-projconf-1's run wrote "2528 ran, 2526 passed" and put the two failures down to
    /// the runner's missing ICU. They were BEH-STAGE-10 and BEH-EPIC-5, broken by its own card (its feature stayed at
    /// stage problem), and only the test stage caught them. A count hides which tests failed; a name shows it.
    /// </summary>
    public const string NameFailures = "If any test in the suite fails, name each failing test in the Built line. Do not count failures or put them down to the environment unless you have named them and run each one again: a test your change broke is yours to fix.";

    public const string Reachable ="Code counts as built only when something a user or a job reaches calls it (a route, a job, a page). A function that only its test calls is not built: wire it in, or, when what the card asks for is not code in this repo, add a Flag saying so and write no code for it.";

    /// <summary>
    /// The task for an implement run of <paramref name="bundle"/> in <paramref name="project"/>. The bundle is carried
    /// whole when it fits a run's task, and otherwise the run is told to read it first. THROWS for a bundle with no
    /// test plan: there is nothing to build from.
    /// </summary>
    public static string BuildTask(string project, ContextBundle bundle)
    {
        if (!bundle.Context.Contains(DesignStage.TestPlanHeading, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("the bundle has no test plan to build from");
        }

        var path = TriageStage.BundlePath(bundle.Slug);
        var branch = TriageStage.Branch(bundle.Slug);
        var sb = new StringBuilder();
        sb.Append("You are the implement stage for project \"").Append(project).Append("\". Your job is to write the tests the bundle's test plan names, then the code that makes them pass.\n\n");
        sb.Append("Steps:\n");
        sb.Append("1. Check out branch ").Append(branch).Append(" from origin. Every change below goes on it.\n");
        sb.Append("2. Read the bundle below, the spec cards it names under Cards and the files it lists under Files. Search beyond them only when the bundle is wrong.\n");
        sb.Append("3. Write the tests under \"").Append(DesignStage.TestPlanHeading).Append("\" first, each naming its card id the way the tests around it do. Run them and see them fail.\n");
        sb.Append("4. Write the code until those tests pass, then run ").Append(TestStage.WholeSuite).Append(", and make it pass. Change nothing the cards do not ask for. ").Append(Reachable).Append(' ').Append(CloseCards).Append('\n');
        sb.Append("5. In ").Append(path).Append(", at the end of Context add a line \"").Append(BuiltHeading)
            .Append("\" and under it one \"- \" line per test you wrote, then one line saying how many tests the whole suite ran and that it passed. ")
            .Append(NameFailures).Append(' ').Append(BuiltNothing).Append('\n');
        sb.Append("6. If you are unsure of what you built and the bundle has no Flag line, add one line \"Flag: <one-line reason>\" straight after the Work-item line, so a stronger model reviews it. ").Append(FlagLevels.Guidance).Append(' ').Append(FlagLevels.NotesNotYetOnBranch).Append(' ').Append(ReviewChoices).Append('\n');
        sb.Append("7. Commit and push the branch to origin, then STOP. Do not open a pull request: Kit opens it.\n\n");
        var rendered = bundle.Render();
        if (sb.Length + path.Length + rendered.Length + 40 <= KitRouter.MaxTask)
        {
            sb.Append("## Bundle (").Append(path).Append(")\n\n```\n").Append(rendered).Append("```\n");
        }
        else
        {
            sb.Append("## Bundle\n\nThe bundle is too long to carry here: read it at ").Append(path).Append(" on that branch first.\n");
        }

        return sb.ToString();
    }

    /// <summary>The pull request's body: the bundle that led to it, so the reviewer reads what the run was given and what it says it built.</summary>
    public static string PullRequestBody(string project, ContextBundle bundle) =>
        $"Built by Kit's pipeline for project \"{project}\" from work item `{bundle.Slug}` (BEH-ORCH-3). Its bundle:\n\n````\n{bundle.Render()}````\n";
}
