using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TelegramBatchManager.Core;
using TelegramBatchManager.Infrastructure;

namespace TelegramBatchManager.App;

public partial class MessageRowViewModel : ObservableObject
{
    public Guid Id { get; }
    [ObservableProperty] private bool isSelected;
    private string _message = "";
    private string _time = "";
    private string _date = "";
    public string Message { get => _message; set { if (!IsLocked && SetProperty(ref _message, value)) ResetDraftState(); } }
    public string Time { get => _time; set { if (!IsLocked && SetProperty(ref _time, value)) ResetDraftState(); } }
    public string Date { get => _date; set { if (!IsLocked && SetProperty(ref _date, value)) ResetDraftState(); } }
    [ObservableProperty] private string status = "작성대기";
    [ObservableProperty] private Guid? activeScheduleId;
    [ObservableProperty] private Guid? activeBatchId;
    [ObservableProperty] private int revision;
    public int Number { get; set; }
    public bool IsLocked => Status is "예약대기" or "발송대기" or "발송중";
    public bool CanCreateJob => ActiveScheduleId is null && Status is "작성대기";
    partial void OnStatusChanged(string value) { OnPropertyChanged(nameof(IsLocked)); OnPropertyChanged(nameof(CanCreateJob)); }
    partial void OnActiveScheduleIdChanged(Guid? value) => OnPropertyChanged(nameof(CanCreateJob));
    private void ResetDraftState() { if (ActiveScheduleId is null) Status = "작성대기"; }
    public MessageRowViewModel(Guid? id = null) => Id = id ?? Guid.NewGuid();
}

public partial class RecipientViewModel(Chat chat) : ObservableObject
{
    public long ChatId => chat.Id;
    public string Name => chat.Name;
    public string Kind => chat.Kind switch { ChatKind.Private => "개인", ChatKind.BasicGroup => "그룹", ChatKind.Supergroup => "슈퍼그룹", _ => "채널" };
    public string ProtectedText => chat.Protected ? "켜짐" : "꺼짐";
    [ObservableProperty] private bool isSelected;
}

public partial class RetryRecipientViewModel(long chatId, string name, string status) : ObservableObject
{
    public long ChatId { get; } = chatId;
    public string Name { get; } = name;
    public string Status { get; } = status;
    [ObservableProperty] private bool isSelected;
}

public partial class TemplateViewModel(Guid id, string name, string text) : ObservableObject
{
    public Guid Id { get; } = id;
    [ObservableProperty] private string name = name;
    [ObservableProperty] private string text = text;
}

public partial class SendTabViewModel : ObservableObject
{
    public Guid Id { get; }
    [ObservableProperty] private string name;
    [ObservableProperty] private DateTime scheduleDate = DateTime.Today;
    public ObservableCollection<MessageRowViewModel> Rows { get; } = [];
    public ObservableCollection<RecipientViewModel> Recipients { get; } = [];
    public SendTabViewModel(string name, IEnumerable<Chat> chats, Guid? id = null, bool createRows = true)
    {
        Id = id ?? Guid.NewGuid();
        this.name = name;
        foreach (var chat in chats) Recipients.Add(new RecipientViewModel(chat));
        if (createRows) for (var i = 1; i <= 10; i++) Rows.Add(new MessageRowViewModel { Number = i });
    }
}

public partial class MainViewModel : ObservableObject
{
    private readonly ITelegramService _telegram;
    private readonly IScheduleRepository _schedules;
    private readonly IWorkspaceRepository _workspace;
    private readonly IMessageTemplateRepository _templateRepository;
    private readonly IUserConfirmation _confirmation;
    private readonly TimeProvider _timeProvider;
    private readonly SemaphoreSlim _saveGate = new(1,1);
    private readonly HashSet<Guid> _runningRows = [];
    private IReadOnlyList<Chat> _chatCache = [];
    private readonly HashSet<Guid> _pausedTabs = [];
    private bool _initialized;
    private bool _isApplyingEdit;
    public ObservableCollection<SendTabViewModel> Tabs { get; } = [];
    public ObservableCollection<ScheduleRecord> ScheduleRows { get; } = [];
    public ObservableCollection<TemplateViewModel> Templates { get; } = [];
    public ObservableCollection<string> Activity { get; } = [];
    [ObservableProperty] private SendTabViewModel? selectedTab;
    [ObservableProperty] private string currentPage = "일괄 발송";
    [ObservableProperty] private string statusText = "DEMO MODE · 실제 텔레그램 계정과 분리됨";
    [ObservableProperty] private string clockText = DateTime.Now.ToString("HH:mm:ss");
    [ObservableProperty] private string message = "";
    [ObservableProperty] private bool globalPaused;
    [ObservableProperty] private TemplateViewModel? selectedTemplate;

