using Microsoft.Data.SqlClient;
using SqlRowRecover.Core.Models;
using System.Data;

namespace SqlRowRecover.Core.LogParsing;

/// <summary>
/// Reads raw transaction log records from a SQL Server database using
/// the undocumented fn_dblog() and fn_dump_dblog() functions.
///
/// fn_dblog(start_lsn, end_lsn) — reads the active transaction log.
/// fn_dump_dblog(start_lsn, end_lsn, ..., backup_path, ...) — reads from a .bak/.trn file.
///
/// Both return one row per log record with columns like [Operation], [Context],
/// [Transaction ID], [AllocUnitName], [RowLog Contents 0-4], etc.
/// </summary>
public class TransactionLogReader
{
    private readonly string _connectionString;

    public TransactionLogReader(string connectionString)
    {
        _connectionString = connectionString;
    }

    /// <summary>
    /// Read log records for a specific table from the live transaction log.
    /// </summary>
    public async Task<List<TransactionLogRecord>> ReadFromLiveLogAsync(
        string databaseName,
        string tableName,
        int maxRecords = 100_000,
        CancellationToken ct = default)
    {
        var sql = $"""
            USE [{databaseName}];

            SELECT TOP (@MaxRecords)
                [Current LSN],
                [Operation],
                [Context],
                [Transaction ID],
                [AllocUnitName],
                [RowLog Contents 0],
                [RowLog Contents 1],
                [RowLog Contents 2],
                [RowLog Contents 3],
                [Log Record],
                [Page ID],
                [Slot ID]
            FROM fn_dblog(NULL, NULL)
            WHERE ([AllocUnitName] = @TableName
                   OR [AllocUnitName] LIKE @TableName + '.%')
              AND [Operation] IN (
                  'LOP_INSERT_ROWS',
                  'LOP_DELETE_ROWS',
                  'LOP_MODIFY_ROW',
                  'LOP_MODIFY_COLUMNS'
              )
              AND [Context] IN (
                  'LCX_HEAP',
                  'LCX_CLUSTERED',
                  'LCX_MARK_AS_GHOST',
                  'LCX_TEXT_MIX'
              )
            ORDER BY [Current LSN];
            """;

        return await ExecuteLogQueryAsync(sql, tableName, maxRecords, ct);
    }

    /// <summary>
    /// Read log records from a backup file (.bak) using fn_dump_dblog().
    /// </summary>
    public async Task<List<TransactionLogRecord>> ReadFromBackupAsync(
        string databaseName,
        string tableName,
        string backupFilePath,
        int maxRecords = 100_000,
        CancellationToken ct = default)
    {
        // fn_dump_dblog has a complex signature with many NULL placeholders.
        // The backup path goes in parameter position 3 (1-indexed),
        // and the rest are NULL device paths.
        var sql = $"""
            USE [{databaseName}];

            SELECT TOP (@MaxRecords)
                [Current LSN],
                [Operation],
                [Context],
                [Transaction ID],
                [AllocUnitName],
                [RowLog Contents 0],
                [RowLog Contents 1],
                [RowLog Contents 2],
                [RowLog Contents 3],
                [Log Record],
                [Page ID],
                [Slot ID]
            FROM fn_dump_dblog(
                NULL, NULL, N'DISK', 1, 1,
                @BackupPath,
                -- 64 NULL device path placeholders (required by the function signature)
                {string.Join(", ", Enumerable.Repeat("DEFAULT", 64))}
            )
            WHERE ([AllocUnitName] = @TableName
                   OR [AllocUnitName] LIKE @TableName + '.%')
              AND [Operation] IN (
                  'LOP_INSERT_ROWS',
                  'LOP_DELETE_ROWS',
                  'LOP_MODIFY_ROW',
                  'LOP_MODIFY_COLUMNS'
              )
              AND [Context] IN (
                  'LCX_HEAP',
                  'LCX_CLUSTERED',
                  'LCX_MARK_AS_GHOST',
                  'LCX_TEXT_MIX'
              )
            ORDER BY [Current LSN];
            """;

        return await ExecuteLogQueryAsync(sql, tableName, maxRecords, ct, backupFilePath);
    }

