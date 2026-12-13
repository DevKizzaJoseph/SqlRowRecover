using SqlRowRecover.Core.Models;
using SqlRowRecover.Core.Recovery;

namespace SqlRowRecover.Console;

/// <summary>
/// CLI proof-of-concept for the SQL Row Recovery engine.
///
/// Usage:
///   SqlRowRecover --server localhost --database AdventureWorks --table dbo.Customers
///   SqlRowRecover --server localhost --database AdventureWorks --table dbo.Customers --from "2024-03-01 10:00" --to "2024-03-01 11:00"
///   SqlRowRecover --server localhost --database AdventureWorks --table dbo.Customers --backup "C:\Backups\AW.bak"
///   SqlRowRecover --server localhost --database AdventureWorks --table dbo.Customers --operation Delete
/// </summary>
class Program
{
    static async Task<int> Main(string[] args)
    {
        System.Console.WriteLine();
        System.Console.WriteLine("╔══════════════════════════════════════════════╗");
        System.Console.WriteLine("║  SQL Row Recover — Proof of Concept         ║");
        System.Console.WriteLine("║  Point-in-time row-level recovery           ║");
        System.Console.WriteLine("║  from SQL Server transaction logs            ║");
        System.Console.WriteLine("╚══════════════════════════════════════════════╝");
        System.Console.WriteLine();

        var options = ParseArgs(args);
        if (options == null)
        {
            PrintUsage();
            return 1;
        }

        var progress = new Progress<string>(msg =>
        {
            System.Console.ForegroundColor = ConsoleColor.DarkGray;
            System.Console.WriteLine($"  → {msg}");
            System.Console.ResetColor();
        });

        try
        {
            var engine = new RecoveryEngine(options.ConnectionString);
            var result = await engine.RecoverAsync(options, progress);

            System.Console.WriteLine();
            PrintResults(result);

            if (result.Rows.Count > 0)
            {
                System.Console.WriteLine();
                PrintUndoScripts(result);
            }

            return 0;
        }
        catch (Exception ex)
        {
            System.Console.ForegroundColor = ConsoleColor.Red;
            System.Console.WriteLine($"\nERROR: {ex.Message}");
            System.Console.ResetColor();

            if (ex.InnerException != null)
                System.Console.WriteLine($"  Inner: {ex.InnerException.Message}");

            return 1;
        }
    }

    static void PrintResults(RecoveryResult result)
    {
        System.Console.ForegroundColor = ConsoleColor.Cyan;
        System.Console.WriteLine($"═══ Recovery Results ═══");
        System.Console.ResetColor();
        System.Console.WriteLine($"Database:     {result.DatabaseName}");
        System.Console.WriteLine($"Table:        {result.TableName}");
        System.Console.WriteLine($"Columns:      {result.Columns.Count}");
        System.Console.WriteLine($"Log records:  {result.TotalLogRecordsScanned}");
        System.Console.WriteLine($"Recovered:    {result.Rows.Count} rows");
        System.Console.WriteLine();

        // Group by operation type
        var grouped = result.Rows.GroupBy(r => r.Operation);
        foreach (var group in grouped)
        {
            System.Console.ForegroundColor = group.Key switch
            {
                LogOperation.Delete => ConsoleColor.Red,
                LogOperation.Insert => ConsoleColor.Green,
                LogOperation.ModifyRow or LogOperation.ModifyColumns => ConsoleColor.Yellow,
                _ => ConsoleColor.Gray
            };

            System.Console.WriteLine($"  {group.Key}: {group.Count()} rows");
            System.Console.ResetColor();
        }

        System.Console.WriteLine();

        // Print first 10 rows with details
        int shown = 0;
        foreach (var row in result.Rows.Take(10))
        {
            System.Console.ForegroundColor = ConsoleColor.DarkYellow;
            System.Console.WriteLine($"─── [{row.Operation}] LSN: {row.Lsn} ───");
            System.Console.ResetColor();

            if (row.Timestamp.HasValue)
                System.Console.WriteLine($"  Time: {row.Timestamp.Value:yyyy-MM-dd HH:mm:ss.fff}");

            if (row.BeforeValues.Count > 0)
            {
                System.Console.ForegroundColor = ConsoleColor.Red;
                System.Console.Write("  BEFORE: ");
                System.Console.ResetColor();
                PrintValues(row.BeforeValues);
            }

            if (row.AfterValues.Count > 0)
            {
                System.Console.ForegroundColor = ConsoleColor.Green;
                System.Console.Write("  AFTER:  ");
                System.Console.ResetColor();
                PrintValues(row.AfterValues);
            }

            System.Console.WriteLine();
            shown++;
        }

        if (result.Rows.Count > 10)
        {
            System.Console.ForegroundColor = ConsoleColor.DarkGray;
            System.Console.WriteLine($"  ... and {result.Rows.Count - 10} more rows.");
            System.Console.ResetColor();
        }
    }

    static void PrintValues(Dictionary<string, object?> values)
    {
        var entries = values
            .Where(kv => kv.Key.Length == 0 || kv.Key[0] != '_')
            .Select(kv => $"{kv.Key}={FormatDisplay(kv.Value)}")
            .ToList();

        if (entries.Count <= 4)
        {
            System.Console.WriteLine(string.Join(", ", entries));
        }
        else
        {
            System.Console.WriteLine();
            foreach (var entry in entries)
                System.Console.WriteLine($"    {entry}");
        }
    }

