using SqlRowRecover.Core.LogParsing;
using SqlRowRecover.Core.Models;

namespace SqlRowRecover.Core.Recovery;

/// <summary>
/// Orchestrates the full recovery pipeline:
/// 1. Read table schema (so we know how to interpret bytes)
/// 2. Read transaction log records for the target table
/// 3. Correlate transaction timestamps
/// 4. Parse raw row data into typed values
/// 5. Apply time and operation filters
/// 6. Return structured results with undo scripts
/// </summary>
public class RecoveryEngine
{
    private readonly TransactionLogReader _logReader;
    private readonly RowDataParser _rowParser;

    public RecoveryEngine(string connectionString)
    {
        _logReader = new TransactionLogReader(connectionString);
        _rowParser = new RowDataParser();
    }

    /// <summary>
    /// Run a full recovery scan and return structured results.
    /// </summary>
    public async Task<RecoveryResult> RecoverAsync(
        RecoveryOptions options,
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        var result = new RecoveryResult
        {
            DatabaseName = options.DatabaseName,
            TableName = options.TableName,
            ScanFrom = options.FromTime ?? DateTime.MinValue,
            ScanTo = options.ToTime ?? DateTime.MaxValue
        };

        // Step 1: Get table schema
        progress?.Report($"Reading schema for {options.TableName}...");
        var columns = await _logReader.GetTableSchemaAsync(
            options.DatabaseName, options.TableName, ct);
        result.Columns = columns;

        if (columns.Count == 0)
        {
            progress?.Report("ERROR: Table not found or has no columns.");
            return result;
        }

        progress?.Report($"Found {columns.Count} columns.");

        // Step 2: Read log records
        progress?.Report("Scanning transaction log...");

        List<TransactionLogRecord> records;
        if (options.UseBackupFile)
        {
            records = await _logReader.ReadFromBackupAsync(
                options.DatabaseName,
                options.TableName,
                options.BackupFilePath!,
                options.MaxRecords,
                ct);
        }
        else
        {
            records = await _logReader.ReadFromLiveLogAsync(
                options.DatabaseName,
                options.TableName,
                options.MaxRecords,
                ct);
        }

        result.TotalLogRecordsScanned = records.Count;
        progress?.Report($"Found {records.Count} DML log records.");

        if (records.Count == 0)
        {
            progress?.Report("No matching log records found. The log may have been " +
                             "truncated or the table had no recent DML activity.");
            return result;
        }

        // Step 3: Correlate transaction timestamps
        progress?.Report("Correlating transaction timestamps...");
        var txTimes = await _logReader.ReadTransactionTimesAsync(
            options.DatabaseName, ct);

        foreach (var record in records)
        {
            if (txTimes.TryGetValue(record.TransactionId, out var txInfo))
            {
                record.TransactionBeginTime = txInfo.BeginTime;
                record.TransactionName = txInfo.Name;
            }
        }

        // Step 4: Apply time filter
        if (options.FromTime.HasValue || options.ToTime.HasValue)
        {
            records = records.Where(r =>
            {
                if (!r.TransactionBeginTime.HasValue)
                    return true; // Include records without timestamps

                if (options.FromTime.HasValue && r.TransactionBeginTime < options.FromTime)
                    return false;

                if (options.ToTime.HasValue && r.TransactionBeginTime > options.ToTime)
                    return false;

                return true;
            }).ToList();

            progress?.Report($"{records.Count} records after time filter.");
        }

        // Step 5: Apply operation filter
        if (options.OperationFilter is { Length: > 0 })
        {
            records = records
                .Where(r => options.OperationFilter.Contains(r.Operation))
                .ToList();

            progress?.Report($"{records.Count} records after operation filter.");
        }

        // Step 6: Parse each record into recovered rows
        progress?.Report("Parsing row data...");
        int parsed = 0, errors = 0;

        foreach (var record in records)
        {
            try
            {
                var recoveredRow = new RecoveredRow
                {
                    Lsn = record.Lsn,
                    Operation = record.Operation,
                    Timestamp = record.TransactionBeginTime,
                    TransactionId = record.TransactionId
                };

                switch (record.Operation)
                {
                    case LogOperation.Delete:
                        // For DELETE, RowLog Contents 0 has the full deleted row
                        if (record.RowLogContents0 != null)
                        {
                            recoveredRow.BeforeValues =
                                _rowParser.ParseFullRow(record.RowLogContents0, columns);
                        }
                        break;

                    case LogOperation.Insert:
                        // For INSERT, RowLog Contents 0 has the full inserted row
                        if (record.RowLogContents0 != null)
                        {
                            recoveredRow.AfterValues =
                                _rowParser.ParseFullRow(record.RowLogContents0, columns);
                        }
                        break;

                    case LogOperation.ModifyRow:
                    case LogOperation.ModifyColumns:
                        // For UPDATE, Contents 0 is old, Contents 1 is new
                        var (oldVals, newVals) = _rowParser.ParseModification(
                            record.RowLogContents0,
                            record.RowLogContents1,
                            columns,
                            record);
                        recoveredRow.BeforeValues = oldVals;
                        recoveredRow.AfterValues = newVals;
                        break;
                }

                result.Rows.Add(recoveredRow);
                parsed++;
            }
            catch (Exception ex)
            {
                errors++;
                result.Rows.Add(new RecoveredRow
                {
                    Lsn = record.Lsn,
                    Operation = record.Operation,
                    Timestamp = record.TransactionBeginTime,
                    TransactionId = record.TransactionId,
                    BeforeValues = new Dictionary<string, object?>
                    {
                        ["_ParseError"] = ex.Message
                    }
                });
            }
        }

        progress?.Report($"Parsed {parsed} rows ({errors} errors).");
        return result;
    }
}