    public int SelectedRecipientCount => SelectedTab?.Recipients.Count(x => x.IsSelected) ?? 0;
    public IEnumerable<RecipientViewModel> GroupRecipients => SelectedTab?.Recipients.Where(x => x.Kind is "그룹" or "슈퍼그룹") ?? [];
    public int DraftMessageCount => SelectedTab?.Rows.Count(x => !string.IsNullOrWhiteSpace(x.Message)) ?? 0;
    public bool SelectedTabPaused => SelectedTab is not null && _pausedTabs.Contains(SelectedTab.Id);
    public int PendingCount => ScheduleRows.Count(x => x.State == ScheduleState.Pending);
    public int CompletedCount => ScheduleRows.Sum(x => x.SuccessCount);
    public int OutstandingWorkCount => ScheduleRows.Sum(x => x.OutstandingRecipientCount);
    public DateTimeOffset? NextPendingAt => ScheduleRows
        .Where(x => x.State == ScheduleState.Pending && !x.IsImmediate)
        .Select(x => (DateTimeOffset?)x.ScheduledAt)
        .Min();

    public MainViewModel(ITelegramService telegram, IScheduleRepository schedules, IWorkspaceRepository workspace, IMessageTemplateRepository templateRepository, IUserConfirmation confirmation, TimeProvider timeProvider)
    {
        _telegram = telegram; _schedules = schedules; _workspace = workspace; _templateRepository = templateRepository; _confirmation = confirmation; _timeProvider = timeProvider;
    }

    public async Task InitializeAsync()
    {
        if (_initialized) return;
        _initialized = true;
        GlobalPaused = await _schedules.IsGlobalPausedAsync();
        _pausedTabs.UnionWith(await _schedules.GetPausedTabsAsync());
        _chatCache = await _telegram.GetChatsAsync(CancellationToken.None);
        var snapshot = await _workspace.LoadAsync();
        foreach (var template in await _templateRepository.ListTemplatesAsync()) Templates.Add(new(template.Id, template.Name, template.Text));
        foreach (var item in snapshot.Tabs)
        {
            var tab = NewTab(item.Name,item.Id,false); tab.ScheduleDate=item.ScheduleDate; tab.Rows.Clear();
            foreach(var saved in item.Rows)
            {
                var row = new MessageRowViewModel(saved.Id) { Number=saved.Order,IsSelected=saved.IsSelected,Message=saved.Message,Time=saved.Time,Date=saved.Date,Status=saved.Status,ActiveScheduleId=saved.ActiveScheduleId,ActiveBatchId=saved.ActiveBatchId,Revision=saved.Revision };
                tab.Rows.Add(row); AttachRow(tab,row);
            }
            foreach(var recipient in tab.Recipients) recipient.IsSelected=item.SelectedChatIds.Contains(recipient.ChatId);
            Tabs.Add(tab);
        }
        if (Tabs.Count == 0) { var first = NewTab("일괄 발송 1"); Tabs.Add(first); }
        SelectedTab = Tabs.FirstOrDefault(x=>x.Id==snapshot.SelectedTabId) ?? Tabs[0];
        await RefreshSchedulesAsync();
        _ = SaveWorkspaceAsync();
        Append("DEMO MODE 시작 · 모든 대화방과 전송 결과는 가상 데이터입니다.");
    }

