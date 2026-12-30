namespace TelegramBatchManager.Core;

public sealed record PastedMessage(string Text, string TimeText, string DateText, int SourceRow);
public sealed record PasteParseResult(IReadOnlyList<PastedMessage> Rows, string? Error = null, int? ErrorRow = null, int? ErrorColumn = null);
public sealed record PastePlan(int StartIndex, int FinalRowCount, string? Error = null, int? ErrorRow = null)
{
    public bool IsValid => Error is null;
}

public static class ExcelPastePlanner
{
    public static PastePlan Create(int existingRowCount, IReadOnlyList<string> existingStatuses, int startIndex, int pastedRowCount, int maxRows = 100)
    {
        if (existingRowCount < 0 || startIndex < 0 || pastedRowCount < 1 || existingStatuses.Count < existingRowCount)
            return new(startIndex, existingRowCount, "붙여넣기 위치 또는 행 정보를 확인하세요.");
        var finalCount = Math.Max(existingRowCount, startIndex + pastedRowCount);
        if (finalCount > maxRows) return new(startIndex, existingRowCount, $"최대 메시지 행 수 {maxRows}개를 넘습니다.");
        var existingEnd = Math.Min(existingRowCount, finalCount);
        for (var index = startIndex; index < existingEnd; index++)
            if (existingStatuses[index] is "예약대기" or "발송대기" or "발송중")
                return new(startIndex, existingRowCount, $"{index + 1}행은 예약 또는 처리 중이라 덮어쓸 수 없습니다.", index - startIndex + 1);
        return new(startIndex, finalCount);
    }
}

public static class ExcelPasteParser
{
    public static PasteParseResult Parse(string text)
    {
        if (string.IsNullOrEmpty(text)) return new([], "붙여넣을 내용이 비어 있습니다.");
        var matrix = ParseTsv(text);
        if (matrix.Count == 0) return new([], "붙여넣을 데이터 행이 없습니다.");
        var width = matrix.Max(x => x.Count);
        if (width is < 1 or > 3) return new([], "엑셀에서 메시지, 예약시간, 예약날짜 최대 3열을 복사하세요.", 1, width);
        var output = new List<PastedMessage>();
        for (var i = 0; i < matrix.Count; i++)
        {
            var cells = matrix[i];
            while (cells.Count < width) cells.Add("");
            var message = cells[0]; var time = width >= 2 ? cells[1].Trim() : ""; var date = width >= 3 ? cells[2].Trim() : "";
            if (time.Length > 0 && !TimeInput.TryParse(time, out _)) return new([], $"{i + 1}행 예약시간을 확인하세요.", i + 1, 2);
            if (date.Length > 0 && !DateOnly.TryParse(date, System.Globalization.CultureInfo.GetCultureInfo("ko-KR"), out _)
                && !DateOnly.TryParse(date, System.Globalization.CultureInfo.InvariantCulture, out _)) return new([], $"{i + 1}행 예약날짜를 확인하세요.", i + 1, 3);
            output.Add(new(message, time, date, i + 1));
        }
        return new(output);
    }

    private static List<List<string>> ParseTsv(string value)
    {
        var rows = new List<List<string>>(); var row = new List<string>(); var cell = new System.Text.StringBuilder(); var quoted = false;
        for (var i = 0; i < value.Length; i++)
        {
            var ch = value[i];
            if (ch == '"')
            {
                if (quoted && i + 1 < value.Length && value[i + 1] == '"') { cell.Append('"'); i++; }
                else quoted = !quoted;
            }
            else if (!quoted && ch == '\t') { row.Add(cell.ToString()); cell.Clear(); }
            else if (!quoted && (ch == '\r' || ch == '\n'))
            {
                if (ch == '\r' && i + 1 < value.Length && value[i + 1] == '\n') i++;
                row.Add(cell.ToString()); rows.Add(row); row = []; cell.Clear();
            }
            else cell.Append(ch);
        }
        if (quoted) return [];
        row.Add(cell.ToString());
        if (row.Any(x => x.Length > 0) || rows.Count == 0) rows.Add(row);
        return rows;
    }
}
