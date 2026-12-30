using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TelegramBatchManager.Core;
using TelegramBatchManager.Infrastructure;

namespace TelegramBatchManager.Scheduler;

/// <summary>Consumes persistent per-recipient jobs with a single rate-limited sender and tab round-robin selection.</summary>
public sealed class PersistentSendWorker(IScheduleRepository repository, ITelegramService telegram, ILogger<PersistentSendWorker> logger, TimeProvider timeProvider) : BackgroundService
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan SendInterval = TimeSpan.FromMilliseconds(700);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var item = await repository.ClaimNextRecipientAsync(timeProvider.GetUtcNow(), stoppingToken);
                if (item is null)
                {
                    await Task.Delay(PollInterval, timeProvider, stoppingToken);
                    continue;
                }

                try
                {
                    var result = await telegram.SendAsync(item.ChatId, item.Message, stoppingToken);
                    var state = result.Confirmed ? "Sent" : result.Accepted ? "Unknown" : "Failed";
                    await repository.FinishRecipientAsync(item.ScheduleId, item.ChatId, state, result.Error, stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    await repository.FinishRecipientAsync(item.ScheduleId, item.ChatId, "Unknown",
                        "작업 중단 시점에 서버 발송 결과를 확인할 수 없습니다.", CancellationToken.None);
                    break;
                }
                catch (Exception ex)
                {
                    await repository.FinishRecipientAsync(item.ScheduleId, item.ChatId, "Unknown", ex.GetType().Name, CancellationToken.None);
                    logger.LogWarning("발송 결과를 확인할 수 없는 오류 유형: {Reason}", ex.GetType().Name);
                }

                if (!stoppingToken.IsCancellationRequested) await Task.Delay(SendInterval, timeProvider, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                logger.LogError("발송 대기열 처리 중 오류 유형: {Reason}", ex.GetType().Name);
                await Task.Delay(TimeSpan.FromSeconds(1), timeProvider, stoppingToken);
            }
        }
    }
}