    static string FormatDisplay(object? value) => value switch
    {
        null => "NULL",
        string s when s.Length > 50 => s[..47] + "...",
        byte[] b => $"0x{System.Convert.ToHexString(b[..Math.Min(8, b.Length)])}...",
        _ => value.ToString() ?? "NULL"
    };

    static void PrintUndoScripts(RecoveryResult result)
    {
        var scripts = result.GenerateUndoScripts();
        if (scripts.Count == 0)
        {
            System.Console.ForegroundColor = ConsoleColor.DarkGray;
            System.Console.WriteLine("No undo scripts could be generated.");
            System.Console.ResetColor();
            return;
        }

        System.Console.ForegroundColor = ConsoleColor.Cyan;
        System.Console.WriteLine($"═══ Undo Scripts ({scripts.Count}) ═══");
        System.Console.ResetColor();
        System.Console.WriteLine();

        System.Console.ForegroundColor = ConsoleColor.DarkYellow;
        System.Console.WriteLine("-- ⚠ REVIEW CAREFULLY before executing.");
        System.Console.WriteLine("-- Identity columns are handled automatically.");
        System.Console.WriteLine("-- Run inside a transaction:");
        System.Console.WriteLine("-- BEGIN TRAN; <scripts> COMMIT; -- or ROLLBACK;");
        System.Console.ResetColor();
        System.Console.WriteLine();

        foreach (var script in scripts.Take(5))
        {
            System.Console.ForegroundColor = ConsoleColor.White;
            System.Console.WriteLine(script);
            System.Console.ResetColor();
        }

        if (scripts.Count > 5)
        {
            System.Console.ForegroundColor = ConsoleColor.DarkGray;
            System.Console.WriteLine($"-- ... and {scripts.Count - 5} more scripts.");
            System.Console.ResetColor();
        }
    }

    static RecoveryOptions? ParseArgs(string[] args)
    {
        if (args.Length < 6) return null;

        var options = new RecoveryOptions();
        string server = "", database = "", table = "";
        bool trustedConnection = true;
        string? user = null, password = null;

        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i].ToLower())
            {
                case "--server" or "-s":
                    server = args[++i];
                    break;
                case "--database" or "-d":
                    database = args[++i];
                    break;
                case "--table" or "-t":
                    table = args[++i];
                    break;
                case "--from":
                    options.FromTime = DateTime.Parse(args[++i]);
                    break;
                case "--to":
                    options.ToTime = DateTime.Parse(args[++i]);
                    break;
                case "--backup" or "-b":
                    options.BackupFilePath = args[++i];
                    break;
                case "--logbackup":
                    options.LogBackupFilePath = args[++i];
                    break;
                case "--operation" or "-o":
                    var opStr = args[++i];
                    options.OperationFilter = opStr.Split(',')
                        .Select(o => Enum.Parse<LogOperation>(o.Trim(), ignoreCase: true))
                        .ToArray();
                    break;
                case "--max":
                    options.MaxRecords = int.Parse(args[++i]);
                    break;
                case "--user" or "-u":
                    user = args[++i];
                    trustedConnection = false;
                    break;
                case "--password" or "-p":
                    password = args[++i];
                    trustedConnection = false;
                    break;
            }
        }

        if (string.IsNullOrEmpty(server) || string.IsNullOrEmpty(database) ||
            string.IsNullOrEmpty(table))
            return null;

        var connBuilder = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder
        {
            DataSource = server,
            InitialCatalog = database,
            Encrypt = true,
            TrustServerCertificate = false
        };

        if (trustedConnection)
        {
            connBuilder.IntegratedSecurity = true;
        }
        else
        {
            connBuilder.UserID = user;
            connBuilder.Password = password;
        }

        options.ConnectionString = connBuilder.ConnectionString;
        options.DatabaseName = database;
        options.TableName = table;

        return options;
    }

    static void PrintUsage()
    {
        System.Console.WriteLine("Usage:");
        System.Console.WriteLine("  SqlRowRecover --server <host> --database <db> --table <schema.table> [options]");
        System.Console.WriteLine();
        System.Console.WriteLine("Options:");
        System.Console.WriteLine("  --server, -s     SQL Server hostname (required)");
        System.Console.WriteLine("  --database, -d   Database name (required)");
        System.Console.WriteLine("  --table, -t      Schema.Table name, e.g. dbo.Customers (required)");
        System.Console.WriteLine("  --from           Start time filter (e.g. '2024-03-01 10:00')");
        System.Console.WriteLine("  --to             End time filter");
        System.Console.WriteLine("  --backup, -b     Read from .bak file instead of live log");
        System.Console.WriteLine("  --logbackup      Transaction log backup file (.trn)");
        System.Console.WriteLine("  --operation, -o  Filter by operation: Delete,Insert,ModifyRow");
        System.Console.WriteLine("  --max            Max log records to scan (default: 100000)");
        System.Console.WriteLine("  --user, -u       SQL authentication user");
        System.Console.WriteLine("  --password, -p   SQL authentication password");
        System.Console.WriteLine();
        System.Console.WriteLine("Examples:");
        System.Console.WriteLine("  SqlRowRecover -s localhost -d AdventureWorks -t dbo.Customers");
        System.Console.WriteLine("  SqlRowRecover -s localhost -d MyDB -t dbo.Orders --from '2024-03-01' -o Delete");
        System.Console.WriteLine("  SqlRowRecover -s localhost -d MyDB -t dbo.Products -b C:\\Backups\\MyDB.bak");
    }
}
