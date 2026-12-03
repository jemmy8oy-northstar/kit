using System.Text.Json;
using Balenthiran.Kit.Abstractions.Services;

namespace Balenthiran.Kit.Services;

/// <summary>
/// BEH-HOOKOUT-1: the outbound half. An approved item (<see cref="ItemApproved"/>) or a finished build
/// (<see cref="BuildFinished"/>) in a project that names an integration with <c># kit:hook</c> makes exactly one
/// POST to that address, carrying <c>{ project, event, item, at }</c>. Nothing else is sent.
///
/// The call runs off the request or the run that caused it, so a slow or dead integration never holds the event
/// up. A refusal, a timeout or any other failure is kept on the project (<see cref="Failures"/>) and never thrown.
/// Failures are held in memory, so a restart forgets them.
/// </summary>
public sealed class OutboundHooks(ICorpusDirectory corpora, IHookSender sender, TimeSpan? timeout = null, TimeProvider? clock = null) : IOutboundHooks
{
    public const string ItemApproved = "item.approved";

    public const string BuildFinished = "build.finished";

    /// <summary>How long one call may take before it is cut and recorded as timed out.</summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(5);

    private readonly object gate = new();

    private readonly List<Task> sends = [];

    private readonly Dictionary<string, List<HookFailure>> failures = new(StringComparer.Ordinal);

    private readonly TimeSpan limit = timeout ?? DefaultTimeout;

    private readonly TimeProvider time = clock ?? TimeProvider.System;

    public void Fire(string app, string @event, string item)
    {
        var send = SendAsync(app, @event, item);
        lock (gate)
        {
            sends.RemoveAll(t => t.IsCompleted);
            sends.Add(send);
        }
    }

    public Task Idle()
    {
        Task[] pending;
        lock (gate)
        {
            pending = sends.ToArray();
        }

        return Task.WhenAll(pending);
    }

    public IReadOnlyList<HookFailure> Failures(string app)
    {
        lock (gate)
        {
            return failures.TryGetValue(app, out var kept) ? kept.ToList() : [];
        }
    }

    // Never throws: it is the only thing Fire starts, and nothing awaits it.
    private async Task SendAsync(string app, string @event, string item)
    {
        Uri? to;
        try
        {
            to = HookDirective.Read(corpora.Read(app));
        }
        catch (Exception e)
        {
            Record(app, @event, $"could not read the project ({e.GetType().Name})");
            return;
        }

        if (to is null)
        {
            return;
        }

        var body = JsonSerializer.Serialize(new { project = app, @event, item, at = time.GetUtcNow().ToString("O") });
        using var cut = new CancellationTokenSource(limit);
        try
        {
            var status = await sender.SendAsync(to, body, cut.Token);
            if (status is < 200 or > 299)
            {
                Record(app, @event, $"refused with HTTP {status}");
            }
        }
        catch (OperationCanceledException) when (cut.IsCancellationRequested)
        {
            Record(app, @event, "timed out");
        }
        catch (HttpRequestException)
        {
            // The message can carry the address; the reason says only that it did not answer.
            Record(app, @event, "could not connect");
        }
        catch (Exception e)
        {
            // The type only: an exception may carry what was sent.
            Record(app, @event, $"failed ({e.GetType().Name})");
        }
    }

    private void Record(string app, string @event, string reason)
    {
        lock (gate)
        {
            if (!failures.TryGetValue(app, out var kept))
            {
                failures[app] = kept = [];
            }

            kept.Add(new HookFailure(time.GetUtcNow(), @event, reason));
        }
    }
}
