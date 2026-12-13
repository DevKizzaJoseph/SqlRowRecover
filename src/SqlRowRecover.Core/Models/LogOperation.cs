namespace SqlRowRecover.Core.Models;

/// <summary>
/// The DML operations we care about in the transaction log.
/// </summary>
public enum LogOperation
{
    Insert,
    Delete,
    ModifyRow,
    ModifyColumns,
    Unknown
}

/// <summary>
/// Maps raw fn_dblog() operation strings to our enum.
/// </summary>
public static class LogOperationMapper
{
    public static LogOperation FromLogString(string operation) => operation.Trim() switch
    {
        "LOP_INSERT_ROWS" => LogOperation.Insert,
        "LOP_DELETE_ROWS" => LogOperation.Delete,
        "LOP_MODIFY_ROW" => LogOperation.ModifyRow,
        "LOP_MODIFY_COLUMNS" => LogOperation.ModifyColumns,
        _ => LogOperation.Unknown
    };
}