    private SendTabViewModel NewTab(string name, Guid? id=null, bool createRows=true)
    {
        var tab = new SendTabViewModel(name, _chatCache,id,createRows);
        tab.PropertyChanged += (_, args) => { if (args.PropertyName is nameof(SendTabViewModel.Name) or nameof(SendTabViewModel.ScheduleDate)) _ = SaveWorkspaceAsync(); };
        foreach (var recipient in tab.Recipients) recipient.PropertyChanged += (_, args) => { if (args.PropertyName == nameof(RecipientViewModel.IsSelected)) OnPropertyChanged(nameof(SelectedRecipientCount)); };
        foreach (var recipient in tab.Recipients) recipient.PropertyChanged += (_, args) => { if(args.PropertyName==nameof(RecipientViewModel.IsSelected)) _=SaveWorkspaceAsync(); };
        foreach (var row in tab.Rows) AttachRow(tab, row);
        return tab;
    }

    private void AttachRow(SendTabViewModel tab, MessageRowViewModel row) => row.PropertyChanged += (_, args) =>
    {
        if (ReferenceEquals(tab, SelectedTab) && args.PropertyName == nameof(MessageRowViewModel.Message)) OnPropertyChanged(nameof(DraftMessageCount));
        if (args.PropertyName == nameof(MessageRowViewModel.Message)
            && (row.Status is "발송완료" or "일부실패" or "결과미확인" or "취소" or "시간경과" or "중단 · 미발송 포함"))
        {
            _isApplyingEdit = true;
            row.ActiveScheduleId = null; row.ActiveBatchId = null; row.Revision++; row.Status = "작성대기";
            _isApplyingEdit = false;
        }
        if (!_isApplyingEdit && (args.PropertyName is nameof(MessageRowViewModel.Message) or nameof(MessageRowViewModel.Time) or nameof(MessageRowViewModel.Date) or nameof(MessageRowViewModel.IsSelected) or nameof(MessageRowViewModel.Status) or nameof(MessageRowViewModel.ActiveScheduleId) or nameof(MessageRowViewModel.ActiveBatchId) or nameof(MessageRowViewModel.Revision))) _ = SaveWorkspaceAsync();
        if (!_isApplyingEdit && args.PropertyName == nameof(MessageRowViewModel.Message) && ReferenceEquals(tab.Rows.LastOrDefault(), row)
            && !string.IsNullOrWhiteSpace(row.Message) && tab.Rows.Count < 100)
            AddRow(tab);
    };

    private void AddRow(SendTabViewModel tab)
    {
        var row = new MessageRowViewModel { Number = tab.Rows.Count + 1 };
        AttachRow(tab, row);
        tab.Rows.Add(row);
    }

    partial void OnSelectedTabChanged(SendTabViewModel? value) { OnPropertyChanged(nameof(SelectedRecipientCount)); OnPropertyChanged(nameof(DraftMessageCount)); OnPropertyChanged(nameof(SelectedTabPaused)); OnPropertyChanged(nameof(GroupRecipients)); _ = SaveWorkspaceAsync(); }
    [RelayCommand]
    private void Navigate(string? page) { if (!string.IsNullOrWhiteSpace(page)) CurrentPage = page; }

    [RelayCommand]
    private async Task AddTemplateAsync()
    {
        var item = new TemplateViewModel(Guid.NewGuid(), $"새 템플릿 {Templates.Count + 1}", "");
        Templates.Add(item); SelectedTemplate = item;
        await _templateRepository.SaveTemplateAsync(new(item.Id, item.Name, item.Text, _timeProvider.GetUtcNow()));
        Append("메시지 템플릿 추가");
    }

    [RelayCommand]
    private async Task SaveTemplateAsync()
    {
        if (SelectedTemplate is null || string.IsNullOrWhiteSpace(SelectedTemplate.Name)) return;
        await _templateRepository.SaveTemplateAsync(new(SelectedTemplate.Id, SelectedTemplate.Name.Trim(), SelectedTemplate.Text, _timeProvider.GetUtcNow()));
        Append($"템플릿 저장 · {SelectedTemplate.Name.Trim()}");
    }

    [RelayCommand]
    private async Task DeleteTemplateAsync()
    {
        if (SelectedTemplate is null) return;
        var item = SelectedTemplate;
        await _templateRepository.DeleteTemplateAsync(item.Id);
        Templates.Remove(item); SelectedTemplate = null;
        Append($"템플릿 삭제 · {item.Name}");
    }

