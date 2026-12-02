using Balenthiran.Kit.Services;

namespace Balenthiran.Kit.WebApi;

/// <summary>
/// BEH-TICKET-10 (kit#932): every <see cref="Interval"/>, asks the pipeline to act on the defaults of blocked tickets he
/// has left unanswered for as long as each project's <c># kit:silence</c> line allows (<see cref="Pipeline.SilenceTick"/>).
/// Registered whenever the pipeline is on; a project with no line is left as it is, so the line is the switch. A look
/// that throws is said on stderr by type only and the next one still runs. The same tick runs the goal driver
/// (BEH-TICKET-11, <see cref="Pipeline.DriveTick"/>), whose switch is each project's <c># kit:drive on</c> line.
/// </summary>
public sealed class PipelineSilence(Pipeline pipeline, TimeSpan? interval = null) : BackgroundService
{
    /// <summary>How often the blocked tickets are looked at: an hour's silence is never acted on more than this late.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(10);

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(interval ?? Interval);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    pipeline.SilenceTick();
                }
                catch (Exception e)
                {
                    await Console.Error.WriteLineAsync($"kit: the pipeline's silence look failed — {e.GetType().Name}");
                }

                // BEH-TICKET-11: after the silence look, so a default acted on is in flight before an idle project picks new work.
                try
                {
                    pipeline.DriveTick();
                }
                catch (Exception e)
                {
                    await Console.Error.WriteLineAsync($"kit: the pipeline's goal driver failed — {e.GetType().Name}");
                }

                // BEH-ORCH-13: the scheduled review, the one timed job (BEH-ORCH-3's exception); each project's own cadence line is its switch.
                try
                {
                    pipeline.ReviewTick();
                }
                catch (Exception e)
                {
                    await Console.Error.WriteLineAsync($"kit: the pipeline's scheduled review look failed — {e.GetType().Name}");
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }
}