    /// <summary>
    /// Read all transaction begin/commit records to correlate timestamps.
    /// </summary>
    public async Task<Dictionary<string, (DateTime BeginTime, string Name)>>
        ReadTransactionTimesAsync(string databaseName, CancellationToken ct = default)
    {
        var sql = $"""
            USE [{databaseName}];

            SELECT
                [Transaction ID],
                [Begin Time],
                [Transaction Name]
            FROM fn_dblog(NULL, NULL)
            WHERE [Operation] = 'LOP_BEGIN_XACT';
            """;

        var result = new Dictionary<string, (DateTime, string)>();

        await using var conn = new SqlConnection(_connectionString);
        await conn.OpenAsync(ct);

        await using var cmd = new SqlCommand(sql, conn);
        cmd.CommandTimeout = 300;

        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            var txId = reader.GetString(0);
            var beginTimeStr = reader.IsDBNull(1) ? null : reader.GetString(1);
            var txName = reader.IsDBNull(2) ? "" : reader.GetString(2);

            if (beginTimeStr != null && DateTime.TryParse(beginTimeStr, out var beginTime))
            {
                result.TryAdd(txId, (beginTime, txName));
            }
        }

        return result;
    }

    /// <summary>
    /// Get column metadata for a table so we can interpret the raw row bytes.
    /// </summary>
    public async Task<List<TableColumnInfo>> GetTableSchemaAsync(
        string databaseName,
        string tableName,
        CancellationToken ct = default)
    {
        // Parse schema and table from "dbo.Customers" format
        var parts = tableName.Split('.');
        var schema = parts.Length > 1 ? parts[0] : "dbo";
        var table = parts.Length > 1 ? parts[1] : parts[0];

        var sql = $"""
            USE [{databaseName}];

            SELECT
                c.column_id,
                c.name AS column_name,
                t.name AS data_type,
                c.max_length,
                c.precision,
                c.scale,
                c.is_nullable,
                c.is_identity,
                c.is_computed
            FROM sys.columns c
            JOIN sys.types t ON c.user_type_id = t.user_type_id
            JOIN sys.tables tbl ON c.object_id = tbl.object_id
            JOIN sys.schemas s ON tbl.schema_id = s.schema_id
            WHERE s.name = @Schema
              AND tbl.name = @Table
            ORDER BY c.column_id;
            """;

        var columns = new List<TableColumnInfo>();

        await using var conn = new SqlConnection(_connectionString);
        await conn.OpenAsync(ct);

        await using var cmd = new SqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("@Schema", schema);
        cmd.Parameters.AddWithValue("@Table", table);
        cmd.CommandTimeout = 30;

        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            columns.Add(new TableColumnInfo
            {
                ColumnId = reader.GetInt32(0),
                ColumnName = reader.GetString(1),
                DataType = reader.GetString(2),
                MaxLength = reader.GetInt16(3),
                Precision = reader.GetByte(4),
                Scale = reader.GetByte(5),
                IsNullable = reader.GetBoolean(6),
                IsIdentity = reader.GetBoolean(7),
                IsComputed = reader.GetBoolean(8)
            });
        }

        return columns;
    }

    private async Task<List<TransactionLogRecord>> ExecuteLogQueryAsync(
        string sql,
        string tableName,
        int maxRecords,
        CancellationToken ct,
        string? backupPath = null)
    {
        var records = new List<TransactionLogRecord>();

        await using var conn = new SqlConnection(_connectionString);
        await conn.OpenAsync(ct);

        await using var cmd = new SqlCommand(sql, conn);
        cmd.CommandTimeout = 600; // Log scans can be slow
        cmd.Parameters.AddWithValue("@TableName", tableName);
        cmd.Parameters.AddWithValue("@MaxRecords", maxRecords);

        if (backupPath != null)
            cmd.Parameters.AddWithValue("@BackupPath", backupPath);

        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            var rawOp = reader.GetString(1);
            records.Add(new TransactionLogRecord
            {
                Lsn = reader.GetString(0),
                RawOperation = rawOp,
                Operation = LogOperationMapper.FromLogString(rawOp),
                Context = reader.IsDBNull(2) ? "" : reader.GetString(2),
                TransactionId = reader.GetString(3),
                TableName = reader.IsDBNull(4) ? tableName : reader.GetString(4),
                RowLogContents0 = reader.IsDBNull(5) ? null : (byte[])reader[5],
                RowLogContents1 = reader.IsDBNull(6) ? null : (byte[])reader[6],
                RowLogContents2 = reader.IsDBNull(7) ? null : (byte[])reader[7],
                RowLogContents3 = reader.IsDBNull(8) ? null : (byte[])reader[8],
                LogRecord = reader.IsDBNull(9) ? null : (byte[])reader[9],
                PageId = reader.IsDBNull(10) ? null : reader.GetString(10),
                SlotId = reader.IsDBNull(11) ? null : reader.GetInt32(11)
            });
        }

        return records;
    }
}