    [RelayCommand]
    private async Task ApplyTemplateAsync()
    {
        if (SelectedTemplate is null || SelectedTab is null) return;
        var rows = SelectedTab.Rows.Where(x => x.IsSelected && !x.IsLocked).ToArray();
        if (rows.Length == 0) { Append("템플릿 적용 실패 · 현재 탭에서 잠기지 않은 메시지 행을 선택하세요."); return; }
        foreach (var row in rows) row.Message = SelectedTemplate.Text;
        await SaveWorkspaceAsync();
        Append($"템플릿 적용 · {rows.Length}개 행");
    }

    [RelayCommand]
    private void AddTab()
    {
        var tab = NewTab($"일괄 발송 {Tabs.Count + 1}"); Tabs.Add(tab); SelectedTab = tab;
        _ = SaveWorkspaceAsync();
        Append($"발송 탭 추가 · {tab.Name}");
    }

    [RelayCommand]
    private void AddMessageRow()
    {
        if (SelectedTab is null || SelectedTab.Rows.Count >= 100) return;
        AddRow(SelectedTab);
    }

    [RelayCommand]
    private void AddTenMessageRows()
    {
        if (SelectedTab is null) return;
        for (var i = 0; i < 10 && SelectedTab.Rows.Count < 100; i++) AddMessageRow();
    }

    [RelayCommand]
    private Task RefreshSchedules() => RefreshSchedulesAsync();

    private async Task RefreshSchedulesAsync()
    {
        ScheduleRows.Clear();
        foreach (var item in await _schedules.ListAsync()) ScheduleRows.Add(item);
        foreach (var tab in Tabs)
            foreach (var row in tab.Rows)
            {
                var schedule = row.ActiveScheduleId is null ? null : ScheduleRows.FirstOrDefault(x => x.ScheduleId == row.ActiveScheduleId);
                if (schedule is null && row.ActiveScheduleId is null)
                {
                    schedule = ScheduleRows.LastOrDefault(x => x.TabId == tab.Id && x.RowId == row.Id && (x.State is ScheduleState.Pending or ScheduleState.Running));
                    if (schedule is not null) { row.ActiveScheduleId = schedule.ScheduleId; row.ActiveBatchId = schedule.BatchId; }
                }
                if (schedule is not null) row.Status = schedule.State switch
                {
                    ScheduleState.Pending => schedule.IsImmediate ? "발송대기" : "예약대기", ScheduleState.Running => "발송중", ScheduleState.Completed => "발송완료",
                    ScheduleState.Failed => "일부실패", ScheduleState.Unknown => "결과미확인", ScheduleState.Cancelled => "취소", ScheduleState.Elapsed => "시간경과",
                    ScheduleState.Interrupted => "중단 · 미발송 포함", _ => "일시정지"
                };
            }
        OnPropertyChanged(nameof(PendingCount)); OnPropertyChanged(nameof(CompletedCount));
        OnPropertyChanged(nameof(OutstandingWorkCount)); OnPropertyChanged(nameof(NextPendingAt));
        _ = SaveWorkspaceAsync();
    }

    [RelayCommand]
    private void CopyTab()
    {
        if (SelectedTab is null) return;
        var source = SelectedTab; var copy = NewTab($"{source.Name} 복사"); copy.ScheduleDate = source.ScheduleDate; copy.Rows.Clear();
        foreach (var item in source.Rows)
        {
            var row = new MessageRowViewModel { Number = copy.Rows.Count + 1, IsSelected = item.IsSelected, Message = item.Message, Time = item.Time, Date = item.Date, Status = "작성대기" };
            copy.Rows.Add(row); AttachRow(copy,row);
        }
        foreach (var recipient in copy.Recipients) recipient.IsSelected = source.Recipients.Any(x => x.ChatId == recipient.ChatId && x.IsSelected);
        Tabs.Insert(Math.Max(0,Tabs.IndexOf(source)+1),copy); SelectedTab=copy; _=SaveWorkspaceAsync();
        Append($"탭 복사 · {copy.Name} · 예약 작업은 복사하지 않았습니다.");
    }

    [RelayCommand]
    private async Task DeleteTabAsync()
    {
        if (SelectedTab is null || Tabs.Count <= 1) { Append("마지막 발송 탭은 삭제할 수 없습니다."); return; }
        var tab=SelectedTab;
        var active=(await _schedules.ListAsync()).Any(x=>x.TabId==tab.Id&&(x.State is ScheduleState.Pending or ScheduleState.Running));
        if (active) { Append($"삭제 보류 · {tab.Name}에 대기 또는 실행 중인 예약이 있습니다. 예약을 먼저 취소하거나 완료하세요."); return; }
        var index=Tabs.IndexOf(tab); Tabs.Remove(tab); SelectedTab=Tabs[Math.Clamp(index-1,0,Tabs.Count-1)]; await SaveWorkspaceAsync();
        Append($"탭 삭제 · {tab.Name}");
    }

