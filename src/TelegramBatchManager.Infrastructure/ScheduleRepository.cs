using System.Text.Json;
using Microsoft.Data.Sqlite;
using TelegramBatchManager.Core;

namespace TelegramBatchManager.Infrastructure;

public interface IScheduleRepository
{
    Task InitializeAsync(CancellationToken cancellationToken = default);
    Task<StartupRecoveryResult> PrepareStartupAsync(DateTimeOffset startupUtc, CancellationToken cancellationToken = default);
    Task<int> ExpireDuePendingAsync(DateTimeOffset nowUtc, CancellationToken cancellationToken = default);
    Task SetGlobalPausedAsync(bool paused, CancellationToken cancellationToken = default);
    Task SetTabPausedAsync(Guid tabId, bool paused, CancellationToken cancellationToken = default);
    Task<bool> IsGlobalPausedAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlySet<Guid>> GetPausedTabsAsync(CancellationToken cancellationToken = default);
    Task AddAsync(ScheduleRecord record, CancellationToken cancellationToken = default);
    Task<bool> TryRequeueElapsedAsync(Guid sourceScheduleId, ScheduleRecord replacement, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<RecipientJobSnapshot>> ListRecipientJobsAsync(Guid scheduleId, CancellationToken cancellationToken = default);
    Task<bool> TryRetryFailedRecipientsAsync(Guid sourceScheduleId, IReadOnlyCollection<long> selectedChatIds, ScheduleRecord replacement, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ScheduleRecord>> ListAsync(CancellationToken cancellationToken = default);
    Task<ScheduleRecord?> ClaimNextDueAsync(DateTimeOffset now, CancellationToken cancellationToken = default);
    Task<SendQueueItem?> ClaimNextRecipientAsync(DateTimeOffset now, CancellationToken cancellationToken = default);
    Task FinishRecipientAsync(Guid scheduleId, long chatId, string state, string? error, CancellationToken cancellationToken = default);
    Task FinishAsync(Guid id, ScheduleState state, int succeeded, int failed, int unknown, string? error, CancellationToken cancellationToken = default);
    Task<bool> CancelAsync(Guid id, CancellationToken cancellationToken = default);
    Task<int> PendingCountAsync(CancellationToken cancellationToken = default);
}

public sealed class SqliteScheduleRepository(string databasePath) : IScheduleRepository
{
    private readonly string _connectionString = new SqliteConnectionStringBuilder { DataSource = databasePath, Mode = SqliteOpenMode.ReadWriteCreate, Cache = SqliteCacheMode.Shared, Pooling = false }.ToString();

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA foreign_keys=ON; PRAGMA busy_timeout=5000;";
        command.ExecuteNonQuery();
        return connection;
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(databasePath)!);
        await using var connection = Open();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            PRAGMA journal_mode=WAL;
            CREATE TABLE IF NOT EXISTS schema_migrations(version INTEGER PRIMARY KEY, applied_at TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS schedules(
                schedule_id TEXT PRIMARY KEY, tab_id TEXT NOT NULL, row_id TEXT NOT NULL, batch_id TEXT NOT NULL,
                message TEXT NOT NULL, scheduled_at TEXT NOT NULL, created_at TEXT NOT NULL,
                state TEXT NOT NULL, success_count INTEGER NOT NULL DEFAULT 0,
                failure_count INTEGER NOT NULL DEFAULT 0, unknown_count INTEGER NOT NULL DEFAULT 0,
                error TEXT NULL, version INTEGER NOT NULL DEFAULT 1, requeued_from_schedule_id TEXT NULL);
            CREATE TABLE IF NOT EXISTS recipient_jobs(
                recipient_job_id TEXT PRIMARY KEY, schedule_id TEXT NOT NULL, chat_id INTEGER NOT NULL,
                status TEXT NOT NULL DEFAULT 'Pending', error TEXT NULL,
                FOREIGN KEY(schedule_id) REFERENCES schedules(schedule_id) ON DELETE CASCADE,
                UNIQUE(schedule_id, chat_id));
            CREATE INDEX IF NOT EXISTS ix_schedules_due ON schedules(state, scheduled_at);
            CREATE INDEX IF NOT EXISTS ix_recipient_jobs_schedule ON recipient_jobs(schedule_id, status);
            CREATE TABLE IF NOT EXISTS app_settings(key TEXT PRIMARY KEY,value TEXT NOT NULL,updated_at TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS message_templates(template_id TEXT PRIMARY KEY,name TEXT NOT NULL,body TEXT NOT NULL,updated_at TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS chats(chat_id INTEGER PRIMARY KEY,name TEXT NOT NULL,kind TEXT NOT NULL,protected INTEGER NOT NULL,username TEXT NULL,phone TEXT NULL);
            CREATE TABLE IF NOT EXISTS send_tabs(tab_id TEXT PRIMARY KEY,name TEXT NOT NULL,display_order INTEGER NOT NULL,schedule_date TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS message_rows(row_id TEXT PRIMARY KEY,tab_id TEXT NOT NULL,row_order INTEGER NOT NULL,is_selected INTEGER NOT NULL,message TEXT NOT NULL,time_text TEXT NOT NULL,date_text TEXT NOT NULL,status TEXT NOT NULL,
                FOREIGN KEY(tab_id) REFERENCES send_tabs(tab_id) ON DELETE CASCADE,UNIQUE(tab_id,row_order));
            CREATE TABLE IF NOT EXISTS tab_recipients(tab_id TEXT NOT NULL,chat_id INTEGER NOT NULL,selected INTEGER NOT NULL,
                PRIMARY KEY(tab_id,chat_id),FOREIGN KEY(tab_id) REFERENCES send_tabs(tab_id) ON DELETE CASCADE,FOREIGN KEY(chat_id) REFERENCES chats(chat_id));
            CREATE INDEX IF NOT EXISTS ix_send_tabs_order ON send_tabs(display_order);
            INSERT OR IGNORE INTO schema_migrations(version, applied_at) VALUES(1, datetime('now'));
            INSERT OR IGNORE INTO schema_migrations(version, applied_at) VALUES(2, datetime('now'));
            """;
        await command.ExecuteNonQueryAsync(cancellationToken);
        await EnsureColumnAsync(connection, "schedules", "row_order", "INTEGER NOT NULL DEFAULT 0", cancellationToken);
        await EnsureColumnAsync(connection, "schedules", "dispatched_at", "TEXT NULL", cancellationToken);
        await EnsureColumnAsync(connection, "schedules", "completed_at", "TEXT NULL", cancellationToken);
        await EnsureColumnAsync(connection, "schedules", "last_dispatched_at", "TEXT NULL", cancellationToken);
        await EnsureColumnAsync(connection, "schedules", "is_immediate", "INTEGER NOT NULL DEFAULT 0", cancellationToken);
        await EnsureColumnAsync(connection, "schedules", "requeued_from_schedule_id", "TEXT NULL", cancellationToken);
        await EnsureColumnAsync(connection, "recipient_jobs", "queued_at", "TEXT NULL", cancellationToken);
        await EnsureColumnAsync(connection, "recipient_jobs", "send_started_at", "TEXT NULL", cancellationToken);
        await EnsureColumnAsync(connection, "recipient_jobs", "confirmed_at", "TEXT NULL", cancellationToken);
        await EnsureColumnAsync(connection, "message_rows", "active_schedule_id", "TEXT NULL", cancellationToken);
        await EnsureColumnAsync(connection, "message_rows", "active_batch_id", "TEXT NULL", cancellationToken);
        await EnsureColumnAsync(connection, "message_rows", "revision", "INTEGER NOT NULL DEFAULT 0", cancellationToken);
        await using var activeIndex = connection.CreateCommand();
        activeIndex.CommandText = "CREATE UNIQUE INDEX IF NOT EXISTS ix_schedules_active_row ON schedules(tab_id,row_id) WHERE state IN ('Pending','Running')";
        await activeIndex.ExecuteNonQueryAsync(cancellationToken);
        await using var migration = connection.CreateCommand();
        migration.CommandText = "INSERT OR IGNORE INTO schema_migrations(version,applied_at) VALUES(3,datetime('now'))";
        await migration.ExecuteNonQueryAsync(cancellationToken);
        await using var migration4 = connection.CreateCommand();
        migration4.CommandText = "CREATE UNIQUE INDEX IF NOT EXISTS ix_schedules_requeued_from ON schedules(requeued_from_schedule_id) WHERE requeued_from_schedule_id IS NOT NULL; INSERT OR IGNORE INTO schema_migrations(version,applied_at) VALUES(4,datetime('now'))";
        await migration4.ExecuteNonQueryAsync(cancellationToken);
        await using var migration5 = connection.CreateCommand();
        migration5.CommandText = "INSERT OR IGNORE INTO schema_migrations(version,applied_at) VALUES(5,datetime('now'))";
        await migration5.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task EnsureColumnAsync(SqliteConnection connection, string table, string column, string definition, CancellationToken cancellationToken)
    {
        await using var inspect = connection.CreateCommand(); inspect.CommandText = $"PRAGMA table_info({table})";
        await using var reader = await inspect.ExecuteReaderAsync(cancellationToken);
        var exists = false; while (await reader.ReadAsync(cancellationToken)) if (reader.GetString(1).Equals(column, StringComparison.OrdinalIgnoreCase)) { exists = true; break; }
        await reader.DisposeAsync();
        if (exists) return;
        await using var alter = connection.CreateCommand(); alter.CommandText = $"ALTER TABLE {table} ADD COLUMN {column} {definition}";
        await alter.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<StartupRecoveryResult> PrepareStartupAsync(DateTimeOffset startupUtc, CancellationToken cancellationToken = default)
    {
        var now = startupUtc.ToUniversalTime().ToString("O");
        await using var connection = Open();
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var startup = connection.CreateCommand())
        {
            startup.Transaction=(SqliteTransaction)transaction;
            startup.CommandText="INSERT INTO app_settings(key,value,updated_at) VALUES('LastStartupAtUtc',$value,$at) ON CONFLICT(key) DO UPDATE SET value=excluded.value,updated_at=excluded.updated_at";
            startup.Parameters.AddWithValue("$value",now); startup.Parameters.AddWithValue("$at",now); await startup.ExecuteNonQueryAsync(cancellationToken);
        }
        var storedTimes = new List<(string Id, string At)>();
        await using (var readTimes = connection.CreateCommand())
        {
            readTimes.Transaction = (SqliteTransaction)transaction;
            readTimes.CommandText = "SELECT schedule_id,scheduled_at FROM schedules";
            await using var reader = await readTimes.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken)) storedTimes.Add((reader.GetString(0), reader.GetString(1)));
        }
        foreach (var stored in storedTimes)
        {
            if (!DateTimeOffset.TryParse(stored.At, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out var parsed)) continue;
            await using var normalize = connection.CreateCommand(); normalize.Transaction = (SqliteTransaction)transaction;
            normalize.CommandText = "UPDATE schedules SET scheduled_at=$at WHERE schedule_id=$id";
            normalize.Parameters.AddWithValue("$at", parsed.ToUniversalTime().ToString("O")); normalize.Parameters.AddWithValue("$id", stored.Id);
            await normalize.ExecuteNonQueryAsync(cancellationToken);
        }
        var elapsed = 0;
        await using (var command = connection.CreateCommand())
        {
            command.Transaction = (SqliteTransaction)transaction;
            command.CommandText = "UPDATE schedules SET state='Elapsed',error='프로그램 재시작 시 이미 예약 시간이 지났습니다. 자동 발송하지 않았습니다.',version=version+1 WHERE state='Pending' AND scheduled_at <= $now";
            command.Parameters.AddWithValue("$now", now);
            elapsed = await command.ExecuteNonQueryAsync(cancellationToken);
        }
        await using (var jobs = connection.CreateCommand())
        {
            jobs.Transaction = (SqliteTransaction)transaction;
            jobs.CommandText = "UPDATE recipient_jobs SET status='NotSent',error='예약 시간이 지나 자동 발송하지 않았습니다.' WHERE status='Pending' AND schedule_id IN (SELECT schedule_id FROM schedules WHERE state='Elapsed')";
            await jobs.ExecuteNonQueryAsync(cancellationToken);
        }
        var interrupted = 0;
        await using (var jobs = connection.CreateCommand())
        {
            jobs.Transaction = (SqliteTransaction)transaction;
            jobs.CommandText = "UPDATE recipient_jobs SET status='NotSent',error='프로그램 중단 전에 전송을 시작하지 않았습니다.' WHERE status='Pending' AND schedule_id IN (SELECT schedule_id FROM schedules WHERE state='Running'); UPDATE recipient_jobs SET status='Unknown',error='프로그램 중단 시 서버 결과를 확인할 수 없습니다.' WHERE status IN ('Sending','Running') AND schedule_id IN (SELECT schedule_id FROM schedules WHERE state='Running')";
            await jobs.ExecuteNonQueryAsync(cancellationToken);
        }
        await using (var schedules = connection.CreateCommand())
        {
            schedules.Transaction = (SqliteTransaction)transaction;
            schedules.CommandText = """
                UPDATE schedules SET
                  success_count=(SELECT COUNT(*) FROM recipient_jobs r WHERE r.schedule_id=schedules.schedule_id AND r.status='Sent'),
                  failure_count=(SELECT COUNT(*) FROM recipient_jobs r WHERE r.schedule_id=schedules.schedule_id AND r.status='Failed'),
                  unknown_count=(SELECT COUNT(*) FROM recipient_jobs r WHERE r.schedule_id=schedules.schedule_id AND r.status='Unknown'),
                  state='Interrupted',error='프로그램이 작업 중 종료되었습니다. 확인된 결과는 보존했고 미발송/결과 미확인 대상을 자동 재발송하지 않습니다.',version=version+1
                WHERE state='Running'
                """;
            interrupted = await schedules.ExecuteNonQueryAsync(cancellationToken);
        }
        await using var count = connection.CreateCommand();
        count.Transaction = (SqliteTransaction)transaction;
        count.CommandText = "SELECT COUNT(*) FROM schedules WHERE state='Pending' AND scheduled_at > $now";
        count.Parameters.AddWithValue("$now", now);
        var future = Convert.ToInt32(await count.ExecuteScalarAsync(cancellationToken));
        await transaction.CommitAsync(cancellationToken);
        return new(elapsed, interrupted, future);
    }

    public async Task<int> ExpireDuePendingAsync(DateTimeOffset nowUtc, CancellationToken cancellationToken = default)
    {
        await using var connection = Open(); await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var now = nowUtc.ToUniversalTime().ToString("O");
        await using var schedules = connection.CreateCommand(); schedules.Transaction = (SqliteTransaction)transaction;
        schedules.CommandText = "UPDATE schedules SET state='Elapsed',error='절전 또는 장시간 중단 후 복귀하여 자동 발송하지 않았습니다.',version=version+1 WHERE state='Pending' AND scheduled_at <= $now";
        schedules.Parameters.AddWithValue("$now", now);
        var expired = await schedules.ExecuteNonQueryAsync(cancellationToken);
        await using var jobs = connection.CreateCommand(); jobs.Transaction = (SqliteTransaction)transaction;
        jobs.CommandText = "UPDATE recipient_jobs SET status='NotSent',error='절전 또는 장시간 중단 후 복귀하여 자동 발송하지 않았습니다.' WHERE status='Pending' AND schedule_id IN (SELECT schedule_id FROM schedules WHERE state='Elapsed')";
        await jobs.ExecuteNonQueryAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return expired;
    }

    public Task SetGlobalPausedAsync(bool paused, CancellationToken cancellationToken = default) =>
        SetSettingAsync("GlobalSendPaused", paused ? "1" : "0", cancellationToken);

    public async Task SetTabPausedAsync(Guid tabId, bool paused, CancellationToken cancellationToken = default)
    {
        await using var connection = Open();
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var setting = connection.CreateCommand())
        {
            setting.Transaction = (SqliteTransaction)transaction;
            setting.CommandText = "INSERT INTO app_settings(key,value,updated_at) VALUES($key,$value,$at) ON CONFLICT(key) DO UPDATE SET value=excluded.value,updated_at=excluded.updated_at";
            setting.Parameters.AddWithValue("$key", $"PausedTab:{tabId:D}");
            setting.Parameters.AddWithValue("$value", paused ? "1" : "0");
            setting.Parameters.AddWithValue("$at", DateTimeOffset.UtcNow.ToString("O"));
            await setting.ExecuteNonQueryAsync(cancellationToken);
        }
        if (!paused)
        {
            var now = DateTimeOffset.UtcNow.ToString("O");
            await using (var jobs = connection.CreateCommand())
            {
                jobs.Transaction = (SqliteTransaction)transaction;
                jobs.CommandText = "UPDATE recipient_jobs SET status='NotSent',error='탭 중지 중 예약 시간이 지나 자동 발송하지 않았습니다.' WHERE status='Pending' AND schedule_id IN (SELECT schedule_id FROM schedules WHERE tab_id=$tab AND scheduled_at <= $now AND state IN ('Pending','Running'))";
                jobs.Parameters.AddWithValue("$tab", tabId.ToString("D")); jobs.Parameters.AddWithValue("$now", now);
                await jobs.ExecuteNonQueryAsync(cancellationToken);
            }
            await using (var schedules = connection.CreateCommand())
            {
                schedules.Transaction = (SqliteTransaction)transaction;
                schedules.CommandText = "UPDATE schedules SET state=CASE WHEN EXISTS(SELECT 1 FROM recipient_jobs r WHERE r.schedule_id=schedules.schedule_id AND r.status='Sending') THEN 'Running' WHEN state='Running' OR EXISTS(SELECT 1 FROM recipient_jobs r WHERE r.schedule_id=schedules.schedule_id AND r.status IN ('Sent','Failed','Unknown','Cancelled')) THEN 'Interrupted' ELSE 'Elapsed' END,completed_at=CASE WHEN EXISTS(SELECT 1 FROM recipient_jobs r WHERE r.schedule_id=schedules.schedule_id AND r.status='Sending') THEN NULL ELSE $now END,error='탭 중지 중 예약 시각 경과 · 자동 발송 안 함',version=version+1 WHERE tab_id=$tab AND scheduled_at <= $now AND state IN ('Pending','Running') AND NOT EXISTS(SELECT 1 FROM recipient_jobs r WHERE r.schedule_id=schedules.schedule_id AND r.status='Pending')";
                schedules.Parameters.AddWithValue("$tab", tabId.ToString("D")); schedules.Parameters.AddWithValue("$now", now);
                await schedules.ExecuteNonQueryAsync(cancellationToken);
            }
        }
        await transaction.CommitAsync(cancellationToken);
    }

    private async Task SetSettingAsync(string key, string value, CancellationToken cancellationToken)
    {
        await using var connection=Open(); await using var command=connection.CreateCommand();
        command.CommandText="INSERT INTO app_settings(key,value,updated_at) VALUES($key,$value,$at) ON CONFLICT(key) DO UPDATE SET value=excluded.value,updated_at=excluded.updated_at";
        command.Parameters.AddWithValue("$key",key); command.Parameters.AddWithValue("$value",value); command.Parameters.AddWithValue("$at",DateTimeOffset.UtcNow.ToString("O"));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<bool> IsGlobalPausedAsync(CancellationToken cancellationToken = default)
    {
        await using var connection=Open(); await using var command=connection.CreateCommand(); command.CommandText="SELECT value FROM app_settings WHERE key='GlobalSendPaused'";
        return (await command.ExecuteScalarAsync(cancellationToken) as string)=="1";
    }

    public async Task<IReadOnlySet<Guid>> GetPausedTabsAsync(CancellationToken cancellationToken = default)
    {
        await using var connection=Open(); await using var command=connection.CreateCommand(); command.CommandText="SELECT key FROM app_settings WHERE key LIKE 'PausedTab:%' AND value='1'";
        await using var reader=await command.ExecuteReaderAsync(cancellationToken); var result=new HashSet<Guid>();
        while(await reader.ReadAsync(cancellationToken)) if(Guid.TryParse(reader.GetString(0)["PausedTab:".Length..],out var id)) result.Add(id);
        return result;
    }

    public async Task AddAsync(ScheduleRecord record, CancellationToken cancellationToken = default)
    {
        await using var connection = Open();
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var command = connection.CreateCommand())
        {
            command.Transaction = (SqliteTransaction)transaction;
            command.CommandText = "INSERT INTO schedules(schedule_id,tab_id,row_id,batch_id,message,scheduled_at,created_at,state,row_order,is_immediate,requeued_from_schedule_id) VALUES($id,$tab,$row,$batch,$message,$at,$created,$state,$order,$immediate,$from)";
            command.Parameters.AddWithValue("$id", record.ScheduleId.ToString("D")); command.Parameters.AddWithValue("$tab", record.TabId.ToString("D"));
            command.Parameters.AddWithValue("$row", record.RowId.ToString("D")); command.Parameters.AddWithValue("$batch", record.BatchId.ToString("D"));
            command.Parameters.AddWithValue("$message", record.Message); command.Parameters.AddWithValue("$at", record.ScheduledAt.ToString("O"));
            command.Parameters.AddWithValue("$created", DateTimeOffset.UtcNow.ToString("O")); command.Parameters.AddWithValue("$state", record.State.ToString());
            command.Parameters.AddWithValue("$order", record.RowOrder);
            command.Parameters.AddWithValue("$immediate", record.IsImmediate ? 1 : 0);
            command.Parameters.AddWithValue("$from", (object?)record.RequeuedFromScheduleId?.ToString("D") ?? DBNull.Value);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
        foreach (var chatId in record.ChatIds.Distinct())
        {
            await using var command = connection.CreateCommand(); command.Transaction = (SqliteTransaction)transaction;
            command.CommandText = "INSERT INTO recipient_jobs(recipient_job_id,schedule_id,chat_id) VALUES($job,$id,$chat)";
            command.Parameters.AddWithValue("$job", Guid.NewGuid().ToString("D")); command.Parameters.AddWithValue("$id", record.ScheduleId.ToString("D")); command.Parameters.AddWithValue("$chat", chatId);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<bool> TryRequeueElapsedAsync(Guid sourceScheduleId, ScheduleRecord replacement, CancellationToken cancellationToken = default)
    {
        await using var connection = Open();
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var check = connection.CreateCommand())
        {
            check.Transaction = (SqliteTransaction)transaction;
            check.CommandText = "SELECT state FROM schedules WHERE schedule_id=$id";
            check.Parameters.AddWithValue("$id", sourceScheduleId.ToString("D"));
            if ((await check.ExecuteScalarAsync(cancellationToken) as string) != "Elapsed") { await transaction.RollbackAsync(cancellationToken); return false; }
        }
        try
        {
            await using (var command = connection.CreateCommand())
            {
                command.Transaction = (SqliteTransaction)transaction;
                command.CommandText = "INSERT INTO schedules(schedule_id,tab_id,row_id,batch_id,message,scheduled_at,created_at,state,row_order,is_immediate,requeued_from_schedule_id) VALUES($id,$tab,$row,$batch,$message,$at,$created,'Pending',$order,1,$from)";
                command.Parameters.AddWithValue("$id", replacement.ScheduleId.ToString("D")); command.Parameters.AddWithValue("$tab", replacement.TabId.ToString("D"));
                command.Parameters.AddWithValue("$row", replacement.RowId.ToString("D")); command.Parameters.AddWithValue("$batch", replacement.BatchId.ToString("D"));
                command.Parameters.AddWithValue("$message", replacement.Message); command.Parameters.AddWithValue("$at", replacement.ScheduledAt.ToUniversalTime().ToString("O"));
                command.Parameters.AddWithValue("$created", DateTimeOffset.UtcNow.ToString("O")); command.Parameters.AddWithValue("$order", replacement.RowOrder);
                command.Parameters.AddWithValue("$from", sourceScheduleId.ToString("D")); await command.ExecuteNonQueryAsync(cancellationToken);
            }
            foreach (var chatId in replacement.ChatIds.Distinct())
            {
                await using var job = connection.CreateCommand(); job.Transaction = (SqliteTransaction)transaction;
                job.CommandText = "INSERT INTO recipient_jobs(recipient_job_id,schedule_id,chat_id) VALUES($job,$id,$chat)";
                job.Parameters.AddWithValue("$job", Guid.NewGuid().ToString("D")); job.Parameters.AddWithValue("$id", replacement.ScheduleId.ToString("D")); job.Parameters.AddWithValue("$chat", chatId);
                await job.ExecuteNonQueryAsync(cancellationToken);
            }
            await transaction.CommitAsync(cancellationToken);
            return true;
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode == 19)
        {
            await transaction.RollbackAsync(cancellationToken);
            return false;
        }
    }

    public async Task<IReadOnlyList<RecipientJobSnapshot>> ListRecipientJobsAsync(Guid scheduleId, CancellationToken cancellationToken = default)
    {
        await using var connection = Open();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT chat_id,status,error FROM recipient_jobs WHERE schedule_id=$id ORDER BY recipient_job_id";
        command.Parameters.AddWithValue("$id", scheduleId.ToString("D"));
        var result = new List<RecipientJobSnapshot>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            result.Add(new(reader.GetInt64(0), reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetString(2)));
        return result;
    }

    public async Task<bool> TryRetryFailedRecipientsAsync(Guid sourceScheduleId, IReadOnlyCollection<long> selectedChatIds, ScheduleRecord replacement, CancellationToken cancellationToken = default)
    {
        var selected = selectedChatIds.Distinct().ToArray();
        if (selected.Length == 0) return false;
        await using var connection = Open();
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using var source = connection.CreateCommand();
        source.Transaction = (SqliteTransaction)transaction;
        source.CommandText = "SELECT state,tab_id,row_id,message,row_order FROM schedules WHERE schedule_id=$id";
        source.Parameters.AddWithValue("$id", sourceScheduleId.ToString("D"));
        string state; string tabId; string rowId; string message; int rowOrder;
        await using (var reader = await source.ExecuteReaderAsync(cancellationToken))
        {
            if (!await reader.ReadAsync(cancellationToken)) { await transaction.RollbackAsync(cancellationToken); return false; }
            state=reader.GetString(0); tabId=reader.GetString(1); rowId=reader.GetString(2); message=reader.GetString(3); rowOrder=reader.GetInt32(4);
        }
        if (state is not ("Failed" or "Interrupted" or "Unknown")) { await transaction.RollbackAsync(cancellationToken); return false; }
        foreach (var chatId in selected)
        {
            await using var eligible = connection.CreateCommand();
            eligible.Transaction = (SqliteTransaction)transaction;
            eligible.CommandText = "SELECT COUNT(*) FROM recipient_jobs WHERE schedule_id=$id AND chat_id=$chat AND status IN ('Failed','Pending','NotSent')";
            eligible.Parameters.AddWithValue("$id", sourceScheduleId.ToString("D")); eligible.Parameters.AddWithValue("$chat", chatId);
            if (Convert.ToInt32(await eligible.ExecuteScalarAsync(cancellationToken)) != 1) { await transaction.RollbackAsync(cancellationToken); return false; }
        }
        try
        {
            await using var insert = connection.CreateCommand(); insert.Transaction = (SqliteTransaction)transaction;
            insert.CommandText = "INSERT INTO schedules(schedule_id,tab_id,row_id,batch_id,message,scheduled_at,created_at,state,row_order,is_immediate) VALUES($id,$tab,$row,$batch,$message,$at,$at,'Pending',$order,1)";
            insert.Parameters.AddWithValue("$id", replacement.ScheduleId.ToString("D")); insert.Parameters.AddWithValue("$tab", tabId); insert.Parameters.AddWithValue("$row", rowId);
            insert.Parameters.AddWithValue("$batch", replacement.BatchId.ToString("D")); insert.Parameters.AddWithValue("$message", message);
            insert.Parameters.AddWithValue("$at", replacement.ScheduledAt.ToUniversalTime().ToString("O")); insert.Parameters.AddWithValue("$order", rowOrder);
            await insert.ExecuteNonQueryAsync(cancellationToken);
            foreach (var chatId in selected)
            {
                await using var job = connection.CreateCommand(); job.Transaction = (SqliteTransaction)transaction;
                job.CommandText = "INSERT INTO recipient_jobs(recipient_job_id,schedule_id,chat_id,status) VALUES($job,$schedule,$chat,'Pending')";
                job.Parameters.AddWithValue("$job", Guid.NewGuid().ToString("D")); job.Parameters.AddWithValue("$schedule", replacement.ScheduleId.ToString("D")); job.Parameters.AddWithValue("$chat", chatId);
                await job.ExecuteNonQueryAsync(cancellationToken);
            }
            await transaction.CommitAsync(cancellationToken);
            return true;
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode == 19)
        {
            await transaction.RollbackAsync(cancellationToken);
            return false;
        }
    }

    public async Task<IReadOnlyList<ScheduleRecord>> ListAsync(CancellationToken cancellationToken = default)
    {
        var records = new List<ScheduleRecord>(); await using var connection = Open();
        await using var command = connection.CreateCommand(); command.CommandText = "SELECT schedule_id,tab_id,row_id,batch_id,message,scheduled_at,state,success_count,failure_count,unknown_count,error,row_order,is_immediate,requeued_from_schedule_id FROM schedules ORDER BY scheduled_at,row_order,created_at";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var data = new List<(Guid, Guid, Guid, Guid, string, DateTimeOffset, ScheduleState, int,int,int,string?,int,bool,Guid?)>();
        while (await reader.ReadAsync(cancellationToken)) data.Add((Guid.Parse(reader.GetString(0)), Guid.Parse(reader.GetString(1)), Guid.Parse(reader.GetString(2)), Guid.Parse(reader.GetString(3)), reader.GetString(4), DateTimeOffset.Parse(reader.GetString(5)), Enum.Parse<ScheduleState>(reader.GetString(6)), reader.GetInt32(7), reader.GetInt32(8), reader.GetInt32(9), reader.IsDBNull(10) ? null : reader.GetString(10),reader.GetInt32(11),reader.GetInt32(12)!=0,reader.IsDBNull(13)?null:Guid.Parse(reader.GetString(13))));
        var recipients = new Dictionary<Guid, List<long>>(); var notSent = new Dictionary<Guid, int>(); var cancelled = new Dictionary<Guid, int>();
        await using (var jobs = connection.CreateCommand())
        {
            jobs.CommandText = "SELECT schedule_id,chat_id,status FROM recipient_jobs ORDER BY recipient_job_id";
            await using var jobReader = await jobs.ExecuteReaderAsync(cancellationToken);
            while (await jobReader.ReadAsync(cancellationToken))
            {
                var id = Guid.Parse(jobReader.GetString(0));
                if (!recipients.TryGetValue(id, out var list)) recipients[id] = list = [];
                list.Add(jobReader.GetInt64(1));
                if (jobReader.GetString(2) == "NotSent") notSent[id] = notSent.GetValueOrDefault(id) + 1;
                if (jobReader.GetString(2) == "Cancelled") cancelled[id] = cancelled.GetValueOrDefault(id) + 1;
            }
        }
        var requeuedSources = data.Where(x => x.Item14 is not null).Select(x => x.Item14!.Value).ToHashSet();
        foreach (var item in data)
            records.Add(new(item.Item1,item.Item2,item.Item3,item.Item4,item.Item5,recipients.GetValueOrDefault(item.Item1) ?? [],item.Item6,item.Item7,item.Item8,item.Item9,item.Item10,item.Item11,notSent.GetValueOrDefault(item.Item1),item.Item12,item.Item13,cancelled.GetValueOrDefault(item.Item1),requeuedSources.Contains(item.Item1),item.Item14));
        return records;
    }

    public async Task<ScheduleRecord?> ClaimNextDueAsync(DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        await using var connection = Open(); await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using var command = connection.CreateCommand(); command.Transaction = (SqliteTransaction)transaction;
        command.CommandText = "SELECT schedule_id,tab_id,row_id,batch_id,message,scheduled_at,state,row_order FROM schedules WHERE state='Pending' AND scheduled_at <= $now AND NOT EXISTS(SELECT 1 FROM app_settings WHERE key='GlobalSendPaused' AND value='1') AND NOT EXISTS(SELECT 1 FROM app_settings WHERE key='PausedTab:'||schedules.tab_id AND value='1') ORDER BY scheduled_at,row_order,created_at LIMIT 1"; command.Parameters.AddWithValue("$now", now.ToUniversalTime().ToString("O"));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken)) { await reader.DisposeAsync(); await transaction.CommitAsync(cancellationToken); return null; }
        var id = Guid.Parse(reader.GetString(0)); var record = new ScheduleRecord(id,Guid.Parse(reader.GetString(1)),Guid.Parse(reader.GetString(2)),Guid.Parse(reader.GetString(3)),reader.GetString(4),[],DateTimeOffset.Parse(reader.GetString(5)),ScheduleState.Running,RowOrder:reader.GetInt32(7));
        await reader.DisposeAsync();
        await using (var claim = connection.CreateCommand()) { claim.Transaction = (SqliteTransaction)transaction; claim.CommandText = "UPDATE schedules SET state='Running',dispatched_at=$now WHERE schedule_id=$id AND state='Pending'"; claim.Parameters.AddWithValue("$id", id.ToString("D")); claim.Parameters.AddWithValue("$now", now.ToUniversalTime().ToString("O")); if (await claim.ExecuteNonQueryAsync(cancellationToken) != 1) { await transaction.RollbackAsync(cancellationToken); return null; } }
        await using (var queue = connection.CreateCommand()) { queue.Transaction=(SqliteTransaction)transaction; queue.CommandText="UPDATE recipient_jobs SET queued_at=$now WHERE schedule_id=$id AND queued_at IS NULL"; queue.Parameters.AddWithValue("$id",id.ToString("D")); queue.Parameters.AddWithValue("$now",now.ToUniversalTime().ToString("O")); await queue.ExecuteNonQueryAsync(cancellationToken); }
        await transaction.CommitAsync(cancellationToken);
        var chats = new List<long>(); await using var jobs = connection.CreateCommand(); jobs.CommandText = "SELECT chat_id FROM recipient_jobs WHERE schedule_id=$id ORDER BY recipient_job_id"; jobs.Parameters.AddWithValue("$id", id.ToString("D"));
        await using var jobReader = await jobs.ExecuteReaderAsync(cancellationToken); while (await jobReader.ReadAsync(cancellationToken)) chats.Add(jobReader.GetInt64(0));
        return record with { ChatIds = chats };
    }

    public async Task<SendQueueItem?> ClaimNextRecipientAsync(DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        await using var connection = Open(); await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using var select = connection.CreateCommand(); select.Transaction = (SqliteTransaction)transaction;
        select.CommandText = """
            SELECT r.recipient_job_id,s.schedule_id,s.tab_id,s.row_id,s.batch_id,r.chat_id,s.message,s.row_order,s.scheduled_at
            FROM recipient_jobs r JOIN schedules s ON s.schedule_id=r.schedule_id
            WHERE r.status='Pending' AND s.state='Running'
              AND NOT EXISTS(SELECT 1 FROM app_settings WHERE key='GlobalSendPaused' AND value='1')
              AND NOT EXISTS(SELECT 1 FROM app_settings WHERE key='PausedTab:'||s.tab_id AND value='1')
              AND NOT EXISTS (
                SELECT 1 FROM recipient_jobs prior_r JOIN schedules prior_s ON prior_s.schedule_id=prior_r.schedule_id
                WHERE prior_r.chat_id=r.chat_id AND prior_r.status IN ('Pending','Sending')
                  AND prior_s.state IN ('Pending','Running') AND prior_s.scheduled_at <= $now
                  AND (prior_r.status='Sending' OR NOT EXISTS(
                    SELECT 1 FROM app_settings paused
                    WHERE paused.key='PausedTab:'||prior_s.tab_id AND paused.value='1'))
                  AND (prior_s.scheduled_at < s.scheduled_at OR
                       (prior_s.scheduled_at=s.scheduled_at AND prior_s.row_order < s.row_order) OR
                       (prior_s.scheduled_at=s.scheduled_at AND prior_s.row_order=s.row_order AND prior_s.created_at < s.created_at))
              )
            ORDER BY (s.last_dispatched_at IS NOT NULL),s.last_dispatched_at,s.scheduled_at,s.row_order,s.created_at,r.recipient_job_id
            LIMIT 1
            """;
        select.Parameters.AddWithValue("$now", now.ToUniversalTime().ToString("O"));
        await using var reader = await select.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken)) { await reader.DisposeAsync(); await transaction.CommitAsync(cancellationToken); return null; }
        var item = new SendQueueItem(Guid.Parse(reader.GetString(0)),Guid.Parse(reader.GetString(1)),Guid.Parse(reader.GetString(2)),Guid.Parse(reader.GetString(3)),Guid.Parse(reader.GetString(4)),reader.GetInt64(5),reader.GetString(6),reader.GetInt32(7),DateTimeOffset.Parse(reader.GetString(8)));
        await reader.DisposeAsync();
        await using (var updateJob = connection.CreateCommand())
        {
            updateJob.Transaction=(SqliteTransaction)transaction; updateJob.CommandText="UPDATE recipient_jobs SET status='Sending',send_started_at=$now WHERE recipient_job_id=$id AND status='Pending'";
            updateJob.Parameters.AddWithValue("$now",now.ToUniversalTime().ToString("O")); updateJob.Parameters.AddWithValue("$id",item.RecipientJobId.ToString("D"));
            if(await updateJob.ExecuteNonQueryAsync(cancellationToken)!=1){await transaction.RollbackAsync(cancellationToken);return null;}
        }
        await using (var updateSchedule = connection.CreateCommand())
        {
            updateSchedule.Transaction=(SqliteTransaction)transaction; updateSchedule.CommandText="UPDATE schedules SET last_dispatched_at=$now WHERE schedule_id=$id AND state='Running'";
            updateSchedule.Parameters.AddWithValue("$now",now.ToUniversalTime().ToString("O")); updateSchedule.Parameters.AddWithValue("$id",item.ScheduleId.ToString("D")); await updateSchedule.ExecuteNonQueryAsync(cancellationToken);
        }
        await transaction.CommitAsync(cancellationToken);
        return item;
    }

    public async Task FinishAsync(Guid id, ScheduleState state, int succeeded, int failed, int unknown, string? error, CancellationToken cancellationToken = default)
    {
        await using var connection = Open(); await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE schedules SET state=$state,success_count=$ok,failure_count=$fail,unknown_count=$unknown,error=$error,version=version+1 WHERE schedule_id=$id AND state='Running'";
        command.Parameters.AddWithValue("$state", state.ToString()); command.Parameters.AddWithValue("$ok", succeeded); command.Parameters.AddWithValue("$fail", failed); command.Parameters.AddWithValue("$unknown", unknown); command.Parameters.AddWithValue("$error", (object?)error ?? DBNull.Value); command.Parameters.AddWithValue("$id", id.ToString("D"));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task FinishRecipientAsync(Guid scheduleId, long chatId, string state, string? error, CancellationToken cancellationToken = default)
    {
        await using var connection = Open(); await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var command = connection.CreateCommand())
        {
            command.Transaction=(SqliteTransaction)transaction;
            command.CommandText = "UPDATE recipient_jobs SET status=$state,error=$error,confirmed_at=CASE WHEN $state='Sent' THEN $at ELSE confirmed_at END WHERE schedule_id=$id AND chat_id=$chat AND status IN ('Pending','Sending')";
            command.Parameters.AddWithValue("$state", state); command.Parameters.AddWithValue("$error", (object?)error ?? DBNull.Value);
            command.Parameters.AddWithValue("$at", DateTimeOffset.UtcNow.ToString("O")); command.Parameters.AddWithValue("$id", scheduleId.ToString("D")); command.Parameters.AddWithValue("$chat", chatId);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
        await using (var aggregate = connection.CreateCommand())
        {
            aggregate.Transaction=(SqliteTransaction)transaction;
            aggregate.CommandText="""
                UPDATE schedules SET
                  success_count=(SELECT COUNT(*) FROM recipient_jobs r WHERE r.schedule_id=schedules.schedule_id AND r.status='Sent'),
                  failure_count=(SELECT COUNT(*) FROM recipient_jobs r WHERE r.schedule_id=schedules.schedule_id AND r.status='Failed'),
                  unknown_count=(SELECT COUNT(*) FROM recipient_jobs r WHERE r.schedule_id=schedules.schedule_id AND r.status='Unknown'),
                  state=CASE
                    WHEN EXISTS(SELECT 1 FROM recipient_jobs r WHERE r.schedule_id=schedules.schedule_id AND r.status IN ('Pending','Sending')) THEN 'Running'
                    WHEN EXISTS(SELECT 1 FROM recipient_jobs r WHERE r.schedule_id=schedules.schedule_id AND r.status='Unknown') THEN 'Unknown'
                    WHEN EXISTS(SELECT 1 FROM recipient_jobs r WHERE r.schedule_id=schedules.schedule_id AND r.status='Failed') THEN 'Failed'
                    WHEN EXISTS(SELECT 1 FROM recipient_jobs r WHERE r.schedule_id=schedules.schedule_id AND r.status='NotSent') THEN 'Interrupted'
                    ELSE 'Completed' END,
                  completed_at=CASE WHEN EXISTS(SELECT 1 FROM recipient_jobs r WHERE r.schedule_id=schedules.schedule_id AND r.status IN ('Pending','Sending')) THEN NULL ELSE $at END,
                  version=version+1
                WHERE schedule_id=$id AND state='Running'
                """;
            aggregate.Parameters.AddWithValue("$id",scheduleId.ToString("D")); aggregate.Parameters.AddWithValue("$at",DateTimeOffset.UtcNow.ToString("O")); await aggregate.ExecuteNonQueryAsync(cancellationToken);
        }
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<bool> CancelAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var connection = Open(); await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using var command = connection.CreateCommand(); command.Transaction=(SqliteTransaction)transaction;
        command.CommandText = "UPDATE schedules SET state='Cancelled',version=version+1 WHERE schedule_id=$id AND state='Pending'"; command.Parameters.AddWithValue("$id", id.ToString("D"));
        var changed = await command.ExecuteNonQueryAsync(cancellationToken) == 1;
        if (changed)
        {
            await using var jobs=connection.CreateCommand(); jobs.Transaction=(SqliteTransaction)transaction;
            jobs.CommandText="UPDATE recipient_jobs SET status='Cancelled',error='사용자가 예약을 취소했습니다.' WHERE schedule_id=$id AND status='Pending'";
            jobs.Parameters.AddWithValue("$id",id.ToString("D")); await jobs.ExecuteNonQueryAsync(cancellationToken);
        }
        await transaction.CommitAsync(cancellationToken); return changed;
    }

    public async Task<int> PendingCountAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = Open(); await using var command = connection.CreateCommand(); command.CommandText = "SELECT COUNT(*) FROM schedules WHERE state='Pending'"; return Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken));
    }
}
