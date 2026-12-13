using SqlRowRecover.Core;
using SqlRowRecover.Core.Models;
using System.Globalization;
using System.Text;

namespace SqlRowRecover.Core.Recovery;

/// <summary>
/// Generates T-SQL undo scripts to reverse detected changes.
///
/// DELETE → generates INSERT (with SET IDENTITY_INSERT if needed).
/// INSERT → generates DELETE to remove the row.
/// UPDATE → generates UPDATE to restore old values.
/// </summary>
public static class UndoScriptGenerator
{
    public static string? GenerateUndo(
        RecoveredRow row,
        string tableName,
        List<TableColumnInfo> columns)
    {
        // Build the properly quoted table name: [schema].[table]
        var qualifiedTable = FormatTableName(tableName);

        // Find identity columns so we can handle them specially
        var identityColumns = new HashSet<string>(
            columns.Where(c => c.IsIdentity).Select(c => c.ColumnName),
            StringComparer.OrdinalIgnoreCase);

        return row.Operation switch
        {
            LogOperation.Delete => GenerateInsert(row, qualifiedTable, identityColumns),
            LogOperation.Insert => GenerateDelete(row, qualifiedTable, identityColumns),
            LogOperation.ModifyRow or LogOperation.ModifyColumns =>
                GenerateUpdate(row, qualifiedTable),
            _ => null
        };
    }

    /// <summary>
    /// For a deleted row, generate an INSERT to restore it.
    /// Wraps with SET IDENTITY_INSERT ON/OFF when identity columns are present.
    /// </summary>
    private static string? GenerateInsert(
        RecoveredRow row,
        string qualifiedTable,
        HashSet<string> identityColumns)
    {
        if (row.BeforeValues.Count == 0)
            return null;

        var cols = row.BeforeValues
            .Where(kv => kv.Key.Length == 0 || kv.Key[0] != '_')
            .ToList();

        if (cols.Count == 0)
            return null;

        bool hasIdentity = cols.Any(c => identityColumns.Contains(c.Key));

        var sb = new StringBuilder();
        sb.AppendLine($"-- Undo DELETE at LSN {FormatCommentValue(row.Lsn)} (TxId: {FormatCommentValue(row.TransactionId)})");

        if (row.Timestamp.HasValue)
            sb.AppendLine($"-- Transaction time: {row.Timestamp.Value:yyyy-MM-dd HH:mm:ss.fff}");

        if (hasIdentity)
            sb.AppendLine($"SET IDENTITY_INSERT {qualifiedTable} ON;");

        sb.AppendLine($"INSERT INTO {qualifiedTable} (");

        sb.AppendLine("    " + string.Join("," + Environment.NewLine + "    ",
            cols.Select(c => SqlIdentifier.Quote(c.Key))));

        sb.AppendLine(") VALUES (");

        sb.AppendLine("    " + string.Join("," + Environment.NewLine + "    ",
            cols.Select(c => FormatValue(c.Value))));

        sb.AppendLine(");");

        if (hasIdentity)
            sb.AppendLine($"SET IDENTITY_INSERT {qualifiedTable} OFF;");

        return sb.ToString();
    }

    /// <summary>
    /// For an inserted row, generate a DELETE to remove it.
    /// Prefers identity/PK columns for the WHERE clause when available.
    /// </summary>
    private static string? GenerateDelete(
        RecoveredRow row,
        string qualifiedTable,
        HashSet<string> identityColumns)
    {
        var values = row.AfterValues.Count > 0 ? row.AfterValues : row.BeforeValues;
        if (values.Count == 0)
            return null;

        var cols = values
            .Where(kv => (kv.Key.Length == 0 || kv.Key[0] != '_') && kv.Value != null)
            .ToList();

        if (cols.Count == 0)
            return null;

        // If we have identity columns, use them for the WHERE (most precise)
        var whereCols = cols
            .Where(c => identityColumns.Contains(c.Key))
            .ToList();

        // Fall back to all non-null columns if no identity column found
        if (whereCols.Count == 0)
            whereCols = cols;

        var sb = new StringBuilder();
        sb.AppendLine($"-- Undo INSERT at LSN {FormatCommentValue(row.Lsn)} (TxId: {FormatCommentValue(row.TransactionId)})");

        if (row.Timestamp.HasValue)
            sb.AppendLine($"-- Transaction time: {row.Timestamp.Value:yyyy-MM-dd HH:mm:ss.fff}");

        sb.AppendLine($"DELETE TOP(1) FROM {qualifiedTable}");
        sb.AppendLine("WHERE " + string.Join(Environment.NewLine + "  AND ",
            whereCols.Select(c => $"{SqlIdentifier.Quote(c.Key)} = {FormatValue(c.Value)}")));
        sb.AppendLine(";");

        return sb.ToString();
    }

