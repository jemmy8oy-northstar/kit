using Balenthiran.Kit.Abstractions.Services;
using Balenthiran.Kit.Services;

namespace Balenthiran.Kit.WebApi;

/// <summary>
/// BEH-TICKET-9: writes the open behaviour-board work of every project that has no tickets yet, once at start. A project
/// already migrated, or one with no open work, is left alone, so a restart writes nothing new for it.
/// </summary>
public sealed class TicketMigrationStart(ICorpusDirectory corpora, ITicketStore tickets) : BackgroundService
{
    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();
        try
        {
            TicketMigration.MigrateAll(corpora, tickets);
        }
        catch (Exception e)
        {
            await Console.Error.WriteLineAsync($"kit: ticket migration threw {e.GetType().Name}");
        }
    }
}
