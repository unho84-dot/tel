using TelegramBatchManager.Core;
using TelegramBatchManager.Infrastructure;
using TelegramBatchManager.Telegram;
using TelegramBatchManager.Scheduler;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Data.Sqlite;
using Xunit;

namespace TelegramBatchManager.Tests;

public sealed class CoreTests
{
    [Theory]
    [InlineData("930", 9, 30, 0)]
    [InlineData("0930", 9, 30, 0)]
    [InlineData("93000", 9, 30, 0)]
    [InlineData("093000", 9, 30, 0)]
    [InlineData("143025", 14, 30, 25)]
    [InlineData("09:30", 9, 30, 0)]
    [InlineData("09:30:00", 9, 30, 0)]
    public void Time_input_accepts_supported_formats(string raw, int hour, int minute, int second)
    {
        Assert.True(TimeInput.TryParse(raw, out var time));
        Assert.Equal(new TimeOnly(hour, minute, second), time);
    }

    [Theory]
    [InlineData("25:00:00")]
    [InlineData("09:65:00")]
    [InlineData("12:30:75")]
    [InlineData("hello")]
    public void Time_input_rejects_invalid_values(string raw) => Assert.False(TimeInput.TryParse(raw, out _));

    [Fact]
    public void Excel_parser_handles_quotes_tabs_and_embedded_newline_without_splitting_cell()
    {
        var result = ExcelPasteParser.Parse("첫 메시지\t0930\t2027-01-02\r\n\"둘째\t줄\n계속\"\t143025\t2027-01-03");
        Assert.Null(result.Error); Assert.Equal(2, result.Rows.Count);
        Assert.Equal("둘째\t줄\n계속", result.Rows[1].Text);
        Assert.Equal("143025", result.Rows[1].TimeText);
    }

    [Fact]
    public void Excel_parser_is_all_or_nothing_when_a_time_is_invalid()
    {
        var result = ExcelPasteParser.Parse("good\t0900\r\nbad\t2560");
        Assert.NotNull(result.Error); Assert.Empty(result.Rows); Assert.Equal(2, result.ErrorRow);
    }

    [Theory]
    [InlineData(1, 0, 10, 10)]
    [InlineData(10, 0, 10, 10)]
    [InlineData(30, 0, 10, 30)]
    [InlineData(100, 0, 10, 100)]
    [InlineData(30, 4, 10, 34)]
    [InlineData(10, 9, 10, 19)]
    public void Excel_paste_plan_computes_expansion_before_edit(int pasteRows, int startIndex, int existingRows, int expectedRows)
    {
        var plan = ExcelPastePlanner.Create(existingRows, Enumerable.Repeat("작성대기", existingRows).ToArray(), startIndex, pasteRows);
        Assert.True(plan.IsValid); Assert.Equal(expectedRows, plan.FinalRowCount);
    }

    [Fact]
    public void Excel_paste_plan_rejects_overflow_and_scheduled_rows_without_partial_edits()
    {
        var overflow = ExcelPastePlanner.Create(10, Enumerable.Repeat("작성대기", 10).ToArray(), 9, 92);
        var statuses = Enumerable.Repeat("작성대기", 10).ToArray(); statuses[8] = "예약대기";
        var protectedRow = ExcelPastePlanner.Create(10, statuses, 7, 4);
        Assert.False(overflow.IsValid); Assert.False(protectedRow.IsValid); Assert.Equal(2, protectedRow.ErrorRow);
    }