    [RelayCommand]
    private void MoveTab(int direction)
    {
        if (SelectedTab is null) return;
        var index=Tabs.IndexOf(SelectedTab); var next=index+direction;
        if (next<0||next>=Tabs.Count) return;
        Tabs.Move(index,next); _=SaveWorkspaceAsync();
    }

    [RelayCommand] private void MoveTabUp() => MoveTab(-1);
    [RelayCommand] private void MoveTabDown() => MoveTab(1);

    private async Task SetSelectedTabPausedAsync(bool paused)
    {
        if (SelectedTab is null) return;
        await _schedules.SetTabPausedAsync(SelectedTab.Id,paused);
        if(paused)_pausedTabs.Add(SelectedTab.Id);else _pausedTabs.Remove(SelectedTab.Id);
        OnPropertyChanged(nameof(SelectedTabPaused));
        Append(paused ? $"[탭 일시정지] {SelectedTab.Name} · 미처리 작업을 보류합니다." : $"[탭 재개] {SelectedTab.Name} · 미처리 작업이 대기열로 돌아갑니다.");
    }

    [RelayCommand] private Task PauseSelectedTabAsync() => SetSelectedTabPausedAsync(true);
    [RelayCommand] private Task ResumeSelectedTabAsync() => SetSelectedTabPausedAsync(false);

    [RelayCommand]
    private async Task PauseAllAsync()
    {
        await _schedules.SetGlobalPausedAsync(true); GlobalPaused=true;
        Append("[전체 긴급 중지] 신규 전송 및 모든 미처리 예약/대기열 작업을 보류합니다. 이미 전송 중인 요청 결과는 계속 기록합니다.");
    }

    [RelayCommand]
    private async Task ResumeAllAsync()
    {
        await _schedules.SetGlobalPausedAsync(false); GlobalPaused=false;
        Append("[전체 재개] 전체 긴급 중지가 해제되었습니다. 개별 탭 일시정지 상태는 유지됩니다.");
    }

    [RelayCommand]
    private async Task RunRowAsync(MessageRowViewModel? row)
    {
        if (row is null) return;
        await RunRowsAsync([row]);
    }

    [RelayCommand]
    private async Task RunSelectedAsync()
    {
        if (SelectedTab is null) return;
        await RunRowsAsync(SelectedTab.Rows.Where(x => x.IsSelected).ToList());
    }

    [RelayCommand]
    private async Task RunAllAsync()
    {
        if (SelectedTab is null) return;
        await RunRowsAsync(SelectedTab.Rows.ToList());
    }

