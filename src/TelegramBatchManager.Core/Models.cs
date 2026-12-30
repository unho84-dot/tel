namespace TelegramBatchManager.Core;

public enum DeliveryState { Draft, Scheduled, Queued, Sending, Sent, PartialFailure, Failed, Unknown, Paused, Cancelled, Elapsed }
public enum ScheduleState { Pending, Running, Completed, Failed, Paused, Cancelled, Elapsed, Unknown, Interrupted }
public enum ChatKind { Private, BasicGroup, Supergroup, Channel }

public sealed class SendTab
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public string Name { get; set; } = "일괄 발송";
    public DateOnly ScheduleDate { get; set; } = DateOnly.FromDateTime(DateTime.Today);
    public List<MessageRow> Rows { get; set; } = [];
    public HashSet<long> SelectedChatIds { get; set; } = [];
}

public sealed class MessageRow
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public int Order { get; set; }
    public bool IsSelected { get; set; }
    public string Text { get; set; } = "";
    public string TimeText { get; set; } = "";
    public string DateText { get; set; } = "";
    public DeliveryState State { get; set; } = DeliveryState.Draft;
}

public sealed record Chat(long Id, string Name, ChatKind Kind, bool Protected, string? Username = null, string? Phone = null);

public sealed record ScheduleRecord(Guid ScheduleId, Guid TabId, Guid RowId, Guid BatchId, string Message,
    IReadOnlyList<long> ChatIds, DateTimeOffset ScheduledAt, ScheduleState State, int SuccessCount = 0,
    int FailureCount = 0, int UnknownCount = 0, string? Error = null, int NotSentCount = 0, int RowOrder = 0, bool IsImmediate = false, int CancelledCount = 0, bool WasRequeued = false, Guid? RequeuedFromScheduleId = null)
{
    public DateTimeOffset ScheduledAtLocal => ScheduledAt.ToLocalTime();
    public bool CanRequeue => State == ScheduleState.Elapsed && !WasRequeued;
    public bool CanRetryRecipients => (State is ScheduleState.Failed or ScheduleState.Interrupted or ScheduleState.Unknown) && (FailureCount > 0 || NotSentCount > 0);
    public int OutstandingRecipientCount => State switch
    {
        ScheduleState.Pending => Math.Max(0, ChatIds.Count - CancelledCount),
        ScheduleState.Running or ScheduleState.Paused => Math.Max(0, ChatIds.Count - SuccessCount - FailureCount - UnknownCount - CancelledCount),
        ScheduleState.Interrupted or ScheduleState.Unknown => Math.Max(0, NotSentCount + UnknownCount),
        _ => 0
    };
    public string StatusText => State switch
    {
        ScheduleState.Pending => IsImmediate ? "발송 대기" : "예약 대기",
        ScheduleState.Running => "발송 중",
        ScheduleState.Completed => "완료",
        ScheduleState.Failed => "실패",
        ScheduleState.Paused => "일시정지",
        ScheduleState.Cancelled => "취소",
        ScheduleState.Elapsed => "시간경과",
        ScheduleState.Unknown => "결과 미확인",
        ScheduleState.Interrupted => "중단 · 미발송 포함",
        _ => State.ToString()
    };
}

public sealed record SendQueueItem(Guid RecipientJobId, Guid ScheduleId, Guid TabId, Guid RowId, Guid BatchId,
    long ChatId, string Message, int RowOrder, DateTimeOffset ScheduledAt);
public sealed record RecipientJobSnapshot(long ChatId, string Status, string? Error);
public sealed record MessageTemplate(Guid Id, string Name, string Text, DateTimeOffset UpdatedAt);

public sealed record StartupRecoveryResult(int ElapsedSchedules, int InterruptedSchedules, int FutureSchedules);

public sealed record MessageRowSnapshot(Guid Id, int Order, bool IsSelected, string Message, string Time, string Date, string Status,
    Guid? ActiveScheduleId = null, Guid? ActiveBatchId = null, int Revision = 0);
public sealed record SendTabSnapshot(Guid Id, string Name, DateTime ScheduleDate, IReadOnlyList<MessageRowSnapshot> Rows, IReadOnlyList<long> SelectedChatIds);
public sealed record WorkspaceSnapshot(IReadOnlyList<SendTabSnapshot> Tabs, Guid? SelectedTabId);

public interface IWorkspaceRepository
{
    Task<WorkspaceSnapshot> LoadAsync(CancellationToken cancellationToken = default);
    Task SaveAsync(WorkspaceSnapshot snapshot, IReadOnlyList<Chat> knownChats, CancellationToken cancellationToken = default);
}

public static class TimeInput
{
    public static bool TryParse(string? input, out TimeOnly time)
    {
        time = default;
        var value = (input ?? "").Trim();
        if (value.Length == 0) return false;
        if (TimeOnly.TryParseExact(value, ["H:mm", "HH:mm", "H:mm:ss", "HH:mm:ss"],
                System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out time)) return true;
        if (!value.All(char.IsAsciiDigit) || value.Length > 6) return false;
        var padded = value.PadLeft(value.Length <= 4 ? 4 : 6, '0');
        if (padded.Length == 4)
            return TimeOnly.TryParseExact(padded, "HHmm", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out time);
        return TimeOnly.TryParseExact(padded, "HHmmss", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out time);
    }

    public static DateTimeOffset Combine(DateOnly date, TimeOnly time, TimeZoneInfo? zone = null)
    {
        zone ??= TimeZoneInfo.Local;
        var local = date.ToDateTime(time, DateTimeKind.Unspecified);
        if (zone.IsInvalidTime(local)) throw new ArgumentException("선택한 시간은 시간대 변경으로 존재하지 않습니다.");
        return new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(local, zone));
    }
}
