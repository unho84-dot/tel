using TelegramBatchManager.Core;

namespace TelegramBatchManager.Telegram;

public enum MockFailureMode { Normal, Offline, RequestLimited, AccessDenied, PartialFailure, LostResponse }
public sealed record MockMessage(Guid Id, long ChatId, bool IsOutgoing, DateTimeOffset SentAt, string Text);
public sealed record MockDeleteResult(int Requested, int Deleted, int Failed, int Unknown, int Remaining);

/// <summary>In-memory Demo service. It never loads credentials or calls Telegram.</summary>
public sealed class MockTelegramService : ITelegramService
{
    private readonly List<Chat> _chats;
    private readonly Dictionary<long, List<MockMessage>> _messages = [];
    private readonly object _gate = new();
    public MockFailureMode FailureMode { get; set; }
    public TimeSpan ResponseDelay { get; set; }
    public bool IsDemo => true;

    public MockTelegramService(int chatCount = 10)
    {
        if (chatCount is < 1 or > 500) throw new ArgumentOutOfRangeException(nameof(chatCount), "Demo 대화방 수는 1~500개여야 합니다.");
        _chats = Enumerable.Range(1, chatCount).Select(index =>
        {
            var kind = ((index - 1) % 4) switch { 0 => ChatKind.Private, 1 => ChatKind.BasicGroup, 2 => ChatKind.Supergroup, _ => ChatKind.Channel };
            var prefix = kind switch { ChatKind.Private => "테스트 사용자", ChatKind.Channel => "테스트 채널", _ => "테스트 그룹" };
            return new Chat(-100000000L - index, $"{prefix} {index:000}", kind, index % 2 == 0, $"demo_{index:000}");
        }).ToList();
    }

    public Task<IReadOnlyList<Chat>> GetChatsAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate) return Task.FromResult<IReadOnlyList<Chat>>(_chats.ToArray());
    }

    public async Task<DeliveryResult> SendAsync(long chatId, string text, CancellationToken cancellationToken)
    {
        if (ResponseDelay > TimeSpan.Zero) await Task.Delay(ResponseDelay, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        if (FailureMode == MockFailureMode.Offline) return new(false, false, "DEMO 연결 끊김");
        if (FailureMode == MockFailureMode.RequestLimited) return new(false, false, "DEMO 요청 제한");
        if (FailureMode == MockFailureMode.AccessDenied) return new(false, false, "DEMO 대화방 접근 권한 없음");
        if (!_chats.Any(x => x.Id == chatId)) return new(false, false, "DEMO 대화방을 찾을 수 없습니다.");
        if (FailureMode == MockFailureMode.PartialFailure && Math.Abs(chatId) % 3 == 0) return new(false, false, "DEMO 일부 대상 실패");
        lock (_gate)
        {
            if (!_messages.TryGetValue(chatId, out var list)) _messages[chatId] = list = [];
            list.Add(new(Guid.NewGuid(), chatId, true, DateTimeOffset.UtcNow, text));
        }
        return FailureMode == MockFailureMode.LostResponse
            ? new(true, false, "DEMO 요청 후 응답 유실")
            : new(true, true);
    }

    public Task<OperationResult> SetProtectionAsync(long chatId, bool enabled, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            var index = _chats.FindIndex(x => x.Id == chatId);
            if (index < 0) return Task.FromResult(new OperationResult(false, "DEMO 대화방을 찾을 수 없습니다."));
            if (FailureMode == MockFailureMode.AccessDenied) return Task.FromResult(new OperationResult(false, "DEMO 권한 부족"));
            _chats[index] = _chats[index] with { Protected = enabled };
            return Task.FromResult(new OperationResult(true, enabled ? "콘텐츠 보호 켜짐 (DEMO)" : "콘텐츠 보호 꺼짐 (DEMO)"));
        }
    }

    public Task<OperationResult> DeleteOwnMessagesAsync(long chatId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var result = DeleteOwnMessagesDetailed(chatId);
        return Task.FromResult(result.Failed == 0 && result.Unknown == 0
            ? new OperationResult(true, $"DEMO 가상 내 메시지 {result.Deleted}건 삭제; 잔존 {result.Remaining}건")
            : new OperationResult(false, $"DEMO 일부 삭제 · 성공 {result.Deleted}, 실패 {result.Failed}, 결과 미확인 {result.Unknown}, 잔존 {result.Remaining}"));
    }

    public int SeedMessages(long chatId, int count, int ownEvery = 1)
    {
        if (!_chats.Any(x => x.Id == chatId)) throw new ArgumentException("가상 대화방이 없습니다.", nameof(chatId));
        if (count is < 0 or > 10_000) throw new ArgumentOutOfRangeException(nameof(count), "가상 메시지는 한 번에 0~10,000건까지 만들 수 있습니다.");
        if (ownEvery < 0) throw new ArgumentOutOfRangeException(nameof(ownEvery));
        lock (_gate)
        {
            if (!_messages.TryGetValue(chatId, out var list)) _messages[chatId] = list = [];
            for (var i = 1; i <= count; i++) list.Add(new(Guid.NewGuid(), chatId, ownEvery > 0 && i % ownEvery == 0,
                DateTimeOffset.UtcNow.AddTicks(-count + i), $"DEMO 가상 메시지 {i:00000}"));
            return list.Count;
        }
    }

    public IReadOnlyList<MockMessage> GetMessages(long chatId)
    {
        lock (_gate) return _messages.TryGetValue(chatId, out var list) ? list.ToArray() : [];
    }

    public MockDeleteResult PreviewDeleteOwnMessages(long chatId)
    {
        lock (_gate)
        {
            var items = _messages.GetValueOrDefault(chatId) ?? [];
            var count = items.Count(x => x.IsOutgoing);
            return new(count, count, 0, 0, items.Count - count);
        }
    }

    public MockDeleteResult DeleteOwnMessagesDetailed(long chatId)
    {
        lock (_gate)
        {
            var items = _messages.GetValueOrDefault(chatId);
            if (items is null) return new(0, 0, 0, 0, 0);
            var own = items.Where(x => x.IsOutgoing).ToArray();
            if (FailureMode == MockFailureMode.AccessDenied) return new(own.Length, 0, own.Length, 0, items.Count);
            if (FailureMode == MockFailureMode.LostResponse) return new(own.Length, 0, 0, own.Length, items.Count);
            var deleteCount = FailureMode == MockFailureMode.PartialFailure ? own.Length / 2 : own.Length;
            var deletedIds = own.Take(deleteCount).Select(x => x.Id).ToHashSet();
            items.RemoveAll(x => deletedIds.Contains(x.Id));
            var failed = own.Length - deleteCount;
            return new(own.Length, deleteCount, failed, 0, items.Count);
        }
    }
}