    private async Task RunRowsAsync(IReadOnlyList<MessageRowViewModel> rows)
    {
        var tab = SelectedTab;
        if (tab is null) return;
        var recipients = tab.Recipients.Where(x => x.IsSelected).Select(x => x.ChatId).Distinct().ToArray();
        if (recipients.Length == 0) { Append("실행하지 않음 · 대화방을 먼저 선택하세요."); return; }
        var runnable = rows.Where(x => !string.IsNullOrWhiteSpace(x.Message) && !_runningRows.Contains(x.Id) && x.CanCreateJob).ToArray();
        if (runnable.Length == 0) { Append("새 작업으로 등록할 초안이 없습니다. 등록된 작업은 대상별 재시도에서만 처리합니다."); return; }
        Append($"예상 처리량 · 메시지 {runnable.Length}개 × 대화방 {recipients.Length}개 = {runnable.Length * recipients.Length}건 (DEMO)");
        foreach (var row in runnable)
        {
            _runningRows.Add(row.Id);
            try
            {
                var immediate = string.IsNullOrWhiteSpace(row.Time);
                DateTimeOffset scheduledAt;
                if (immediate) scheduledAt = _timeProvider.GetUtcNow();
                else
                {
                    if (!TimeInput.TryParse(row.Time, out var clock)) { row.Status = "입력오류"; Append($"{row.Number}번 메시지 · 예약시간 형식 오류"); continue; }
                    if (!string.IsNullOrWhiteSpace(row.Date)
                        && !DateOnly.TryParse(row.Date, System.Globalization.CultureInfo.GetCultureInfo("ko-KR"), out _)
                        && !DateOnly.TryParse(row.Date, System.Globalization.CultureInfo.InvariantCulture, out _))
                    { row.Status = "입력오류"; Append($"{row.Number}번 메시지 · 예약날짜 형식 오류"); continue; }
                    var scheduleDate = string.IsNullOrWhiteSpace(row.Date) ? DateOnly.FromDateTime(tab.ScheduleDate)
                        : DateOnly.TryParse(row.Date, System.Globalization.CultureInfo.GetCultureInfo("ko-KR"), out var parsedDate) ? parsedDate
                        : DateOnly.Parse(row.Date, System.Globalization.CultureInfo.InvariantCulture);
                    scheduledAt = TimeInput.Combine(scheduleDate, clock);
                    if (scheduledAt <= _timeProvider.GetUtcNow())
                    {
                        var confirmed = await _confirmation.ConfirmImmediateDeliveryAsync($"{row.Number}번 메시지의 예약 시각이 이미 지났습니다. 선택한 {recipients.Length}개 대화방에 지금 발송 대기열로 보낼까요?");
                        if (!confirmed) { row.Status = "시간경과"; Append($"{row.Number}번 메시지 · 과거 예약 즉시 발송을 취소했습니다."); continue; }
                        immediate = true; scheduledAt = _timeProvider.GetUtcNow();
                    }
                }
                var record = new ScheduleRecord(Guid.NewGuid(), tab.Id, row.Id, Guid.NewGuid(), row.Message,
                    recipients, scheduledAt, ScheduleState.Pending, RowOrder: row.Number, IsImmediate: immediate);
                try { await _schedules.AddAsync(record); }
                catch (Microsoft.Data.Sqlite.SqliteException ex) when (ex.SqliteErrorCode == 19)
                {
                    row.Status = "중복 차단"; Append($"{row.Number}번 메시지 · 같은 행에 대기 중인 작업이 있어 중복 등록을 차단했습니다."); continue;
                }
                row.ActiveScheduleId = record.ScheduleId; row.ActiveBatchId = record.BatchId; row.Revision++;
                row.Status = immediate ? "발송대기" : "예약대기";
                Append(immediate
                    ? $"[즉시 발송 대기열 · DEMO] {tab.Name} · {row.Number}번 메시지 · 대상 {recipients.Length}명"
                    : $"[예약 등록 · DEMO] {tab.Name} · {row.Number}번 메시지 · {scheduledAt.ToLocalTime():yyyy-MM-dd HH:mm:ss} · 대상 {recipients.Length}명");
                await RefreshSchedulesAsync();
            }
            finally { _runningRows.Remove(row.Id); }
        }
    }

    [RelayCommand]
    private async Task CancelScheduleAsync(ScheduleRecord? record)
    {
        if (record is null) return;
        var cancelled = await _schedules.CancelAsync(record.ScheduleId);
        if (cancelled)
        {
            var tab = Tabs.FirstOrDefault(x => x.Id == record.TabId); var row = tab?.Rows.FirstOrDefault(x => x.Id == record.RowId);
            if (row is not null && row.ActiveScheduleId == record.ScheduleId)
            { row.ActiveScheduleId = null; row.ActiveBatchId = null; row.Status = "취소"; }
        }
        Append(cancelled ? $"[예약 취소 · DEMO] {record.TabId} · {record.ScheduleId}" : $"취소하지 못했습니다 · 이미 실행 중이거나 완료된 예약입니다.");
        await RefreshSchedulesAsync();
    }

