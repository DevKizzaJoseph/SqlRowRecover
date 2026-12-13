using System;
using System.ComponentModel.Design;
using System.Data.SqlClient;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using SqlRowRecover.Extension.UI;
using Task = System.Threading.Tasks.Task;

namespace SqlRowRecover.Extension.Commands
{
    /// <summary>
    /// Command handler for the "Recover Rows from Transaction Log" menu items.
    /// </summary>
    internal sealed class RecoverRowsCommand
    {
        public const int CommandIdRecoverRows = 0x0100;
        public const int CommandIdRecoverFromBackup = 0x0200;

        public static readonly Guid CommandSet =
            new Guid("D4E5F6A7-B890-1234-CDEF-456789012345");

        private readonly AsyncPackage _package;

        private RecoverRowsCommand(AsyncPackage package, OleMenuCommandService commandService)
        {
            _package = package ?? throw new ArgumentNullException(nameof(package));
            commandService = commandService ?? throw new ArgumentNullException(nameof(commandService));

            // Register "Recover Rows from Transaction Log" command
            var recoverCmdId = new CommandID(CommandSet, CommandIdRecoverRows);
            var recoverMenuItem = new MenuCommand(ExecuteRecoverRows, recoverCmdId);
            commandService.AddCommand(recoverMenuItem);

            // Register "Recover from Backup" command
            var backupCmdId = new CommandID(CommandSet, CommandIdRecoverFromBackup);
            var backupMenuItem = new MenuCommand(ExecuteRecoverFromBackup, backupCmdId);
            commandService.AddCommand(backupMenuItem);
        }

        public static RecoverRowsCommand? Instance { get; private set; }

        private IServiceProvider ServiceProvider => _package;

        public static async Task InitializeAsync(AsyncPackage package)
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync(package.DisposalToken);

            var commandService = await package.GetServiceAsync(typeof(IMenuCommandService))
                as OleMenuCommandService;

            Instance = new RecoverRowsCommand(package, commandService!);
        }

        /// <summary>
        /// Opens the recovery dialog for live transaction log scanning.
        /// </summary>
        private void ExecuteRecoverRows(object sender, EventArgs e)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            OpenRecoveryDialog(isBackupMode: false);
        }

        /// <summary>
        /// Opens the recovery dialog for backup file scanning.
        /// </summary>
        private void ExecuteRecoverFromBackup(object sender, EventArgs e)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            OpenRecoveryDialog(isBackupMode: true);
        }

        private void OpenRecoveryDialog(bool isBackupMode)
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            // Try to get the active connection from SSMS
            string? connectionString = TryGetActiveConnection();

            var dialog = new RecoveryDialog(connectionString, isBackupMode);
            dialog.ShowDialog();
        }

        /// <summary>
        /// Attempts to extract the active SQL Server connection from the SSMS Object Explorer.
        /// </summary>
        private string? TryGetActiveConnection()
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            try
            {
                // Try to get connection info from SSMS Object Explorer
                var objectExplorer = ServiceProvider.GetService(
                    typeof(IObjectExplorerService)) as IObjectExplorerService;

                if (objectExplorer != null)
                {
                    // Get the selected node
                    objectExplorer.GetSelectedNodes(out int nodeCount, out INodeInformation[] nodes);
                    if (nodeCount > 0 && nodes[0] != null)
                    {
                        var node = nodes[0];
                        var connection = node.Connection;
                        if (connection != null)
                        {
                            var builder = new SqlConnectionStringBuilder
                            {
                                DataSource = connection.ServerName,
                                IntegratedSecurity = connection.AuthenticationType == 0,
                            };

                            if (!builder.IntegratedSecurity)
                            {
                                builder.UserID = connection.UserName;
                                // Password may not be available; dialog will prompt
                            }

                            // Try to get the database from the node context
                            string? dbName = ExtractDatabaseFromNode(node);
                            if (!string.IsNullOrEmpty(dbName))
                            {
                                builder.InitialCatalog = dbName;
                            }

                            return builder.ConnectionString;
                        }
                    }
                }
            }
            catch
            {
                // Silently fail - the dialog will handle manual connection input
            }

            return null;
        }

        /// <summary>
        /// Walks up the Object Explorer node tree to find the database name.
        /// </summary>
        private string? ExtractDatabaseFromNode(INodeInformation node)
        {
            var current = node;
            while (current != null)
            {
                // The UrnPath for a database node contains "Database[@Name='...']"
                string urn = current.UrnPath ?? string.Empty;
                if (urn.Contains("Database[@Name='"))
                {
                    int start = urn.IndexOf("Database[@Name='") + "Database[@Name='".Length;
                    int end = urn.IndexOf("']", start);
                    if (end > start)
                    {
                        return urn.Substring(start, end - start);
                    }
                }
                current = current.Parent;
            }
            return null;
        }
    }

    // These interfaces match the SSMS Object Explorer COM interfaces.
    // They are defined here to avoid hard dependency issues when the exact
    // assembly version differs.

    [System.Runtime.InteropServices.GuidAttribute("0E680C7E-5E0F-4B4C-AF82-7E0E6B9AE76F")]
    public interface IObjectExplorerService
    {
        void OnObjectExplorerReady();
        void GetSelectedNodes(out int nodeCount, out INodeInformation[] nodes);
    }

    public interface INodeInformation
    {
        string? Name { get; }
        string? UrnPath { get; }
        INodeInformation? Parent { get; }
        INodeConnection? Connection { get; }
    }

    public interface INodeConnection
    {
        string ServerName { get; }
        string UserName { get; }
        int AuthenticationType { get; }
    }
}
