namespace SqlRowRecover.Core.Models;

/// <summary>
/// Represents a single parsed record from the transaction log.
/// Each record captures one DML operation (INSERT, UPDATE, DELETE)
/// against a specific row.
/// </summary>
public class TransactionLogRecord
{
    /// <summary>Log Sequence Number — uniquely identifies this log record.</summary>
    public string Lsn { get; set; } = string.Empty;

    /// <summary>The DML operation type.</summary>
    public LogOperation Operation { get; set; }

    /// <summary>Raw operation string from fn_dblog().</summary>
    public string RawOperation { get; set; } = string.Empty;

    /// <summary>Transaction context (e.g., LCX_HEAP, LCX_CLUSTERED).</summary>
    public string Context { get; set; } = string.Empty;

    /// <summary>Internal transaction ID grouping related operations.</summary>
    public string TransactionId { get; set; } = string.Empty;

    /// <summary>
    /// Schema-qualified table name from [AllocUnitName].
    /// Example: "dbo.Customers"
    /// </summary>
    public string TableName { get; set; } = string.Empty;

    /// <summary>
    /// For DELETE and the before-image of UPDATE: the old row bytes.
    /// Corresponds to [RowLog Contents 0].
    /// </summary>
    public byte[]? RowLogContents0 { get; set; }

    /// <summary>
    /// For INSERT and the after-image of UPDATE: the new row bytes.
    /// Corresponds to [RowLog Contents 1].
    /// </summary>
    public byte[]? RowLogContents1 { get; set; }

    /// <summary>
    /// Additional column data for LOP_MODIFY_COLUMNS.
    /// Corresponds to [RowLog Contents 2].
    /// </summary>
    public byte[]? RowLogContents2 { get; set; }

    /// <summary>
    /// Additional column data for LOP_MODIFY_COLUMNS.
    /// Corresponds to [RowLog Contents 3].
    /// </summary>
    public byte[]? RowLogContents3 { get; set; }

    /// <summary>
    /// Full raw log record bytes for advanced parsing.
    /// </summary>
    public byte[]? LogRecord { get; set; }

    /// <summary>
    /// When the enclosing transaction began (from LOP_BEGIN_XACT).
    /// Populated during transaction correlation.
    /// </summary>
    public DateTime? TransactionBeginTime { get; set; }

    /// <summary>
    /// Name/description of the transaction (e.g., "user_transaction", "UPDATE").
    /// </summary>
    public string? TransactionName { get; set; }

    /// <summary>Page ID where this row lives.</summary>
    public string? PageId { get; set; }

    /// <summary>Slot index within the page.</summary>
    public int? SlotId { get; set; }

    public override string ToString() =>
        $"[{Lsn}] {RawOperation} on {TableName} (TxId: {TransactionId})";
}