    [RelayCommand]
    private async Task RequeueElapsedNowAsync(ScheduleRecord? record)
    {
        if (record is null || record.State != ScheduleState.Elapsed) return;
        var replacement = record with
        {
            ScheduleId = Guid.NewGuid(), BatchId = Guid.NewGuid(), ScheduledAt = _timeProvider.GetUtcNow(),
            State = ScheduleState.Pending, SuccessCount = 0, FailureCount = 0, UnknownCount = 0, NotSentCount = 0,
            Error = null, IsImmediate = true, CancelledCount = 0, WasRequeued = false, RequeuedFromScheduleId = record.ScheduleId
        };
        bool requeued;
        try { requeued = await _schedules.TryRequeueElapsedAsync(record.ScheduleId, replacement); }
        catch (Microsoft.Data.Sqlite.SqliteException ex) when (ex.SqliteErrorCode == 19)
        {
            Append("시간경과 예약을 다시 등록하지 못했습니다 · 같은 행에 다른 작업이 대기 중입니다."); return;
        }
        if (!requeued) { Append("시간경과 예약은 이미 재등록됐거나 상태가 변경되어 중복 등록하지 않았습니다."); await RefreshSchedulesAsync(); return; }
        var row = Tabs.FirstOrDefault(x => x.Id == replacement.TabId)?.Rows.FirstOrDefault(x => x.Id == replacement.RowId);
        if (row is not null) { row.ActiveScheduleId = replacement.ScheduleId; row.ActiveBatchId = replacement.BatchId; row.Revision++; row.Status = "발송대기"; }
        Append($"[시간경과 재등록 · DEMO] 대상 {replacement.ChatIds.Count}명 · 즉시 발송 대기열에 새 작업으로 등록했습니다.");
        await RefreshSchedulesAsync();
    }

    public async Task<IReadOnlyList<RetryRecipientViewModel>> GetRetryableRecipientsAsync(ScheduleRecord record)
    {
        if (!record.CanRetryRecipients) return [];
        var jobs = await _schedules.ListRecipientJobsAsync(record.ScheduleId);
        return jobs.Where(x => x.Status is "Failed" or "Pending" or "NotSent")
            .Select(x => new RetryRecipientViewModel(x.ChatId, _chatCache.FirstOrDefault(c => c.Id == x.ChatId)?.Name ?? $"대화방 {x.ChatId}", x.Status == "Failed" ? "실패" : "미발송"))
            .ToArray();
    }

    public async Task<bool> RetryRecipientsAsync(ScheduleRecord source, IReadOnlyCollection<long> selectedChatIds)
    {
        if (selectedChatIds.Count == 0) return false;
        var replacement = source with
        {
            ScheduleId = Guid.NewGuid(), BatchId = Guid.NewGuid(), ChatIds = selectedChatIds.Distinct().ToArray(),
            ScheduledAt = _timeProvider.GetUtcNow(), State = ScheduleState.Pending, SuccessCount = 0,
            FailureCount = 0, UnknownCount = 0, NotSentCount = 0, CancelledCount = 0, Error = null,
            IsImmediate = true, WasRequeued = false, RequeuedFromScheduleId = null
        };
        var created = await _schedules.TryRetryFailedRecipientsAsync(source.ScheduleId, selectedChatIds, replacement);
        if (created)
        {
            Append($"[재시도 · DEMO] {source.RowOrder}번 메시지 · 선택 대상 {selectedChatIds.Distinct().Count()}명 재시도 대기열 등록");
            await RefreshSchedulesAsync();
        }
        else Append($"[재시도 차단] {source.RowOrder}번 메시지 · 선택 대상이 재시도 가능한 실패/미발송 상태가 아닙니다.");
        return created;
    }

    [RelayCommand]
    private async Task RefreshChatsAsync()
    {
        _chatCache = await _telegram.GetChatsAsync(CancellationToken.None);
        foreach (var tab in Tabs)
        {
            var selected = tab.Recipients.Where(x => x.IsSelected).Select(x => x.ChatId).ToHashSet();
            tab.Recipients.Clear();
            foreach (var chat in _chatCache)
            {
                var recipient = new RecipientViewModel(chat) { IsSelected = selected.Contains(chat.Id) };
                recipient.PropertyChanged += (_, args) => { if (args.PropertyName == nameof(RecipientViewModel.IsSelected)) OnPropertyChanged(nameof(SelectedRecipientCount)); };
                tab.Recipients.Add(recipient);
            }
        }
        OnPropertyChanged(nameof(GroupRecipients)); OnPropertyChanged(nameof(SelectedRecipientCount));
        await SaveWorkspaceAsync();
        Append($"DEMO 대화방 목록 새로고침 · {_chatCache.Count}개 · 탭별 선택 상태 유지");
    }

