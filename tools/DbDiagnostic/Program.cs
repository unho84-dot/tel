using Microsoft.Data.Sqlite;
using System.Globalization;
using System.Windows.Forms;

var interactive = args.Length == 0;
try
{
    string sourcePath;
    string backupPath;
    var checkOnly = false;
    if (interactive)
    {
        using var picker = new OpenFileDialog
        {
            Title = "검사할 SQLite 복사본 선택",
            Filter = "SQLite 데이터베이스 (*.db;*.sqlite;*.sqlite3)|*.db;*.sqlite;*.sqlite3|모든 파일 (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false
        };
        if (picker.ShowDialog() != DialogResult.OK) return;
        sourcePath = Path.GetFullPath(picker.FileName);
        backupPath = sourcePath;
        checkOnly = true;
    }
    else if (args.Length == 1)
    {
        sourcePath = Path.GetFullPath(args[0]);
        backupPath = sourcePath;
        checkOnly = true;
    }
    else if (args.Length == 2 && args[0] == "--check")
    {
        sourcePath = Path.GetFullPath(args[1]);
        backupPath = sourcePath;
        checkOnly = true;
    }
    else if (args.Length == 2)
    {
        sourcePath = Path.GetFullPath(args[0]);
        backupPath = Path.GetFullPath(args[1]);
    }
    else
    {
        Console.Error.WriteLine("Usage: DbDiagnostic <source-db> <backup-db> | DbDiagnostic --check <db-copy>");
        return;
    }

    if (!checkOnly)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(backupPath)!);
        await using var source = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = sourcePath, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        await source.OpenAsync();
        await using var destination = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = backupPath, Mode = SqliteOpenMode.ReadWriteCreate, Pooling = false }.ToString());
        await destination.OpenAsync();
        source.BackupDatabase(destination);
    }

    await using var check = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = backupPath, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
    await check.OpenAsync();
    async Task<string?> Scalar(string sql)
    {
        await using var command = check.CreateCommand();
        command.CommandText = sql;
        return Convert.ToString(await command.ExecuteScalarAsync(), CultureInfo.InvariantCulture);
    }
    async Task<int> Count(string sql)
    {
        var value = await Scalar(sql);
        return int.TryParse(value, out var count) ? count : 0;
    }

    var integrity = await Scalar("PRAGMA integrity_check");
    var foreignKeyViolations = await Count("SELECT COUNT(*) FROM pragma_foreign_key_check");
    var tables = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    await using (var command = check.CreateCommand())
    {
        command.CommandText = "SELECT name FROM sqlite_master WHERE type='table'";
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) tables.Add(reader.GetString(0));
    }

    var report = new List<string>
    {
        $"integrity_check={integrity}",
        $"foreign_key_violations={foreignKeyViolations}",
        "tables=" + string.Join(',', tables.Order(StringComparer.OrdinalIgnoreCase))
    };
    foreach (var table in tables.Order(StringComparer.OrdinalIgnoreCase))
    {
        var columns = new List<string>();
        await using var command = check.CreateCommand();
        command.CommandText = $"PRAGMA table_info(\"{table.Replace("\"", "\"\"")}\")";
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) columns.Add(reader.GetString(1));
        report.Add($"columns[{table}]=" + string.Join(',', columns));
    }
    if (tables.Contains("schema_migrations")) report.Add("migration_version=" + await Scalar("SELECT COALESCE(MAX(version),0) FROM schema_migrations"));
    var schedules = 0;
    if (tables.Contains("schedules"))
    {
        schedules = await Count("SELECT COUNT(*) FROM schedules");
        report.Add("schedule_total=" + schedules);
        report.Add("duplicate_active_tab_rows=" + await Count("SELECT COUNT(*) FROM (SELECT tab_id,row_id FROM schedules WHERE state IN ('Pending','Running') GROUP BY tab_id,row_id HAVING COUNT(*)>1)"));
        report.Add("invalid_scheduled_at=" + await Count("SELECT COUNT(*) FROM schedules WHERE scheduled_at IS NULL OR trim(scheduled_at)=''"));
        report.Add("schedule_states=" + await Scalar("SELECT group_concat(state||':'||n,',') FROM (SELECT state,COUNT(*) n FROM schedules GROUP BY state ORDER BY state)"));
        var columns = new List<string>();
        await using var command = check.CreateCommand();
        command.CommandText = "PRAGMA table_info(schedules)";
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) columns.Add(reader.GetString(1));
        report.Add("missing_schedule_columns=" + string.Join(',', new[] { "row_order", "is_immediate", "dispatched_at", "completed_at", "last_dispatched_at" }.Except(columns, StringComparer.OrdinalIgnoreCase)));
    }
    if (tables.Contains("message_rows")) report.Add("message_rows_total=" + await Count("SELECT COUNT(*) FROM message_rows"));
    if (tables.Contains("send_tabs")) report.Add("tabs_total=" + await Count("SELECT COUNT(*) FROM send_tabs"));

    foreach (var line in report) Console.WriteLine(line);
    if (interactive)
    {
        var summary = $"무결성: {integrity}\n외래 키 오류: {foreignKeyViolations}\n예약 수: {schedules}\n메시지와 대화 내용은 표시하지 않았습니다.";
        MessageBox.Show(summary, "SQLite 검사 결과", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }
}
catch (Exception exception)
{
    var sqliteDetails = exception is SqliteException sqlite
        ? $" SQLite code={sqlite.SqliteErrorCode}; extended={sqlite.SqliteExtendedErrorCode}."
        : "";
    var message = $"SQLite 검사 중 오류가 발생했습니다. 오류 형식: {exception.GetType().Name}.{sqliteDetails}";
    Console.Error.WriteLine(message);
    if (interactive) MessageBox.Show(message, "SQLite 검사 오류", MessageBoxButtons.OK, MessageBoxIcon.Error);
    Environment.ExitCode = 1;
}
