using KreisAdmission.Core.Services;

namespace KreisAdmission.Web.Infrastructure;

/// <summary>Every 30 seconds: queue "seat allotted" messages for newly opened rounds, then send a batch.</summary>
public sealed class ParentSmsWorker(IServiceScopeFactory scopes, ILogger<ParentSmsWorker> log) : BackgroundService
{
    public static readonly TimeSpan Every = TimeSpan.FromSeconds(30);

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        using var timer = new PeriodicTimer(Every);
        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                var messages = scope.ServiceProvider.GetRequiredService<ParentMessages>();
                var queued = await messages.QueueAllottedAsync(ct: stop);
                var sent = await messages.SendDueAsync(stop);
                if (queued + sent > 0) log.LogInformation("Parent SMS: {Queued} queued, {Sent} sent", queued, sent);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { break; }
            catch (Exception ex) { log.LogError(ex, "Parent SMS sender failed; it will try again"); }
        } while (await timer.WaitForNextTickAsync(stop));
    }
}