    [RelayCommand]
    private async Task SetProtectionAsync(bool enabled)
    {
        var selected = SelectedTab?.Recipients.Where(x => x.IsSelected).ToArray() ?? [];
        if (selected.Length == 0) { Append("대화방을 선택하세요."); return; }
        foreach (var chat in selected)
        {
            var result = await _telegram.SetProtectionAsync(chat.ChatId, enabled, CancellationToken.None);
            Append(result.Succeeded ? $"[DEMO] {chat.Name} · 콘텐츠 보호 {(enabled ? "켜짐" : "꺼짐")}" : $"[DEMO 실패] {chat.Name} · {result.Detail}");
        }
        await RefreshChatsAsync();
    }

    [RelayCommand]
    private Task EnableProtectionAsync() => SetProtectionAsync(true);

    [RelayCommand]
    private Task DisableProtectionAsync() => SetProtectionAsync(false);

    [RelayCommand]
    private async Task DeleteOwnMessagesAsync()
    {
        var selected = SelectedTab?.Recipients.Where(x => x.IsSelected).ToArray() ?? [];
        if (selected.Length == 0) { Append("대화방을 선택하세요."); return; }
        foreach (var chat in selected)
        {
            var result = await _telegram.DeleteOwnMessagesAsync(chat.ChatId, CancellationToken.None);
            Append(result.Succeeded ? $"[DEMO] {chat.Name} · 가상 내 메시지 삭제" : $"[DEMO 실패] {chat.Name} · {result.Detail}");
        }
    }

    private void Append(string value)
    {
        Activity.Insert(0, $"{DateTime.Now:HH:mm:ss}  {value}");
        while (Activity.Count > 250) Activity.RemoveAt(Activity.Count - 1);
        OnPropertyChanged(nameof(PendingCount)); OnPropertyChanged(nameof(CompletedCount));
    }

    private async Task SaveWorkspaceAsync()
    {
        await _saveGate.WaitAsync();
        try
        {
            var tabs=Tabs.Select(tab=>new SendTabSnapshot(tab.Id,tab.Name,tab.ScheduleDate,
                tab.Rows.Select((row,index)=>new MessageRowSnapshot(row.Id,index+1,row.IsSelected,row.Message,row.Time,row.Date,row.Status,row.ActiveScheduleId,row.ActiveBatchId,row.Revision)).ToArray(),
                tab.Recipients.Where(x=>x.IsSelected).Select(x=>x.ChatId).ToArray())).ToArray();
            await _workspace.SaveAsync(new WorkspaceSnapshot(tabs,SelectedTab?.Id),_chatCache);
        }
        catch (Exception ex) { StatusText=$"DEMO MODE · 로컬 데이터 저장 오류 ({ex.GetType().Name})"; }
        finally { _saveGate.Release(); }
    }

    public async Task<PasteParseResult> PasteAsync(MessageRowViewModel startRow, string text)
    {
        if (SelectedTab is null) return new([], "발송 탭을 선택하세요.");
        var parsed = ExcelPasteParser.Parse(text);
        if (parsed.Error is not null) return parsed;
        var start = SelectedTab.Rows.IndexOf(startRow);
        if (start < 0) return new([], "붙여넣기 시작 행을 찾을 수 없습니다.");
        var plan = ExcelPastePlanner.Create(SelectedTab.Rows.Count, SelectedTab.Rows.Select(x => x.Status).ToArray(), start, parsed.Rows.Count);
        if (!plan.IsValid) return new([], plan.Error, plan.ErrorRow, 1);
        var finalCount = plan.FinalRowCount;
        var tab = SelectedTab;
        _isApplyingEdit = true;
        try
        {
            while (tab.Rows.Count < finalCount) AddRow(tab);
            for (var i = 0; i < parsed.Rows.Count; i++)
            {
                var target = tab.Rows[start + i]; var source = parsed.Rows[i];
                target.Message = source.Text; target.Time = source.TimeText; target.Date = source.DateText; target.Status = "작성대기";
            }
        }
        finally { _isApplyingEdit = false; }
        Append($"엑셀 붙여넣기 · {parsed.Rows.Count}행 적용");
        await SaveWorkspaceAsync();
        return parsed;
    }
}
