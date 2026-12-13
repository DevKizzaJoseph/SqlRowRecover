# SQL Row Recover

SQL Row Recover is an SSMS 22 extension and .NET recovery engine for inspecting SQL Server transaction-log records. It can help identify logged INSERT, DELETE, and UPDATE activity, view recovered row values, and generate undo T-SQL for review.

> **Important:** This is a proof-of-concept recovery tool. SQL Server transaction-log internals and recovery results vary by SQL Server version, recovery model, and log retention. It cannot guarantee that every row or operation can be reconstructed. Always test against a copy, keep a current backup, and review generated SQL before running it.

## Install in SSMS (quick install)

You do **not** need to clone or download the source code to install a published release.

1. Download the [latest SQL Row Recover VSIX](https://github.com/DevKizzaJoseph/SqlRowRecover/releases/latest/download/SqlRowRecover.Extension.vsix). If that link is not available yet, open the [releases page](https://github.com/DevKizzaJoseph/SqlRowRecover/releases) and download `SqlRowRecover.Extension.vsix` from a release.
2. Close SQL Server Management Studio.
3. Open the downloaded `.vsix` file and follow the installer prompts. Select **Microsoft SQL Server Management Studio 22** if asked.
4. Restart SSMS. Find **Tools > SQL Row Recover**, then choose **Recover Rows from Transaction Log...** or **Recover Rows from Backup File...**.

### Update an existing installation

1. Download the latest VSIX from the link above and close SSMS.
2. Open the VSIX. If the installer updates the installed extension, complete the prompts. If it reports that the extension is already installed and will not update it, uninstall the existing version using the command below, then open the VSIX again to install the new version.
3. Restart SSMS after installation.

If the uninstall command reports that the extension is not installed, continue with the VSIX installation; there is no installed copy to remove. Make sure to install the VSIX from the latest release, not an older file left in your Downloads folder.

The extension targets 64-bit SSMS 22 and .NET Framework 4.7.2 or later. To uninstall it, close SSMS and run this command from Command Prompt:

```cmd
"C:\Program Files\Microsoft SQL Server Management Studio 22\Release\Common7\IDE\VSIXInstaller.exe" /uninstall:SqlRowRecover.c3d4e5f6-a7b8-9012-cdef-345678901234
```

If SSMS is installed in a different location, run `VSIXInstaller.exe` from that installation's `Common7\IDE` folder with the same `/uninstall:` argument.

## What it does

- Scans transaction-log records for a selected table, either from the live database or using a backup-file workflow.
- Filters results by time range and operation.
- Displays recovered values and generates candidate T-SQL scripts to undo changes.
- Adapts the recovery dialog controls and colors to the active SSMS/Visual Studio theme.
- Includes a command-line proof of concept for running the recovery engine outside SSMS.

Transaction-log records may already have been truncated or overwritten. The live scan requires an account with sufficient SQL Server permissions to read the transaction log (typically `sysadmin`). Use a dedicated account with the minimum permissions allowed by your environment and follow your organization's data recovery procedures. SQL connections use encryption and validate the SQL Server certificate by default. For a trusted local/development server using a self-signed certificate, you can explicitly select **Trust server certificate** in the connection dialog; this disables server identity validation and is not recommended for production.

## Command-line proof of concept

The Console project currently targets .NET 11. Build it from a Windows development environment with the .NET 11 SDK:

```powershell
dotnet build src\SqlRowRecover.Console\SqlRowRecover.Console.csproj
```

Example live scan using Windows integrated authentication:

```powershell
dotnet run --project src\SqlRowRecover.Console -- --server localhost --database AdventureWorks --table dbo.Customers
```

You can optionally add `--from "2026-01-01 10:00"`, `--to "2026-01-01 11:00"`, `--operation Delete,Insert`, or `--max 10000`. To read from a backup, use `--backup "C:\Backups\AdventureWorks.bak"`. Run the console app without valid arguments to see its complete usage text.

## Build from source

Building the SSMS extension requires Windows, the .NET SDK, SSMS 22 installed in its default location, and the VSSDK Build Tools package. Build the VSIX with:

```powershell
dotnet build src\SqlRowRecover.Extension\SqlRowRecover.Extension.csproj
```

The package is written to:

```text
src\SqlRowRecover.Extension\bin\Debug\net472\SqlRowRecover.Extension.vsix
```

## Safety

- Prefer testing on a restored copy of the database or on backup media.
- Generated undo scripts are suggestions, not a substitute for validating the affected rows and transaction context. Inspect every statement and take a backup before executing it.
- Protect transaction-log and backup files; they may contain sensitive data.
- The extension runs with the connected user's SQL Server permissions; it is not an authorization boundary and cannot prevent a sufficiently privileged user from misusing recovery access. Distribute VSIX packages only through trusted channels and review source/release provenance.
- Connections encrypt traffic and validate server certificates by default. The connection dialog offers an explicit certificate-trust override for trusted local/development servers only; never use it for production connections.

## Contributing

Issues and pull requests are welcome in this repository. Please include the SQL Server/SSMS version and a minimal, redacted description of the behavior when reporting a problem. Never include credentials, production data, or unredacted transaction logs.
