namespace TelegramBatchManager.Core;

public interface ITelegramService
{
    bool IsDemo { get; }
    Task<IReadOnlyList<Chat>> GetChatsAsync(CancellationToken cancellationToken);
    Task<DeliveryResult> SendAsync(long chatId, string text, CancellationToken cancellationToken);
    Task<OperationResult> SetProtectionAsync(long chatId, bool enabled, CancellationToken cancellationToken);
    Task<OperationResult> DeleteOwnMessagesAsync(long chatId, CancellationToken cancellationToken);
}

public sealed record DeliveryResult(bool Accepted, bool Confirmed, string? Error = null);
public sealed record OperationResult(bool Succeeded, string? Detail = null);

public interface IUserConfirmation
{
    Task<bool> ConfirmImmediateDeliveryAsync(string message, CancellationToken cancellationToken = default);
}
