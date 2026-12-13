using SqlRowRecover.Core.Models;
using System.Text;

namespace SqlRowRecover.Core.LogParsing;

/// <summary>
/// Parses raw row bytes from [RowLog Contents 0/1] into typed column values.
///
/// SQL Server stores heap/clustered-index rows in a well-documented physical format:
///
///   [Status Bits A (1 byte)]
///   [Status Bits B (1 byte)]
///   [Fixed-length data offset (2 bytes, little-endian)]
///   [Fixed-length column data]
///   [Number of columns (2 bytes)]
///   [Null bitmap (ceil(numCols/8) bytes)]
///   [Number of variable-length columns (2 bytes)]
///   [Variable-length column offset array (2 bytes each)]
///   [Variable-length column data]
///
/// The log's [RowLog Contents 0] for a DELETE contains the full deleted row.
/// For an INSERT, [RowLog Contents 0] contains the full inserted row.
/// For LOP_MODIFY_ROW, Contents 0 is the old value and Contents 1 is the new value
/// of the modified portion (not the full row).
/// </summary>
public class RowDataParser
{
    /// <summary>
    /// Parse a full row image (from DELETE or INSERT log records).
    /// Returns column name → typed value pairs.
    /// </summary>
    public Dictionary<string, object?> ParseFullRow(
        byte[] rowData,
        List<TableColumnInfo> columns)
    {
        var result = new Dictionary<string, object?>();

        if (rowData.Length < 4)
            return result;

        try
        {
            int offset = 0;

            // Status bits A and B (2 bytes)
            offset += 2;

            // Fixed-length data end offset (2 bytes, little-endian)
            int fixedDataEnd = BitConverter.ToUInt16(rowData, offset);
            offset += 2;

            // Parse fixed-length columns
            var fixedCols = columns.Where(c => c.IsFixedLength && !c.IsComputed)
                                   .OrderBy(c => c.ColumnId)
                                   .ToList();

            foreach (var col in fixedCols)
            {
                if (offset + col.FixedSize > rowData.Length)
                {
                    result[col.ColumnName] = null;
                    continue;
                }

                result[col.ColumnName] = ReadFixedValue(rowData, offset, col);
                offset += col.FixedSize;
            }

            // Jump to fixed data end for null bitmap
            offset = fixedDataEnd;

            if (offset + 2 > rowData.Length)
                return result;

            // Number of columns in this row (2 bytes)
            int numColumns = BitConverter.ToUInt16(rowData, offset);
            offset += 2;

            // Null bitmap: ceil(numColumns / 8) bytes
            int nullBitmapLength = (numColumns + 7) / 8;
            byte[] nullBitmap = new byte[nullBitmapLength];

            if (offset + nullBitmapLength > rowData.Length)
                return result;

            Array.Copy(rowData, offset, nullBitmap, 0, nullBitmapLength);
            offset += nullBitmapLength;

            // Apply null bitmap to already-parsed fixed columns
            foreach (var col in columns.Where(c => !c.IsComputed))
            {
                int colIndex = col.ColumnId - 1; // 0-based
                if (colIndex < numColumns && IsNull(nullBitmap, colIndex))
                {
                    result[col.ColumnName] = null;
                }
            }

            // Variable-length columns
            var varCols = columns.Where(c => !c.IsFixedLength && !c.IsComputed)
                                 .OrderBy(c => c.ColumnId)
                                 .ToList();

            if (varCols.Count == 0 || offset + 2 > rowData.Length)
                return result;

            int numVarCols = BitConverter.ToUInt16(rowData, offset);
            offset += 2;

            if (numVarCols == 0)
                return result;

            // Read variable-length column end offsets (2 bytes each)
            var varColEndOffsets = new int[numVarCols];
            for (int i = 0; i < numVarCols; i++)
            {
                if (offset + 2 > rowData.Length)
                    break;
                varColEndOffsets[i] = BitConverter.ToUInt16(rowData, offset);
                offset += 2;
            }

            // Parse variable-length column data
            int varDataStart = offset;
            for (int i = 0; i < Math.Min(numVarCols, varCols.Count); i++)
            {
                var col = varCols[i];
                int colIndex = col.ColumnId - 1;

                if (colIndex < numColumns && IsNull(nullBitmap, colIndex))
                {
                    result[col.ColumnName] = null;
                    continue;
                }

                int dataEnd = varColEndOffsets[i];
                int dataStart = i == 0 ? varDataStart : varColEndOffsets[i - 1];

                // High bit set means the column is actually storing a complex type pointer
                if ((dataEnd & 0x8000) != 0)
                {
                    result[col.ColumnName] = "[LOB/complex data]";
                    continue;
                }

                int length = dataEnd - dataStart;
                if (length <= 0 || dataStart + length > rowData.Length)
                {
                    result[col.ColumnName] = null;
                    continue;
                }

                result[col.ColumnName] = ReadVariableValue(rowData, dataStart, length, col);
            }
        }
        catch (Exception ex)
        {
            result["_ParseError"] = ex.Message;
        }

        return result;
    }