    [Fact]
    public async Task Schedule_repository_is_idempotent_and_freezes_recipients()
    {
        var folder = Path.Combine(Path.GetTempPath(), "tbm-v2-test-" + Guid.NewGuid().ToString("N"));
        var store = new SqliteScheduleRepository(Path.Combine(folder, "manager.db"));
        try
        {
            await store.InitializeAsync(); await store.InitializeAsync();
            var record = new ScheduleRecord(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "Mock body",
                [-1001, -1002], DateTimeOffset.UtcNow.AddHours(1), ScheduleState.Pending);
            await store.AddAsync(record);
            var loaded = Assert.Single(await store.ListAsync());
            Assert.Equal(record.ScheduleId, loaded.ScheduleId); Assert.Equal(2, loaded.ChatIds.Count);
            var duplicate = record with { ScheduleId = Guid.NewGuid(), BatchId = Guid.NewGuid(), Message = "duplicate" };
            await Assert.ThrowsAsync<Microsoft.Data.Sqlite.SqliteException>(() => store.AddAsync(duplicate));
            Assert.True(await store.CancelAsync(record.ScheduleId));
            Assert.False(await store.CancelAsync(record.ScheduleId));
            var cancelled = Assert.Single(await store.ListAsync());
            Assert.Equal(ScheduleState.Cancelled, cancelled.State); Assert.Equal(2, cancelled.CancelledCount);
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }

    [Fact]
    public async Task Scheduler_claims_multiple_due_tabs_once_without_losing_a_reservation()
    {
        var folder = Path.Combine(Path.GetTempPath(), "tbm-v2-test-" + Guid.NewGuid().ToString("N"));
        var store = new SqliteScheduleRepository(Path.Combine(folder, "manager.db"));
        try
        {
            await store.InitializeAsync();
            var dueAt = DateTimeOffset.UtcNow.AddSeconds(-1);
            var tabA = Guid.NewGuid(); var tabB = Guid.NewGuid();
            var a = new ScheduleRecord(Guid.NewGuid(), tabA, Guid.NewGuid(), Guid.NewGuid(), "A", [-1001], dueAt, ScheduleState.Pending);
            var b = new ScheduleRecord(Guid.NewGuid(), tabB, Guid.NewGuid(), Guid.NewGuid(), "B", [-1001, -1002], dueAt, ScheduleState.Pending);
            await store.AddAsync(a); await store.AddAsync(b);
            var first = await store.ClaimNextDueAsync(DateTimeOffset.UtcNow);
            var second = await store.ClaimNextDueAsync(DateTimeOffset.UtcNow);
            var third = await store.ClaimNextDueAsync(DateTimeOffset.UtcNow);
            Assert.NotNull(first); Assert.NotNull(second); Assert.Null(third);
            Assert.NotEqual(first!.TabId, second!.TabId);
            Assert.True(new HashSet<Guid> { a.ScheduleId, b.ScheduleId }.SetEquals([first.ScheduleId, second.ScheduleId]));
            Assert.Equal(2, (await store.ListAsync()).Count(x => x.State == ScheduleState.Running));
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }

    [Fact]
    public async Task Persistent_send_queue_round_robins_due_tabs_instead_of_draining_one_tab()
    {
        var folder = Path.Combine(Path.GetTempPath(), "tbm-v2-test-" + Guid.NewGuid().ToString("N"));
        var store = new SqliteScheduleRepository(Path.Combine(folder, "manager.db"));
        try
        {
            await store.InitializeAsync();
            var due = DateTimeOffset.UtcNow.AddSeconds(-1);
            var schedules = new[]
            {
                new ScheduleRecord(Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid(),"A",Enumerable.Range(1,100).Select(x=>(long)-1000-x).ToArray(),due,ScheduleState.Pending,RowOrder:1),
                new ScheduleRecord(Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid(),"B",Enumerable.Range(1,10).Select(x=>(long)-2000-x).ToArray(),due,ScheduleState.Pending,RowOrder:1),
                new ScheduleRecord(Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid(),"C",Enumerable.Range(1,5).Select(x=>(long)-3000-x).ToArray(),due,ScheduleState.Pending,RowOrder:1)
            };
            foreach (var item in schedules) await store.AddAsync(item);
            while (await store.ClaimNextDueAsync(DateTimeOffset.UtcNow) is not null) { }

            var first = Assert.IsType<SendQueueItem>(await store.ClaimNextRecipientAsync(DateTimeOffset.UtcNow));
            var second = Assert.IsType<SendQueueItem>(await store.ClaimNextRecipientAsync(DateTimeOffset.UtcNow));
            var third = Assert.IsType<SendQueueItem>(await store.ClaimNextRecipientAsync(DateTimeOffset.UtcNow));
            var fourth = Assert.IsType<SendQueueItem>(await store.ClaimNextRecipientAsync(DateTimeOffset.UtcNow));

            Assert.Equal(schedules[0].ScheduleId, first.ScheduleId);
            Assert.Equal(schedules[1].ScheduleId, second.ScheduleId);
            Assert.Equal(schedules[2].ScheduleId, third.ScheduleId);
            Assert.Equal(schedules[0].ScheduleId, fourth.ScheduleId);
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }

    [Fact]
    public async Task Persistent_send_queue_preserves_order_for_same_chat_while_serving_other_chats()
    {
        var folder = Path.Combine(Path.GetTempPath(), "tbm-v2-test-" + Guid.NewGuid().ToString("N"));
        var store = new SqliteScheduleRepository(Path.Combine(folder, "manager.db"));
        try
        {
            await store.InitializeAsync(); var now = DateTimeOffset.UtcNow;
            var earlier = new ScheduleRecord(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "earlier", [-1001], now.AddSeconds(-2), ScheduleState.Pending, RowOrder:1);
            var later = new ScheduleRecord(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "later", [-1001,-1002], now.AddSeconds(-1), ScheduleState.Pending, RowOrder:1);
            await store.AddAsync(earlier); await store.AddAsync(later);
            while (await store.ClaimNextDueAsync(DateTimeOffset.UtcNow) is not null) { }

            var first = Assert.IsType<SendQueueItem>(await store.ClaimNextRecipientAsync(DateTimeOffset.UtcNow));
            var otherChat = Assert.IsType<SendQueueItem>(await store.ClaimNextRecipientAsync(DateTimeOffset.UtcNow));
            Assert.Null(await store.ClaimNextRecipientAsync(DateTimeOffset.UtcNow));
            Assert.Equal(earlier.ScheduleId, first.ScheduleId); Assert.Equal(-1001, first.ChatId);
            Assert.Equal(later.ScheduleId, otherChat.ScheduleId); Assert.Equal(-1002, otherChat.ChatId);

            await store.FinishRecipientAsync(earlier.ScheduleId, -1001, "Sent", null);
            var sameChatNext = Assert.IsType<SendQueueItem>(await store.ClaimNextRecipientAsync(DateTimeOffset.UtcNow));
            Assert.Equal(later.ScheduleId, sameChatNext.ScheduleId); Assert.Equal(-1001, sameChatNext.ChatId);
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }

    [Fact]
    public async Task Tab_pause_and_global_emergency_stop_persist_and_block_dispatch_or_send_claims()
    {
        var folder = Path.Combine(Path.GetTempPath(), "tbm-v2-test-" + Guid.NewGuid().ToString("N"));
        var store = new SqliteScheduleRepository(Path.Combine(folder, "manager.db"));
        try
        {
            await store.InitializeAsync(); var now=DateTimeOffset.UtcNow; var tabA=Guid.NewGuid(); var tabB=Guid.NewGuid();
            var a=new ScheduleRecord(Guid.NewGuid(),tabA,Guid.NewGuid(),Guid.NewGuid(),"A",[-1001],now,ScheduleState.Pending);
            var b=new ScheduleRecord(Guid.NewGuid(),tabB,Guid.NewGuid(),Guid.NewGuid(),"B",[-1002],now,ScheduleState.Pending);
            await store.AddAsync(a); await store.AddAsync(b); await store.SetTabPausedAsync(tabA,true);
            Assert.Contains(tabA,await store.GetPausedTabsAsync());
            Assert.Equal(b.ScheduleId,(await store.ClaimNextDueAsync(now))?.ScheduleId);
            Assert.Null(await store.ClaimNextDueAsync(now));
            await store.SetGlobalPausedAsync(true); Assert.True(await store.IsGlobalPausedAsync());
            Assert.Null(await store.ClaimNextRecipientAsync(now));
            await store.SetGlobalPausedAsync(false);
            var work=await store.ClaimNextRecipientAsync(now);
            Assert.Equal(b.ScheduleId,work?.ScheduleId); Assert.Null(await store.ClaimNextDueAsync(now));
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }

    [Fact]
    public async Task Paused_tab_does_not_block_shared_chat_in_another_tab_and_resume_does_not_replay_missed_work()
    {
        foreach (var alreadyRunning in new[] { false, true })
        {
            var folder = Path.Combine(Path.GetTempPath(), "tbm-v2-test-" + Guid.NewGuid().ToString("N"));
            var store = new SqliteScheduleRepository(Path.Combine(folder, "manager.db"));
            try
            {
                await store.InitializeAsync();
                var now = DateTimeOffset.UtcNow.AddSeconds(-1);
                var tabA = Guid.NewGuid(); var tabB = Guid.NewGuid();
                var a = new ScheduleRecord(Guid.NewGuid(), tabA, Guid.NewGuid(), Guid.NewGuid(), "A", [-1001], now, ScheduleState.Pending, RowOrder: 1);
                var b = new ScheduleRecord(Guid.NewGuid(), tabB, Guid.NewGuid(), Guid.NewGuid(), "B", [-1001, -1002], now.AddMilliseconds(10), ScheduleState.Pending, RowOrder: 1);
                await store.AddAsync(a); await store.AddAsync(b);

                if (alreadyRunning)
                {
                    Assert.Equal(a.ScheduleId, (await store.ClaimNextDueAsync(DateTimeOffset.UtcNow))?.ScheduleId);
                    Assert.Equal(b.ScheduleId, (await store.ClaimNextDueAsync(DateTimeOffset.UtcNow))?.ScheduleId);
                }
                await store.SetTabPausedAsync(tabA, true);
                if (!alreadyRunning) Assert.Equal(b.ScheduleId, (await store.ClaimNextDueAsync(DateTimeOffset.UtcNow))?.ScheduleId);

                var first = Assert.IsType<SendQueueItem>(await store.ClaimNextRecipientAsync(DateTimeOffset.UtcNow));
                var second = Assert.IsType<SendQueueItem>(await store.ClaimNextRecipientAsync(DateTimeOffset.UtcNow));
                Assert.Equal(b.ScheduleId, first.ScheduleId); Assert.Equal(b.ScheduleId, second.ScheduleId);
                Assert.Equal(new HashSet<long> { -1001, -1002 }, new HashSet<long> { first.ChatId, second.ChatId });
                Assert.Null(await store.ClaimNextRecipientAsync(DateTimeOffset.UtcNow));
                await store.FinishRecipientAsync(b.ScheduleId, first.ChatId, "Sent", null);
                await store.FinishRecipientAsync(b.ScheduleId, second.ChatId, "Sent", null);

                await store.SetTabPausedAsync(tabA, false);
                Assert.Null(await store.ClaimNextDueAsync(DateTimeOffset.UtcNow));
                Assert.Null(await store.ClaimNextRecipientAsync(DateTimeOffset.UtcNow));
                var aAfterResume = Assert.Single(await store.ListAsync(), x => x.ScheduleId == a.ScheduleId);
                Assert.Equal(alreadyRunning ? ScheduleState.Interrupted : ScheduleState.Elapsed, aAfterResume.State);
                Assert.Equal(1, aAfterResume.NotSentCount);
                Assert.Equal(2, Assert.Single(await store.ListAsync(), x => x.ScheduleId == b.ScheduleId).SuccessCount);
            }
            finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
        }
    }

    [Fact]
    public async Task Elapsed_schedule_can_be_requeued_only_once_even_after_many_concurrent_attempts()
    {
        var folder = Path.Combine(Path.GetTempPath(), "tbm-v2-test-" + Guid.NewGuid().ToString("N"));
        var store = new SqliteScheduleRepository(Path.Combine(folder, "manager.db"));
        try
        {
            await store.InitializeAsync();
            var source = new ScheduleRecord(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "fixed snapshot", [-1001, -1002], DateTimeOffset.UtcNow.AddMinutes(-1), ScheduleState.Pending, RowOrder: 3);
            await store.AddAsync(source);
            await store.PrepareStartupAsync(DateTimeOffset.UtcNow);
            var replacement = source with { ScheduleId = Guid.NewGuid(), BatchId = Guid.NewGuid(), ScheduledAt = DateTimeOffset.UtcNow, State = ScheduleState.Pending, IsImmediate = true, RequeuedFromScheduleId = source.ScheduleId };

            var outcomes = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => store.TryRequeueElapsedAsync(source.ScheduleId, replacement)));

            Assert.Single(outcomes, x => x);
            var records = await store.ListAsync();
            Assert.Equal(2, records.Count);
            Assert.False(Assert.Single(records, x => x.ScheduleId == source.ScheduleId).CanRequeue);
            var child = Assert.Single(records, x => x.ScheduleId == replacement.ScheduleId);
            Assert.Equal(source.ScheduleId, child.RequeuedFromScheduleId);
            Assert.Equal(source.ChatIds.Order(), child.ChatIds.Order());
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }

    [Fact]
    public async Task Retry_can_queue_only_selected_known_failures_and_never_unknown_recipients()
    {
        var folder = Path.Combine(Path.GetTempPath(), "tbm-v2-test-" + Guid.NewGuid().ToString("N"));
        var store = new SqliteScheduleRepository(Path.Combine(folder, "manager.db"));
        try
        {
            await store.InitializeAsync();
            var source = new ScheduleRecord(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "same payload", [101, 102, 103, 104], DateTimeOffset.UtcNow.AddSeconds(-1), ScheduleState.Pending, RowOrder: 7);
            await store.AddAsync(source);
            await store.ClaimNextDueAsync(DateTimeOffset.UtcNow);
            await store.FinishRecipientAsync(source.ScheduleId, 101, "Sent", null);
            await store.FinishRecipientAsync(source.ScheduleId, 102, "Failed", "known rejection");
            await store.FinishRecipientAsync(source.ScheduleId, 103, "NotSent", "stopped before send");
            await store.FinishRecipientAsync(source.ScheduleId, 104, "Unknown", "response was lost");

            var original = Assert.Single(await store.ListAsync());
            Assert.Equal(ScheduleState.Unknown, original.State);
            Assert.True(original.CanRetryRecipients);
            var jobs = await store.ListRecipientJobsAsync(source.ScheduleId);
            Assert.Equal(new[] { "Failed", "NotSent" }, jobs.Where(x => x.Status is "Failed" or "NotSent").Select(x => x.Status).Order().ToArray());

            ScheduleRecord Replacement(long[] ids) => source with
            {
                ScheduleId = Guid.NewGuid(), BatchId = Guid.NewGuid(), ChatIds = ids,
                ScheduledAt = DateTimeOffset.UtcNow, State = ScheduleState.Pending, IsImmediate = true
            };
            Assert.False(await store.TryRetryFailedRecipientsAsync(source.ScheduleId, [102, 104], Replacement([102, 104])));
            Assert.True(await store.TryRetryFailedRecipientsAsync(source.ScheduleId, [102, 103], Replacement([102, 103])));
            var all = await store.ListAsync();
            var retried = Assert.Single(all, x => x.ScheduleId != source.ScheduleId);
            Assert.Equal(new long[] { 102, 103 }, retried.ChatIds.Order().ToArray());
            Assert.Equal("same payload", retried.Message);
            Assert.Equal(ScheduleState.Unknown, Assert.Single(all, x => x.ScheduleId == source.ScheduleId).State);
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }

    [Fact]
    public void Shutdown_warning_recipient_count_includes_pending_inflight_unknown_and_paused_work()
    {
        ScheduleRecord Record(ScheduleState state, int success = 0, int failure = 0, int unknown = 0, int notSent = 0, int cancelled = 0) =>
            new(Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid(),"hidden",Enumerable.Range(0,10).Select(x=>(long)x).ToArray(),DateTimeOffset.UtcNow,state,success,failure,unknown,NotSentCount:notSent,CancelledCount:cancelled);
        Assert.Equal(10, Record(ScheduleState.Pending).OutstandingRecipientCount);
        Assert.Equal(6, Record(ScheduleState.Running, success:2, failure:1, unknown:1).OutstandingRecipientCount);
        Assert.Equal(6, Record(ScheduleState.Paused, success:2, failure:1, unknown:1).OutstandingRecipientCount);
        Assert.Equal(3, Record(ScheduleState.Interrupted, unknown:1, notSent:2).OutstandingRecipientCount);
        Assert.Equal(0, Record(ScheduleState.Completed, success:10).OutstandingRecipientCount);
    }

    [Fact]
    public async Task Immediate_and_scheduled_work_complete_through_the_same_persistent_workers()
    {
        var folder = Path.Combine(Path.GetTempPath(), "tbm-v2-test-" + Guid.NewGuid().ToString("N"));
        var store = new SqliteScheduleRepository(Path.Combine(folder, "manager.db"));
        var mock = new MockTelegramService(10);
        var now = DateTimeOffset.UtcNow;
        var immediate = new ScheduleRecord(Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid(),"now",[-100000001,-100000002],now,ScheduleState.Pending,RowOrder:1,IsImmediate:true);
        var scheduled = new ScheduleRecord(Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid(),"later",[-100000003],now,ScheduleState.Pending,RowOrder:2);
        try
        {
            await store.InitializeAsync(); await store.AddAsync(immediate); await store.AddAsync(scheduled);
            using var dispatcher = new ScheduleWorker(store, NullLogger<ScheduleWorker>.Instance, TimeProvider.System);
            using var sender = new PersistentSendWorker(store, mock, NullLogger<PersistentSendWorker>.Instance, TimeProvider.System);
            await dispatcher.StartAsync(CancellationToken.None); await sender.StartAsync(CancellationToken.None);
            var deadline = DateTime.UtcNow.AddSeconds(8);
            IReadOnlyList<ScheduleRecord> results;
            do
            {
                results = await store.ListAsync();
                if (results.All(x => x.State == ScheduleState.Completed)) break;
                await Task.Delay(100);
            } while (DateTime.UtcNow < deadline);
            await sender.StopAsync(CancellationToken.None); await dispatcher.StopAsync(CancellationToken.None);

            Assert.All(results, x => Assert.Equal(ScheduleState.Completed, x.State));
            Assert.Equal(2, results.Single(x => x.ScheduleId == immediate.ScheduleId).SuccessCount);
            Assert.Equal(1, results.Single(x => x.ScheduleId == scheduled.ScheduleId).SuccessCount);
            Assert.Equal(2, mock.GetMessages(-100000001).Count + mock.GetMessages(-100000002).Count);
            Assert.Single(mock.GetMessages(-100000003));
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }

    [Fact]
    public async Task Concurrent_workers_cannot_claim_the_same_due_schedule_twice()
    {
        var folder = Path.Combine(Path.GetTempPath(), "tbm-v2-test-" + Guid.NewGuid().ToString("N"));
        var store = new SqliteScheduleRepository(Path.Combine(folder, "manager.db"));
        try
        {
            await store.InitializeAsync();
            var record = new ScheduleRecord(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "one-shot",
                [-1001], DateTimeOffset.UtcNow.AddSeconds(-1), ScheduleState.Pending);
            await store.AddAsync(record);

            var claims = await Task.WhenAll(
                store.ClaimNextDueAsync(DateTimeOffset.UtcNow),
                store.ClaimNextDueAsync(DateTimeOffset.UtcNow));

            Assert.Single(claims, x => x is not null);
            Assert.Equal(ScheduleState.Running, Assert.Single(await store.ListAsync()).State);
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }

    [Fact]
    public async Task Startup_recovery_marks_past_pending_elapsed_and_keeps_future_pending()
    {
        var folder = Path.Combine(Path.GetTempPath(), "tbm-v2-test-" + Guid.NewGuid().ToString("N"));
        var store = new SqliteScheduleRepository(Path.Combine(folder, "manager.db"));
        try
        {
            await store.InitializeAsync();
            var startup = new DateTimeOffset(2026, 12, 30, 10, 0, 0, TimeSpan.Zero);
            var past = new ScheduleRecord(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "past", [-1001], startup.AddHours(-1), ScheduleState.Pending);
            var future = new ScheduleRecord(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "future", [-1002], startup.AddHours(1), ScheduleState.Pending);
            await store.AddAsync(past); await store.AddAsync(future);

            var recovery = await store.PrepareStartupAsync(startup);
            var records = await store.ListAsync();

            Assert.Equal(1, recovery.ElapsedSchedules); Assert.Equal(1, recovery.FutureSchedules);
            Assert.Equal(ScheduleState.Elapsed, records.Single(x => x.ScheduleId == past.ScheduleId).State);
            Assert.Equal(1, records.Single(x => x.ScheduleId == past.ScheduleId).NotSentCount);
            Assert.Equal(ScheduleState.Pending, records.Single(x => x.ScheduleId == future.ScheduleId).State);
            Assert.Null(await store.ClaimNextDueAsync(startup));
            var requeued = past with { ScheduleId = Guid.NewGuid(), BatchId = Guid.NewGuid(), ScheduledAt = startup, IsImmediate = true };
            await store.AddAsync(requeued);
            Assert.Equal(ScheduleState.Running, (await store.ClaimNextDueAsync(startup))?.State);
            Assert.Equal(ScheduleState.Elapsed, (await store.ListAsync()).Single(x => x.ScheduleId == past.ScheduleId).State);
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }

    [Fact]
    public async Task Startup_recovery_compares_legacy_offset_timestamps_as_utc()
    {
        var folder = Path.Combine(Path.GetTempPath(), "tbm-v2-test-" + Guid.NewGuid().ToString("N"));
        var store = new SqliteScheduleRepository(Path.Combine(folder, "manager.db"));
        try
        {
            await store.InitializeAsync();
            var startupUtc = new DateTimeOffset(2026, 12, 30, 10, 0, 0, TimeSpan.Zero);
            var legacyOffset = startupUtc.AddHours(-1).ToOffset(TimeSpan.FromHours(9));
            var past = new ScheduleRecord(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "legacy offset", [-1001], legacyOffset, ScheduleState.Pending);
            await store.AddAsync(past);

            var result = await store.PrepareStartupAsync(startupUtc);
            var saved = Assert.Single(await store.ListAsync());

            Assert.Equal(1, result.ElapsedSchedules); Assert.Equal(ScheduleState.Elapsed, saved.State);
            Assert.Equal(TimeSpan.Zero, saved.ScheduledAt.Offset); Assert.Equal(startupUtc.AddHours(-1), saved.ScheduledAt);
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }

    [Fact]
    public async Task Startup_migrates_existing_schedule_and_workspace_schema_without_losing_records()
    {
        var folder = Path.Combine(Path.GetTempPath(), "tbm-v2-test-" + Guid.NewGuid().ToString("N"));
        var dbPath = Path.Combine(folder, "manager.db"); Directory.CreateDirectory(folder);
        var scheduleId = Guid.NewGuid(); var tabId = Guid.NewGuid(); var rowId = Guid.NewGuid();
        var past = new DateTimeOffset(2026, 12, 30, 8, 0, 0, TimeSpan.FromHours(9));
        try
        {
            await using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = dbPath, Pooling = false }.ToString()))
            {
                await connection.OpenAsync(); await using var command = connection.CreateCommand();
                command.CommandText = """
                    CREATE TABLE schema_migrations(version INTEGER PRIMARY KEY,applied_at TEXT NOT NULL);
                    CREATE TABLE schedules(schedule_id TEXT PRIMARY KEY,tab_id TEXT NOT NULL,row_id TEXT NOT NULL,batch_id TEXT NOT NULL,message TEXT NOT NULL,scheduled_at TEXT NOT NULL,created_at TEXT NOT NULL,state TEXT NOT NULL,success_count INTEGER NOT NULL DEFAULT 0,failure_count INTEGER NOT NULL DEFAULT 0,unknown_count INTEGER NOT NULL DEFAULT 0,error TEXT NULL,version INTEGER NOT NULL DEFAULT 1);
                    CREATE TABLE recipient_jobs(recipient_job_id TEXT PRIMARY KEY,schedule_id TEXT NOT NULL,chat_id INTEGER NOT NULL,status TEXT NOT NULL DEFAULT 'Pending',error TEXT NULL,FOREIGN KEY(schedule_id) REFERENCES schedules(schedule_id) ON DELETE CASCADE,UNIQUE(schedule_id,chat_id));
                    CREATE TABLE app_settings(key TEXT PRIMARY KEY,value TEXT NOT NULL,updated_at TEXT NOT NULL);
                    CREATE TABLE chats(chat_id INTEGER PRIMARY KEY,name TEXT NOT NULL,kind TEXT NOT NULL,protected INTEGER NOT NULL,username TEXT NULL,phone TEXT NULL);
                    CREATE TABLE send_tabs(tab_id TEXT PRIMARY KEY,name TEXT NOT NULL,display_order INTEGER NOT NULL,schedule_date TEXT NOT NULL);
                    CREATE TABLE message_rows(row_id TEXT PRIMARY KEY,tab_id TEXT NOT NULL,row_order INTEGER NOT NULL,is_selected INTEGER NOT NULL,message TEXT NOT NULL,time_text TEXT NOT NULL,date_text TEXT NOT NULL,status TEXT NOT NULL,FOREIGN KEY(tab_id) REFERENCES send_tabs(tab_id) ON DELETE CASCADE,UNIQUE(tab_id,row_order));
                    CREATE TABLE tab_recipients(tab_id TEXT NOT NULL,chat_id INTEGER NOT NULL,selected INTEGER NOT NULL,PRIMARY KEY(tab_id,chat_id),FOREIGN KEY(tab_id) REFERENCES send_tabs(tab_id) ON DELETE CASCADE,FOREIGN KEY(chat_id) REFERENCES chats(chat_id));
                    INSERT INTO schedules(schedule_id,tab_id,row_id,batch_id,message,scheduled_at,created_at,state) VALUES($sid,$tab,$row,$batch,'legacy',$at,$at,'Pending');
                    INSERT INTO recipient_jobs(recipient_job_id,schedule_id,chat_id) VALUES($job,$sid,-1001);
                    INSERT INTO chats(chat_id,name,kind,protected) VALUES(-1001,'테스트 사용자 001','Private',0);
                    INSERT INTO send_tabs(tab_id,name,display_order,schedule_date) VALUES($tab,'테스트 탭',0,'2026-12-30T00:00:00.0000000');
                    INSERT INTO message_rows(row_id,tab_id,row_order,is_selected,message,time_text,date_text,status) VALUES($row,$tab,1,0,'legacy','','','예약대기');
                    """;
                command.Parameters.AddWithValue("$sid",scheduleId.ToString("D")); command.Parameters.AddWithValue("$tab",tabId.ToString("D"));
                command.Parameters.AddWithValue("$row",rowId.ToString("D")); command.Parameters.AddWithValue("$batch",Guid.NewGuid().ToString("D"));
                command.Parameters.AddWithValue("$job",Guid.NewGuid().ToString("D")); command.Parameters.AddWithValue("$at",past.ToString("O"));
                await command.ExecuteNonQueryAsync();
            }

            var store = new SqliteScheduleRepository(dbPath); await store.InitializeAsync();
            var recovery = await store.PrepareStartupAsync(new DateTimeOffset(2026,12,30,10,0,0,TimeSpan.Zero));
            var schedule = Assert.Single(await store.ListAsync()); var workspace = await new SqliteWorkspaceRepository(dbPath).LoadAsync();
            Assert.Equal(1,recovery.ElapsedSchedules); Assert.Equal(ScheduleState.Elapsed,schedule.State);
            Assert.Equal(rowId,workspace.Tabs.Single().Rows.Single().Id);
            Assert.Contains("active_schedule_id",GetColumns(dbPath,"message_rows"));
            Assert.Contains("send_started_at",GetColumns(dbPath,"recipient_jobs"));
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }

    private static IReadOnlySet<string> GetColumns(string dbPath, string table)
    {
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = dbPath, Pooling = false }.ToString());
        connection.Open(); using var command=connection.CreateCommand(); command.CommandText=$"PRAGMA table_info({table})";
        using var reader=command.ExecuteReader(); var columns=new HashSet<string>(); while(reader.Read()) columns.Add(reader.GetString(1)); return columns;
    }

    [Fact]
    public async Task Resume_expiration_marks_overdue_reservations_without_touching_future_work()
    {
        var folder = Path.Combine(Path.GetTempPath(), "tbm-v2-test-" + Guid.NewGuid().ToString("N"));
        var store = new SqliteScheduleRepository(Path.Combine(folder, "manager.db"));
        try
        {
            await store.InitializeAsync(); var resume = DateTimeOffset.UtcNow;
            var past = new ScheduleRecord(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "past", [-1001], resume.AddMinutes(-2), ScheduleState.Pending);
            var future = new ScheduleRecord(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "future", [-1002], resume.AddMinutes(2), ScheduleState.Pending);
            await store.AddAsync(past); await store.AddAsync(future);

            Assert.Equal(1, await store.ExpireDuePendingAsync(resume));
            var records = await store.ListAsync();
            Assert.Equal(ScheduleState.Elapsed, records.Single(x => x.ScheduleId == past.ScheduleId).State);
            Assert.Equal(ScheduleState.Pending, records.Single(x => x.ScheduleId == future.ScheduleId).State);
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }

    [Fact]
    public async Task Startup_recovery_handles_one_hundred_past_and_one_hundred_future_reservations()
    {
        var folder = Path.Combine(Path.GetTempPath(), "tbm-v2-test-" + Guid.NewGuid().ToString("N"));
        var store = new SqliteScheduleRepository(Path.Combine(folder, "manager.db"));
        try
        {
            await store.InitializeAsync();
            var startup = new DateTimeOffset(2026, 12, 30, 10, 0, 0, TimeSpan.Zero);
            for (var i = 0; i < 100; i++)
            {
                await store.AddAsync(new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "past", [-1001], startup.AddMinutes(-i - 1), ScheduleState.Pending));
                await store.AddAsync(new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "future", [-1002], startup.AddMinutes(i + 1), ScheduleState.Pending));
            }
            var recovery = await store.PrepareStartupAsync(startup);
            var records = await store.ListAsync();
            Assert.Equal(100, recovery.ElapsedSchedules); Assert.Equal(100, recovery.FutureSchedules);
            Assert.Equal(100, records.Count(x => x.State == ScheduleState.Elapsed));
            Assert.Equal(100, records.Count(x => x.State == ScheduleState.Pending));
            Assert.Equal(0, records.Count(x => x.State == ScheduleState.Running));
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }

    [Fact]
    public async Task Startup_recovery_reconciles_running_recipient_results_without_resending()
    {
        var folder = Path.Combine(Path.GetTempPath(), "tbm-v2-test-" + Guid.NewGuid().ToString("N"));
        var store = new SqliteScheduleRepository(Path.Combine(folder, "manager.db"));
        try
        {
            await store.InitializeAsync();
            var record = new ScheduleRecord(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "interrupted", [-1001, -1002, -1003, -1004], DateTimeOffset.UtcNow.AddMinutes(-1), ScheduleState.Pending);
            await store.AddAsync(record);
            Assert.NotNull(await store.ClaimNextDueAsync(DateTimeOffset.UtcNow));
            await store.FinishRecipientAsync(record.ScheduleId, -1001, "Sent", null);
            await store.FinishRecipientAsync(record.ScheduleId, -1002, "Failed", "mock failure");
            await store.FinishRecipientAsync(record.ScheduleId, -1003, "Sending", null);

            var recovery = await store.PrepareStartupAsync(DateTimeOffset.UtcNow);
            var result = Assert.Single(await store.ListAsync());

            Assert.Equal(1, recovery.InterruptedSchedules);
            Assert.Equal(ScheduleState.Interrupted, result.State);
            Assert.Equal(1, result.SuccessCount); Assert.Equal(1, result.FailureCount);
            Assert.Equal(1, result.UnknownCount); Assert.Equal(1, result.NotSentCount);
            Assert.Null(await store.ClaimNextDueAsync(DateTimeOffset.UtcNow.AddDays(1)));
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }

    [Fact]
    public async Task Workspace_roundtrips_tabs_rows_and_independent_recipient_selection()
    {
        var folder=Path.Combine(Path.GetTempPath(),"tbm-v2-test-"+Guid.NewGuid().ToString("N"));
        var dbPath=Path.Combine(folder,"manager.db"); var scheduler=new SqliteScheduleRepository(dbPath); var workspace=new SqliteWorkspaceRepository(dbPath);
        try
        {
            await scheduler.InitializeAsync();
            var firstTab=Guid.NewGuid(); var secondTab=Guid.NewGuid(); var rowId=Guid.NewGuid();
            var chats=new[]{new Chat(-1001,"가상 개인",ChatKind.Private,false),new Chat(-1002,"가상 그룹",ChatKind.BasicGroup,true)};
            var snapshot=new WorkspaceSnapshot([
                new(firstTab,"일괄 발송 A",new DateTime(2026,12,30),[new(rowId,1,true,"줄1\n줄2","093000","","작성대기")],[-1001]),
                new(secondTab,"일괄 발송 B",new DateTime(2026,12,31),[],[-1002])],secondTab);
            await workspace.SaveAsync(snapshot,chats);
            var loaded=await workspace.LoadAsync();
            Assert.Equal(secondTab,loaded.SelectedTabId); Assert.Equal(2,loaded.Tabs.Count);
            Assert.Equal(rowId,loaded.Tabs[0].Rows[0].Id); Assert.Equal("줄1\n줄2",loaded.Tabs[0].Rows[0].Message);
            Assert.Contains(-1001L,loaded.Tabs[0].SelectedChatIds); Assert.Contains(-1002L,loaded.Tabs[1].SelectedChatIds);
            await workspace.SaveAsync(loaded,chats);
            Assert.Equal(2,(await workspace.LoadAsync()).Tabs.Count);
            var template = new MessageTemplate(Guid.NewGuid(), "공지", "안내 내용", DateTimeOffset.UtcNow);
            await workspace.SaveTemplateAsync(template);
            Assert.Equal(template.Text, Assert.Single(await workspace.ListTemplatesAsync()).Text);
            await workspace.DeleteTemplateAsync(template.Id);
            Assert.Empty(await workspace.ListTemplatesAsync());
        }
        finally { if(Directory.Exists(folder)) Directory.Delete(folder,true); }
    }

    [Fact]
    public async Task Repeated_cancel_and_reregister_keeps_only_the_current_schedule_link()
    {
        var folder = Path.Combine(Path.GetTempPath(), "tbm-v2-test-" + Guid.NewGuid().ToString("N"));
        var dbPath = Path.Combine(folder, "manager.db");
        var schedules = new SqliteScheduleRepository(dbPath); var workspace = new SqliteWorkspaceRepository(dbPath);
        try
        {
            await schedules.InitializeAsync();
            var tabId = Guid.NewGuid(); var rowId = Guid.NewGuid();
            var chats = new[] { new Chat(-1001, "테스트 사용자 001", ChatKind.Private, false) };
            var current = new MessageRowSnapshot(rowId, 1, true, "테스트 메시지", "12:00:00", "2026-12-30", "작성대기");
            WorkspaceSnapshot Snapshot(MessageRowSnapshot row) => new([new SendTabSnapshot(tabId, "테스트 탭", new DateTime(2026, 12, 30), [row], [-1001])], tabId);

            for (var i = 0; i < 100; i++)
            {
                var old = new ScheduleRecord(Guid.NewGuid(), tabId, rowId, Guid.NewGuid(), $"old-{i}", [-1001], DateTimeOffset.UtcNow.AddHours(1), ScheduleState.Pending);
                await schedules.AddAsync(old);
                current = current with { ActiveScheduleId = old.ScheduleId, ActiveBatchId = old.BatchId, Status = "예약대기", Revision = i * 2 + 1 };
                await workspace.SaveAsync(Snapshot(current), chats);
                Assert.True(await schedules.CancelAsync(old.ScheduleId));
                current = current with { ActiveScheduleId = null, ActiveBatchId = null, Status = "취소" };
                await workspace.SaveAsync(Snapshot(current), chats);
            }

            var replacement = new ScheduleRecord(Guid.NewGuid(), tabId, rowId, Guid.NewGuid(), "new-100", [-1001], DateTimeOffset.UtcNow.AddHours(2), ScheduleState.Pending);
            await schedules.AddAsync(replacement);
            current = current with { ActiveScheduleId = replacement.ScheduleId, ActiveBatchId = replacement.BatchId, Status = "예약대기", Revision = 201 };
            await workspace.SaveAsync(Snapshot(current), chats);

            var saved = (await workspace.LoadAsync()).Tabs.Single().Rows.Single();
            var records = await schedules.ListAsync();
            Assert.Equal(current.ActiveScheduleId, saved.ActiveScheduleId);
            Assert.Equal(current.ActiveBatchId, saved.ActiveBatchId);
            Assert.Equal(101, records.Count); Assert.Equal(100, records.Count(x => x.State == ScheduleState.Cancelled));
            Assert.Equal("new-100", records.Single(x => x.ScheduleId == saved.ActiveScheduleId).Message);
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }

    [Fact]
    public async Task Mock_delete_removes_seeded_messages_and_reports_partial_or_unknown_results()
    {
        var mock = new MockTelegramService(10);
        var chatId = (await mock.GetChatsAsync(CancellationToken.None))[0].Id;
        foreach (var count in new[] { 1, 100, 1_000, 10_000 })
        {
            Assert.Equal(count, mock.SeedMessages(chatId, count));
            var preview = mock.PreviewDeleteOwnMessages(chatId);
            var deleted = mock.DeleteOwnMessagesDetailed(chatId);
            Assert.Equal(count, preview.Requested); Assert.Equal(count, deleted.Deleted);
            Assert.Equal(0, deleted.Remaining); Assert.Empty(mock.GetMessages(chatId));
        }

        mock.SeedMessages(chatId, 100); mock.FailureMode = MockFailureMode.PartialFailure;
        var partial = mock.DeleteOwnMessagesDetailed(chatId);
        Assert.Equal(50, partial.Deleted); Assert.Equal(50, partial.Failed); Assert.Equal(50, partial.Remaining);
        mock.FailureMode = MockFailureMode.LostResponse;
        var unknown = mock.DeleteOwnMessagesDetailed(chatId);
        Assert.Equal(50, unknown.Unknown); Assert.Equal(50, unknown.Remaining);
    }

    [Fact]
    public async Task Mock_send_simulates_offline_access_denied_and_lost_response()
    {
        var mock = new MockTelegramService();
        var chatId = (await mock.GetChatsAsync(CancellationToken.None))[0].Id;
        mock.FailureMode = MockFailureMode.Offline;
        Assert.False((await mock.SendAsync(chatId, "test", CancellationToken.None)).Accepted);
        mock.FailureMode = MockFailureMode.AccessDenied;
        Assert.False((await mock.SendAsync(chatId, "test", CancellationToken.None)).Accepted);
        mock.FailureMode = MockFailureMode.LostResponse;
        var lost = await mock.SendAsync(chatId, "test", CancellationToken.None);
        Assert.True(lost.Accepted); Assert.False(lost.Confirmed); Assert.Single(mock.GetMessages(chatId));
    }
}
