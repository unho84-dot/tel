using System.Windows;
using TelegramBatchManager.Core;

namespace TelegramBatchManager.App;

internal sealed class WpfUserConfirmation : IUserConfirmation
{
    public Task<bool> ConfirmImmediateDeliveryAsync(string message, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var answer = MessageBox.Show(message, "지난 예약 시각", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
        return Task.FromResult(answer == MessageBoxResult.Yes);
    }
}
