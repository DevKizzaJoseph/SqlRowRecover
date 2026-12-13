namespace SqlRowRecover.Core;

public static class SqlIdentifier
{
    public static string Quote(string identifier)
    {
        if (string.IsNullOrWhiteSpace(identifier))
            throw new ArgumentException("SQL identifiers cannot be null, empty, or whitespace.", nameof(identifier));

        return $"[{identifier.Replace("]", "]]")}]";
    }

    public static (string Schema, string Table) SplitTableName(string tableName)
    {
        if (string.IsNullOrWhiteSpace(tableName))
            throw new ArgumentException("A table name is required.", nameof(tableName));

        var parts = tableName.Split('.');
        if (parts.Length == 1 && !string.IsNullOrWhiteSpace(parts[0]))
            return ("dbo", parts[0]);

        if (parts.Length == 2 && parts.All(part => !string.IsNullOrWhiteSpace(part)))
            return (parts[0], parts[1]);

        throw new ArgumentException("Table names must be provided as 'table' or 'schema.table'.", nameof(tableName));
    }

    public static string QuoteTableName(string tableName)
    {
        var (schema, table) = SplitTableName(tableName);
        return $"{Quote(schema)}.{Quote(table)}";
    }
}
