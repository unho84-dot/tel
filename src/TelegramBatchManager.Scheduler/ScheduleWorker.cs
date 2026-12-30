using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TelegramBatchManager.Infrastructure;

namespace TelegramBatchManager.Scheduler;

/// <summary>Turns due reservations into already-persisted per-recipient queue work without sending.</summary>
public sealed class ScheduleWorker(IScheduleRepository repository, ILogger<ScheduleWorker> logger, TimeProvider timeProvider) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var dispatched = await repository.ClaimNextDueAsync(timeProvider.GetUtcNow(), stoppingToken);
                if (dispatched is null) await Task.Delay(TimeSpan.FromMilliseconds(200), timeProvider, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                logger.LogError("예약 디스패치 오류 유형: {Reason}", ex.GetType().Name);
                await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken);
            }
        }
    }
}