    /// <summary>
    /// For a modified row, generate an UPDATE to restore the old values.
    /// </summary>
    private static string? GenerateUpdate(RecoveredRow row, string qualifiedTable)
    {
        if (row.BeforeValues.Count == 0)
            return null;

        var oldCols = row.BeforeValues
            .Where(kv => (kv.Key.Length == 0 || kv.Key[0] != '_') && !kv.Key.EndsWith(" (possible)"))
            .ToList();

        var newCols = row.AfterValues
            .Where(kv => (kv.Key.Length == 0 || kv.Key[0] != '_') && !kv.Key.EndsWith(" (possible)"))
            .ToList();

        // If we only have "possible" matches, use those with a warning
        if (oldCols.Count == 0)
        {
            oldCols = row.BeforeValues
                .Where(kv => kv.Key.EndsWith(" (possible)"))
                .Select(kv => new KeyValuePair<string, object?>(
                    kv.Key.Replace(" (possible)", ""), kv.Value))
                .ToList();
            newCols = row.AfterValues
                .Where(kv => kv.Key.EndsWith(" (possible)"))
                .Select(kv => new KeyValuePair<string, object?>(
                    kv.Key.Replace(" (possible)", ""), kv.Value))
                .ToList();
        }

        if (oldCols.Count == 0)
            return null;

        var sb = new StringBuilder();
        sb.AppendLine($"-- Undo UPDATE at LSN {FormatCommentValue(row.Lsn)} (TxId: {FormatCommentValue(row.TransactionId)})");
        sb.AppendLine("-- WARNING: Partial row modification — verify column mapping");

        if (row.Timestamp.HasValue)
            sb.AppendLine($"-- Transaction time: {row.Timestamp.Value:yyyy-MM-dd HH:mm:ss.fff}");

        sb.AppendLine($"UPDATE TOP(1) {qualifiedTable}");
        sb.AppendLine("SET " + string.Join("," + Environment.NewLine + "    ",
            oldCols.Select(c => $"{SqlIdentifier.Quote(c.Key)} = {FormatValue(c.Value)}")));

        if (newCols.Count > 0)
        {
            sb.AppendLine("WHERE " + string.Join(Environment.NewLine + "  AND ",
                newCols.Select(c => $"{SqlIdentifier.Quote(c.Key)} = {FormatValue(c.Value)}")));
        }

        sb.AppendLine(";");

        return sb.ToString();
    }

    /// <summary>
    /// Formats "dbo.Customers" as "[dbo].[Customers]".
    /// </summary>
    private static string FormatTableName(string tableName) =>
        SqlIdentifier.QuoteTableName(tableName);

    private static string FormatCommentValue(string value) =>
        value.Replace('\r', ' ').Replace('\n', ' ');

    private static string FormatValue(object? value) => value switch
    {
        null => "NULL",
        string s => $"N'{s.Replace("'", "''")}'",
        bool b => b ? "1" : "0",
        DateTime dt => $"'{dt:yyyy-MM-dd HH:mm:ss.fff}'",
        decimal m => m.ToString(CultureInfo.InvariantCulture),
        float f => f.ToString(CultureInfo.InvariantCulture),
        double d => d.ToString(CultureInfo.InvariantCulture),
        byte b => b.ToString(),
        short s => s.ToString(),
        int i => i.ToString(),
        long l => l.ToString(),
        Guid g => $"'{g}'",
        byte[] bytes => $"0x{FormatHex(bytes)}",
        _ => $"N'{Convert.ToString(value, CultureInfo.InvariantCulture)?.Replace("'", "''")}'"
    };

    private static string FormatHex(byte[] bytes)
    {
#if NET5_0_OR_GREATER
        return Convert.ToHexString(bytes);
#else
        return BitConverter.ToString(bytes).Replace("-", "");
#endif
    }
}
