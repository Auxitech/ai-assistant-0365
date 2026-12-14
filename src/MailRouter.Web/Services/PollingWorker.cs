using MailRouter.Web.Data;

namespace MailRouter.Web.Services;

public class PollingWorker(IServiceScopeFactory scopes, ILogger<PollingWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
        while (!stoppingToken.IsCancellationRequested)
        {
            int interval = 60;
            try
            {
                using var scope = scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var auth = scope.ServiceProvider.GetRequiredService<GraphAuthService>();
                var settings = await db.GetSettingsAsync(stoppingToken);
                interval = Math.Max(15, settings.PollIntervalSeconds);

                if (!settings.Enabled)
                    log.LogDebug("Background processing disabled; skipping run");
                else if (await auth.GetAccountAsync() == null)
                    log.LogWarning("Background processing enabled but no Microsoft 365 account signed in; skipping run");
                else
                {
                    var result = await scope.ServiceProvider.GetRequiredService<ProcessingService>().RunOnceAsync(stoppingToken);
                    if (result.Processed > 0) log.LogInformation("Processed {Count} new message(s)", result.Processed);
                    if (result.Error != null) log.LogWarning("Background run did not complete: {Error}", result.Error);
                }
            }
            // Only a shutdown ends the loop. An HttpClient timeout also throws OperationCanceledException
            // (TaskCanceledException); treating that as shutdown used to kill the worker silently.
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                log.LogError(ex, "Polling loop error");
            }
            try { await Task.Delay(TimeSpan.FromSeconds(interval), stoppingToken); }
            catch (OperationCanceledException) { break; }
        }
    }
}