    /// <summary>
    /// Parse a partial row modification (LOP_MODIFY_ROW).
    /// Returns the old and new values for the modified columns.
    /// This is a simplified version — real-world parsing would need
    /// the slot offset to identify which columns changed.
    /// </summary>
    public (Dictionary<string, object?> OldValues, Dictionary<string, object?> NewValues)
        ParseModification(
            byte[]? oldData,
            byte[]? newData,
            List<TableColumnInfo> columns,
            TransactionLogRecord record)
    {
        // For LOP_MODIFY_ROW, the log stores only the changed bytes
        // at a specific offset within the row. Without knowing the
        // exact offset and which column it maps to, we store the raw bytes.
        // A full implementation would use the page offset from the log record
        // to determine which column was modified.

        var oldValues = new Dictionary<string, object?>();
        var newValues = new Dictionary<string, object?>();

        if (oldData != null)
            oldValues["_RawOldBytes"] = BitConverter.ToString(oldData);

        if (newData != null)
            newValues["_RawNewBytes"] = BitConverter.ToString(newData);

        // Try to infer modified column from data length matching
        if (oldData != null && newData != null && oldData.Length == newData.Length)
        {
            foreach (var col in columns.Where(c => c.IsFixedLength && !c.IsComputed))
            {
                if (col.FixedSize == oldData.Length)
                {
                    oldValues[col.ColumnName + " (possible)"] =
                        ReadFixedValue(oldData, 0, col);
                    newValues[col.ColumnName + " (possible)"] =
                        ReadFixedValue(newData, 0, col);
                }
            }
        }

        return (oldValues, newValues);
    }

    private static object? ReadFixedValue(byte[] data, int offset, TableColumnInfo col)
    {
        try
        {
            return col.DataType switch
            {
                "tinyint" => data[offset],
                "smallint" => BitConverter.ToInt16(data, offset),
                "int" => BitConverter.ToInt32(data, offset),
                "bigint" => BitConverter.ToInt64(data, offset),
                "bit" => data[offset] != 0,
                "real" => BitConverter.ToSingle(data, offset),
                "float" => col.MaxLength <= 4
                    ? BitConverter.ToSingle(data, offset)
                    : BitConverter.ToDouble(data, offset),
                "smallmoney" => BitConverter.ToInt32(data, offset) / 10000m,
                "money" => BitConverter.ToInt64(data, offset) / 10000m,
                "datetime" => ParseDateTime(data, offset),
                "smalldatetime" => ParseSmallDateTime(data, offset),
                "date" => ParseDate(data, offset),
                "uniqueidentifier" => ParseGuid(data, offset),
                "char" => Encoding.ASCII.GetString(data, offset, col.MaxLength).TrimEnd(),
                "nchar" => Encoding.Unicode.GetString(data, offset, col.MaxLength).TrimEnd(),
                "binary" => BitConverter.ToString(data, offset, col.MaxLength),
                "decimal" or "numeric" => ParseDecimal(data, offset, col),
                _ => BitConverter.ToString(data, offset, Math.Min(col.FixedSize, data.Length - offset))
            };
        }
        catch
        {
            return $"[parse error at offset {offset}]";
        }
    }

    private static object? ReadVariableValue(byte[] data, int offset, int length, TableColumnInfo col)
    {
        try
        {
            return col.DataType switch
            {
                "varchar" or "text" => Encoding.ASCII.GetString(data, offset, length),
                "nvarchar" or "ntext" => Encoding.Unicode.GetString(data, offset, length),
                "varbinary" or "image" => BitConverter.ToString(data, offset, length),
                "xml" => Encoding.Unicode.GetString(data, offset, length),
                _ => BitConverter.ToString(data, offset, length)
            };
        }
        catch
        {
            return $"[parse error at offset {offset}, length {length}]";
        }
    }

    private static DateTime ParseDateTime(byte[] data, int offset)
    {
        // SQL datetime: 4 bytes for days since 1900-01-01, 4 bytes for 1/300s ticks
        int timePart = BitConverter.ToInt32(data, offset);
        int daysPart = BitConverter.ToInt32(data, offset + 4);
        var baseDate = new DateTime(1900, 1, 1);
        return baseDate.AddDays(daysPart).AddSeconds(timePart / 300.0);
    }

    private static DateTime ParseSmallDateTime(byte[] data, int offset)
    {
        ushort daysPart = BitConverter.ToUInt16(data, offset);
        ushort minutesPart = BitConverter.ToUInt16(data, offset + 2);
        var baseDate = new DateTime(1900, 1, 1);
        return baseDate.AddDays(daysPart).AddMinutes(minutesPart);
    }

    private static DateOnly ParseDate(byte[] data, int offset)
    {
        // 3-byte integer representing days since 0001-01-01
        int days = data[offset] | (data[offset + 1] << 8) | (data[offset + 2] << 16);
        return DateOnly.FromDateTime(DateTime.MinValue.AddDays(days));
    }

    private static Guid ParseGuid(byte[] data, int offset)
    {
        var guidBytes = new byte[16];
        Array.Copy(data, offset, guidBytes, 0, 16);
        return new Guid(guidBytes);
    }

    private static decimal ParseDecimal(byte[] data, int offset, TableColumnInfo col)
    {
        // SQL decimal: 1 byte sign + 4/8/12/16 bytes integer
        int byteCount = col.FixedSize;
        bool positive = data[offset] == 1;
        int intBytes = byteCount - 1;

        // Read as a big integer (little-endian within each 4-byte group)
        decimal result = 0;
        decimal multiplier = 1;
        for (int i = 0; i < intBytes && i + offset + 1 < data.Length; i += 4)
        {
            int chunk = BitConverter.ToInt32(data, offset + 1 + i);
            result += chunk * multiplier;
            multiplier *= 4294967296m; // 2^32
        }

        // Apply scale
        for (int i = 0; i < col.Scale; i++)
            result /= 10;

        return positive ? result : -result;
    }

    private static bool IsNull(byte[] nullBitmap, int columnIndex)
    {
        int byteIndex = columnIndex / 8;
        int bitIndex = columnIndex % 8;
        if (byteIndex >= nullBitmap.Length) return false;
        return (nullBitmap[byteIndex] & (1 << bitIndex)) != 0;
    }
}
