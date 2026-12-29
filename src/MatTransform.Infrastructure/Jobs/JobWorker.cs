using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace MatTransform.Infrastructure.Jobs;

/// <summary>Keeps every lane going as long as the program runs.</summary>
internal sealed class JobWorker(JobRunner runner, JobSignal signal, IServiceScopeFactory scopes, ILogger<JobWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        await Task.WhenAll(scope.ServiceProvider.GetServices<IJobHandler>().Select(handler => handler.Lane).Distinct().ToList().Select(lane => RunAsync(lane, stoppingToken)));
    }

    private async Task RunAsync(string lane, CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                while (await runner.RunNextAsync(lane, stop))
                {
                }
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex) // the database may be away for a while; the lane goes on when it is back
            {
                log.LogWarning("The jobs of {Lane} cannot be read at the moment: {Message}", lane, ex.Message);
            }

            await signal.WaitAsync(lane, stop).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }
}
