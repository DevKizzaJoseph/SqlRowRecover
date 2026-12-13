namespace SqlRowRecover.Core.Models;

/// <summary>
/// Metadata about a single column, pulled from sys.columns + sys.types.
/// Used to interpret the raw bytes in log records.
/// </summary>
public class TableColumnInfo
{
    public int ColumnId { get; set; }
    public string ColumnName { get; set; } = string.Empty;
    public string DataType { get; set; } = string.Empty;
    public int MaxLength { get; set; }
    public byte Precision { get; set; }
    public byte Scale { get; set; }
    public bool IsNullable { get; set; }
    public bool IsIdentity { get; set; }
    public bool IsComputed { get; set; }

    /// <summary>Whether this is a fixed-length type (int, datetime, char, etc.).</summary>
    public bool IsFixedLength => DataType switch
    {
        "int" or "bigint" or "smallint" or "tinyint" => true,
        "bit" => true,
        "float" or "real" => true,
        "money" or "smallmoney" => true,
        "datetime" or "datetime2" or "smalldatetime" or "date" or "time" => true,
        "char" or "nchar" or "binary" => true,
        "uniqueidentifier" => true,
        "decimal" or "numeric" => true,
        _ => false
    };

    /// <summary>The fixed storage size in bytes for this type, or -1 for variable.</summary>
    public int FixedSize => DataType switch
    {
        "tinyint" => 1,
        "smallint" => 2,
        "int" => 4,
        "bigint" => 8,
        "bit" => 1, // simplified; real bit packing is more complex
        "real" => 4,
        "float" => MaxLength <= 4 ? 4 : 8,
        "smallmoney" => 4,
        "money" => 8,
        "smalldatetime" => 4,
        "datetime" => 8,
        "date" => 3,
        "uniqueidentifier" => 16,
        "char" or "binary" => MaxLength,
        "nchar" => MaxLength, // already in bytes from sys.columns
        "decimal" or "numeric" => PrecisionToBytes(Precision),
        _ => -1
    };

    private static int PrecisionToBytes(byte precision) => precision switch
    {
        <= 9 => 5,
        <= 19 => 9,
        <= 28 => 13,
        _ => 17
    };
}
