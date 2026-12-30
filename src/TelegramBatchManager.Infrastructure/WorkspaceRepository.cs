using Microsoft.Data.Sqlite;
using TelegramBatchManager.Core;

namespace TelegramBatchManager.Infrastructure;

public interface IMessageTemplateRepository
{
    Task<IReadOnlyList<MessageTemplate>> ListTemplatesAsync(CancellationToken cancellationToken = default);
    Task SaveTemplateAsync(MessageTemplate template, CancellationToken cancellationToken = default);
    Task DeleteTemplateAsync(Guid templateId, CancellationToken cancellationToken = default);
}

public sealed class SqliteWorkspaceRepository(string databasePath) : IWorkspaceRepository, IMessageTemplateRepository
{
    private readonly string _connectionString = new SqliteConnectionStringBuilder { DataSource = databasePath, Mode = SqliteOpenMode.ReadWriteCreate, Cache = SqliteCacheMode.Shared, Pooling = false }.ToString();
    private SqliteConnection Open() { var c = new SqliteConnection(_connectionString); c.Open(); return c; }

    public async Task<IReadOnlyList<MessageTemplate>> ListTemplatesAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = Open();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT template_id,name,body,updated_at FROM message_templates ORDER BY name COLLATE NOCASE,template_id";
        var templates = new List<MessageTemplate>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken)) templates.Add(new(Guid.Parse(reader.GetString(0)),reader.GetString(1),reader.GetString(2),DateTimeOffset.Parse(reader.GetString(3))));
        return templates;
    }

    public async Task SaveTemplateAsync(MessageTemplate template, CancellationToken cancellationToken = default)
    {
        await using var connection = Open();
        await using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO message_templates(template_id,name,body,updated_at) VALUES($id,$name,$body,$at) ON CONFLICT(template_id) DO UPDATE SET name=excluded.name,body=excluded.body,updated_at=excluded.updated_at";
        command.Parameters.AddWithValue("$id",template.Id.ToString("D")); command.Parameters.AddWithValue("$name",template.Name.Trim());
        command.Parameters.AddWithValue("$body",template.Text); command.Parameters.AddWithValue("$at",template.UpdatedAt.ToUniversalTime().ToString("O"));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task DeleteTemplateAsync(Guid templateId, CancellationToken cancellationToken = default)
    {
        await using var connection = Open();
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM message_templates WHERE template_id=$id";
        command.Parameters.AddWithValue("$id",templateId.ToString("D"));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<WorkspaceSnapshot> LoadAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = Open();
        var chats = new Dictionary<long, Chat>();
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT chat_id,name,kind,protected,username,phone FROM chats";
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken)) chats[reader.GetInt64(0)] = new(reader.GetInt64(0),reader.GetString(1),Enum.Parse<ChatKind>(reader.GetString(2)),reader.GetInt32(3) != 0,reader.IsDBNull(4) ? null : reader.GetString(4),reader.IsDBNull(5) ? null : reader.GetString(5));
        }
        var tabRows = new List<(Guid Id,string Name,DateTime ScheduleDate)>();
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT tab_id,name,schedule_date FROM send_tabs ORDER BY display_order,tab_id";
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken)) tabRows.Add((Guid.Parse(reader.GetString(0)),reader.GetString(1),DateTime.Parse(reader.GetString(2),System.Globalization.CultureInfo.InvariantCulture,System.Globalization.DateTimeStyles.RoundtripKind)));
        }
        var tabs = new List<SendTabSnapshot>();
        foreach (var tabEntry in tabRows)
        {
                var id = tabEntry.Id; var rows = new List<MessageRowSnapshot>(); var recipients = new List<long>();
                await using (var rowCommand = connection.CreateCommand())
                {
                    rowCommand.CommandText = "SELECT row_id,row_order,is_selected,message,time_text,date_text,status,active_schedule_id,active_batch_id,revision FROM message_rows WHERE tab_id=$id ORDER BY row_order"; rowCommand.Parameters.AddWithValue("$id",id.ToString("D"));
                    await using var rowReader = await rowCommand.ExecuteReaderAsync(cancellationToken);
                    while (await rowReader.ReadAsync(cancellationToken)) rows.Add(new(Guid.Parse(rowReader.GetString(0)),rowReader.GetInt32(1),rowReader.GetInt32(2) != 0,rowReader.GetString(3),rowReader.GetString(4),rowReader.GetString(5),rowReader.GetString(6),rowReader.IsDBNull(7)?null:Guid.Parse(rowReader.GetString(7)),rowReader.IsDBNull(8)?null:Guid.Parse(rowReader.GetString(8)),rowReader.GetInt32(9)));
                }
                await using (var recipientCommand = connection.CreateCommand())
                {
                    recipientCommand.CommandText = "SELECT chat_id FROM tab_recipients WHERE tab_id=$id AND selected=1 ORDER BY chat_id"; recipientCommand.Parameters.AddWithValue("$id",id.ToString("D"));
                    await using var recipientReader = await recipientCommand.ExecuteReaderAsync(cancellationToken);
                    while (await recipientReader.ReadAsync(cancellationToken)) recipients.Add(recipientReader.GetInt64(0));
                }
                tabs.Add(new(id,tabEntry.Name,tabEntry.ScheduleDate,rows,recipients));
        }
        Guid? selectedTab = null;
        await using (var command = connection.CreateCommand()) { command.CommandText = "SELECT value FROM app_settings WHERE key='SelectedTabId'"; var value = await command.ExecuteScalarAsync(cancellationToken) as string; if (Guid.TryParse(value,out var parsed)) selectedTab=parsed; }
        return new(tabs,selectedTab);
    }

    public async Task SaveAsync(WorkspaceSnapshot snapshot, IReadOnlyList<Chat> knownChats, CancellationToken cancellationToken = default)
    {
        await using var connection = Open(); await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var clear = connection.CreateCommand())
        {
            clear.Transaction=(SqliteTransaction)transaction;
            clear.CommandText="DELETE FROM tab_recipients; DELETE FROM message_rows; DELETE FROM send_tabs; DELETE FROM chats;";
            await clear.ExecuteNonQueryAsync(cancellationToken);
        }
        foreach(var chat in knownChats.DistinctBy(x=>x.Id))
        {
            await using var command=connection.CreateCommand(); command.Transaction=(SqliteTransaction)transaction;
            command.CommandText="INSERT INTO chats(chat_id,name,kind,protected,username,phone) VALUES($id,$name,$kind,$protected,$username,$phone)";
            command.Parameters.AddWithValue("$id",chat.Id); command.Parameters.AddWithValue("$name",chat.Name); command.Parameters.AddWithValue("$kind",chat.Kind.ToString()); command.Parameters.AddWithValue("$protected",chat.Protected?1:0);
            command.Parameters.AddWithValue("$username",(object?)chat.Username??DBNull.Value); command.Parameters.AddWithValue("$phone",(object?)chat.Phone??DBNull.Value); await command.ExecuteNonQueryAsync(cancellationToken);
        }
        for(var tabIndex=0;tabIndex<snapshot.Tabs.Count;tabIndex++)
        {
            var tab=snapshot.Tabs[tabIndex];
            await using(var command=connection.CreateCommand())
            {
                command.Transaction=(SqliteTransaction)transaction; command.CommandText="INSERT INTO send_tabs(tab_id,name,display_order,schedule_date) VALUES($id,$name,$order,$date)";
                command.Parameters.AddWithValue("$id",tab.Id.ToString("D")); command.Parameters.AddWithValue("$name",tab.Name); command.Parameters.AddWithValue("$order",tabIndex); command.Parameters.AddWithValue("$date",tab.ScheduleDate.ToString("O")); await command.ExecuteNonQueryAsync(cancellationToken);
            }
            foreach(var row in tab.Rows)
            {
                await using var command=connection.CreateCommand(); command.Transaction=(SqliteTransaction)transaction;
                command.CommandText="INSERT INTO message_rows(row_id,tab_id,row_order,is_selected,message,time_text,date_text,status,active_schedule_id,active_batch_id,revision) VALUES($id,$tab,$order,$selected,$message,$time,$date,$status,$schedule,$batch,$revision)";
                command.Parameters.AddWithValue("$id",row.Id.ToString("D")); command.Parameters.AddWithValue("$tab",tab.Id.ToString("D")); command.Parameters.AddWithValue("$order",row.Order); command.Parameters.AddWithValue("$selected",row.IsSelected?1:0); command.Parameters.AddWithValue("$message",row.Message); command.Parameters.AddWithValue("$time",row.Time); command.Parameters.AddWithValue("$date",row.Date); command.Parameters.AddWithValue("$status",row.Status); command.Parameters.AddWithValue("$schedule",(object?)row.ActiveScheduleId?.ToString("D")??DBNull.Value); command.Parameters.AddWithValue("$batch",(object?)row.ActiveBatchId?.ToString("D")??DBNull.Value); command.Parameters.AddWithValue("$revision",row.Revision); await command.ExecuteNonQueryAsync(cancellationToken);
            }
            foreach(var chatId in tab.SelectedChatIds.Distinct())
            {
                if(!knownChats.Any(x=>x.Id==chatId)) continue;
                await using var command=connection.CreateCommand(); command.Transaction=(SqliteTransaction)transaction; command.CommandText="INSERT INTO tab_recipients(tab_id,chat_id,selected) VALUES($tab,$chat,1)";
                command.Parameters.AddWithValue("$tab",tab.Id.ToString("D")); command.Parameters.AddWithValue("$chat",chatId); await command.ExecuteNonQueryAsync(cancellationToken);
            }
        }
        await using(var selected=connection.CreateCommand())
        {
            selected.Transaction=(SqliteTransaction)transaction;
            selected.CommandText="INSERT INTO app_settings(key,value,updated_at) VALUES('SelectedTabId',$value,$at) ON CONFLICT(key) DO UPDATE SET value=excluded.value,updated_at=excluded.updated_at";
            selected.Parameters.AddWithValue("$value",snapshot.SelectedTabId?.ToString("D")??""); selected.Parameters.AddWithValue("$at",DateTimeOffset.UtcNow.ToString("O")); await selected.ExecuteNonQueryAsync(cancellationToken);
        }
        await transaction.CommitAsync(cancellationToken);
    }
}
