using SqlRowRecover.Core.Recovery;

namespace SqlRowRecover.Core.Models;

/// <summary>
/// A row reconstructed from log records, with column names mapped to values.
/// </summary>
public class RecoveredRow
{
    /// <summary>The LSN of the log record this row was recovered from.</summary>
    public string Lsn { get; set; } = string.Empty;

    /// <summary>What happened to this row (Deleted, Updated, Inserted).</summary>
    public LogOperation Operation { get; set; }

    /// <summary>When the transaction occurred.</summary>
    public DateTime? Timestamp { get; set; }

    /// <summary>The transaction ID.</summary>
    public string TransactionId { get; set; } = string.Empty;

    /// <summary>
    /// Column name → value pairs for the before-image (what the row looked like
    /// before the operation). Present for DELETE and UPDATE.
    /// </summary>
    public Dictionary<string, object?> BeforeValues { get; set; } = new();

    /// <summary>
    /// Column name → value pairs for the after-image (what the row looks like
    /// after the operation). Present for INSERT and UPDATE.
    /// </summary>
    public Dictionary<string, object?> AfterValues { get; set; } = new();
}

/// <summary>
/// The complete result of a recovery scan.
/// </summary>
public class RecoveryResult
{
    public string DatabaseName { get; set; } = string.Empty;
    public string TableName { get; set; } = string.Empty;
    public DateTime ScanFrom { get; set; }
    public DateTime ScanTo { get; set; }
    public List<TableColumnInfo> Columns { get; set; } = new();
    public List<RecoveredRow> Rows { get; set; } = new();
    public int TotalLogRecordsScanned { get; set; }

    /// <summary>
    /// Generate undo SQL to reverse the detected changes.
    /// </summary>
    public List<string> GenerateUndoScripts() => Rows
        .Select(r => UndoScriptGenerator.GenerateUndo(r, TableName, Columns))
        .Where(s => s is not null)
        .Cast<string>()
        .ToList();
}
