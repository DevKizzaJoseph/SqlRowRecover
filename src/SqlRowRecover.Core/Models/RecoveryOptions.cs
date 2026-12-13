namespace SqlRowRecover.Core.Models;

/// <summary>
/// Configuration for a recovery scan.
/// </summary>
public class RecoveryOptions
{
    /// <summary>SQL Server connection string.</summary>
    public string ConnectionString { get; set; } = string.Empty;

    /// <summary>Database to scan.</summary>
    public string DatabaseName { get; set; } = string.Empty;

    /// <summary>Schema-qualified table name (e.g., "dbo.Customers").</summary>
    public string TableName { get; set; } = string.Empty;

    /// <summary>
    /// Start of the time window to scan. Null = scan from earliest available.
    /// </summary>
    public DateTime? FromTime { get; set; }

    /// <summary>
    /// End of the time window to scan. Null = scan to most recent.
    /// </summary>
    public DateTime? ToTime { get; set; }

    /// <summary>
    /// Filter to specific operation types. Null = all operations.
    /// </summary>
    public LogOperation[]? OperationFilter { get; set; }

    /// <summary>
    /// Path to a .bak file to read the log from, instead of the live log.
    /// Uses fn_dump_dblog() instead of fn_dblog().
    /// </summary>
    public string? BackupFilePath { get; set; }

    /// <summary>
    /// Path to transaction log backup (.trn) for point-in-time recovery.
    /// </summary>
    public string? LogBackupFilePath { get; set; }

    /// <summary>Whether to read from a backup file vs the live transaction log.</summary>
    public bool UseBackupFile => !string.IsNullOrEmpty(BackupFilePath);

    /// <summary>Max number of log records to scan (safety limit).</summary>
    public int MaxRecords { get; set; } = 100_000;
}
