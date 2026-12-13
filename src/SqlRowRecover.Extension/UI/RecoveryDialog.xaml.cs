using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Data.SqlClient;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using SqlRowRecover.Core;
using SqlRowRecover.Core.LogParsing;
using SqlRowRecover.Core.Models;
using SqlRowRecover.Core.Recovery;

namespace SqlRowRecover.Extension.UI
{
    /// <summary>
    /// Code-behind for the Recovery Dialog window.
    /// </summary>
    public partial class RecoveryDialog : Window
    {
        private readonly bool _isBackupMode;
        private string? _connectionString;
        private RecoveryResult? _lastResult;

        public RecoveryDialog(string? connectionString, bool isBackupMode)
        {
            InitializeComponent();
            _isBackupMode = isBackupMode;
            _connectionString = connectionString;

            if (isBackupMode)
            {
                lblBackupFile.Visibility = Visibility.Visible;
                pnlBackupFile.Visibility = Visibility.Visible;
                Title = "SQL Row Recover - Recover from Backup File";
            }

            // Pre-fill connection if available from SSMS
            if (!string.IsNullOrEmpty(connectionString))
            {
                try
                {
                    var builder = new SqlConnectionStringBuilder(connectionString);
                    txtServer.Text = builder.DataSource;

                    if (builder.IntegratedSecurity)
                    {
                        cmbAuth.SelectedIndex = 0; // Windows
                    }
                    else
                    {
                        cmbAuth.SelectedIndex = 1; // SQL Server
                        txtUser.Text = builder.UserID;
                    }
                }
                catch { /* ignore parse errors */ }
            }
        }

        #region Connection Handling

        private void CmbAuth_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (lblUser == null) return; // Designer mode

            bool isSqlAuth = cmbAuth.SelectedIndex == 1;
            lblUser.Visibility = isSqlAuth ? Visibility.Visible : Visibility.Collapsed;
            txtUser.Visibility = isSqlAuth ? Visibility.Visible : Visibility.Collapsed;
            lblPass.Visibility = isSqlAuth ? Visibility.Visible : Visibility.Collapsed;
            txtPass.Visibility = isSqlAuth ? Visibility.Visible : Visibility.Collapsed;
        }

        private async void BtnConnect_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(txtServer.Text))
            {
                MessageBox.Show("Please enter a server name.", "SQL Row Recover",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            SetBusy(true, "Connecting...");

            try
            {
                _connectionString = BuildConnectionString();

                // Test the connection
                using (var conn = new SqlConnection(_connectionString))
                {
                    await conn.OpenAsync();
                }

                // Load databases
                await LoadDatabasesAsync();

                SetStatus($"Connected to {txtServer.Text}");
                cmbDatabase.IsEnabled = true;
                btnScan.IsEnabled = true;
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Connection failed:\n{ex.Message}", "SQL Row Recover",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                SetStatus("Connection failed");
            }
            finally
            {
                SetBusy(false);
            }
        }

        private string BuildConnectionString()
        {
            var builder = new SqlConnectionStringBuilder
            {
                DataSource = txtServer.Text.Trim(),
                Encrypt = true,
                TrustServerCertificate = chkTrustServerCertificate.IsChecked == true,
                ConnectTimeout = 10
            };

            if (cmbAuth.SelectedIndex == 0)
            {
                builder.IntegratedSecurity = true;
            }
            else
            {
                builder.IntegratedSecurity = false;
                builder.UserID = txtUser.Text.Trim();
                builder.Password = txtPass.Password;
            }

            return builder.ConnectionString;
        }

        private async Task LoadDatabasesAsync()
        {
            List<string> databases = [];

            using (var conn = new SqlConnection(_connectionString))
            {
                await conn.OpenAsync();
                using (var cmd = new SqlCommand(
                    "SELECT name FROM sys.databases WHERE state_desc = 'ONLINE' ORDER BY name", conn))
                using (var reader = await cmd.ExecuteReaderAsync())
                {
                    while (await reader.ReadAsync())
                    {
                        databases.Add(reader.GetString(0));
                    }
                }
            }

            cmbDatabase.ItemsSource = databases;

            // If we had a database from SSMS context, select it
            if (!string.IsNullOrEmpty(_connectionString))
            {
                try
                {
                    var builder = new SqlConnectionStringBuilder(_connectionString);
                    if (!string.IsNullOrEmpty(builder.InitialCatalog))
                    {
                        cmbDatabase.SelectedItem = builder.InitialCatalog;
                    }
                }
                catch { }
            }
        }

        private async void CmbDatabase_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (cmbDatabase.SelectedItem == null) return;

            SetBusy(true, "Loading tables...");

            try
            {
                string dbName = cmbDatabase.SelectedItem.ToString()!;

                // Update connection string with selected database
                var builder = new SqlConnectionStringBuilder(_connectionString);
                builder.InitialCatalog = dbName;
                _connectionString = builder.ConnectionString;

                // Load tables
                List<string> tables = [];
                using (var conn = new SqlConnection(_connectionString))
                {
                    await conn.OpenAsync();
                    using (var cmd = new SqlCommand(@"
                        SELECT SCHEMA_NAME(schema_id) + '.' + name
                        FROM sys.tables
                        WHERE is_ms_shipped = 0
                        ORDER BY SCHEMA_NAME(schema_id), name", conn))
                    using (var reader = await cmd.ExecuteReaderAsync())
                    {
                        while (await reader.ReadAsync())
                        {
                            tables.Add(reader.GetString(0));
                        }
                    }
                }

                cmbTable.ItemsSource = tables;
                cmbTable.IsEnabled = true;

                SetStatus($"Loaded {tables.Count} tables from {dbName}");
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Failed to load tables:\n{ex.Message}", "SQL Row Recover",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                SetStatus("Error loading tables");
            }
            finally
            {
                SetBusy(false);
            }
        }

        #endregion

        #region Recovery

        private async void BtnScan_Click(object sender, RoutedEventArgs e)
        {
            if (cmbTable.SelectedItem == null)
            {
                MessageBox.Show("Please select a table to recover rows from.",
                    "SQL Row Recover", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (_isBackupMode && string.IsNullOrWhiteSpace(txtBackupPath.Text))
            {
                MessageBox.Show("Please specify a backup file path.",
                    "SQL Row Recover", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            SetBusy(true, "Scanning transaction log...");
            btnScan.IsEnabled = false;

            try
            {
                string tableName = cmbTable.SelectedItem.ToString()!;

                var options = new RecoveryOptions
                {
                    ConnectionString = _connectionString!,
                    DatabaseName = cmbDatabase.SelectedItem.ToString()!,
                    TableName = tableName,
                    BackupFilePath = _isBackupMode ? txtBackupPath.Text.Trim() : null,
                    MaxRecords = 10000
                };

                // Parse date filters
                if (!string.IsNullOrWhiteSpace(txtFromDate.Text))
                {
                    if (DateTime.TryParse(txtFromDate.Text, out DateTime from))
                        options.FromTime = from;
                    else
                    {
                        MessageBox.Show("Invalid 'From' date format. Use yyyy-MM-dd HH:mm:ss",
                            "SQL Row Recover", MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }
                }

                if (!string.IsNullOrWhiteSpace(txtToDate.Text))
                {
                    if (DateTime.TryParse(txtToDate.Text, out DateTime to))
                        options.ToTime = to;
                    else
                    {
                        MessageBox.Show("Invalid 'To' date format. Use yyyy-MM-dd HH:mm:ss",
                            "SQL Row Recover", MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }
                }

                // Build operation filter
                List<LogOperation> opFilter = [];
                if (chkInserts.IsChecked == true) opFilter.Add(LogOperation.Insert);
                if (chkDeletes.IsChecked == true) opFilter.Add(LogOperation.Delete);
                if (chkUpdates.IsChecked == true)
                {
                    opFilter.Add(LogOperation.ModifyRow);
                    opFilter.Add(LogOperation.ModifyColumns);
                }
                options.OperationFilter = opFilter.ToArray();

                // Run the recovery engine
                var engine = new RecoveryEngine(_connectionString!);
                _lastResult = await Task.Run(() => engine.RecoverAsync(options)).ConfigureAwait(true);

                // Display results
                DisplayResults(_lastResult);

                int parseErrors = _lastResult.Rows
                    .Count(r => r.BeforeValues.ContainsKey("_ParseError"));
                SetStatus($"Scan complete: {_lastResult.Rows.Count} rows recovered, " +
                          $"{parseErrors} parse errors");
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Recovery scan failed:\n{ex.Message}\n\n{ex.InnerException?.Message}",
                    "SQL Row Recover", MessageBoxButton.OK, MessageBoxImage.Error);
                SetStatus("Scan failed");
            }
            finally
            {
                btnScan.IsEnabled = true;
                SetBusy(false);
            }
        }

        private void DisplayResults(RecoveryResult result)
        {
            var displayRows = result.Rows.Select(r => new RecoveryRowDisplay
            {
                LSN = r.Lsn,
                Operation = r.Operation.ToString(),
                Timestamp = r.Timestamp,
                ValuesPreview = FormatValuesPreview(r),
                Row = r
            }).ToList();

            dgResults.ItemsSource = displayRows;
            txtResultCount.Text = $"{displayRows.Count} rows recovered";
            btnGenerateUndo.IsEnabled = displayRows.Count > 0;
        }

        private string FormatValuesPreview(RecoveredRow row)
        {
            var values = row.AfterValues.Count > 0 ? row.AfterValues : row.BeforeValues;
            if (values.Count == 0) return "(no data parsed)";

            var parts = values.Take(5).Select(kv => $"{kv.Key}={kv.Value ?? "NULL"}");
            string preview = string.Join(", ", parts);
            if (values.Count > 5) preview += $" ... (+{values.Count - 5} more)";
            return preview;
        }

        #endregion

        #region Undo Scripts

        private void BtnGenerateUndo_Click(object sender, RoutedEventArgs e)
        {
            if (_lastResult == null || _lastResult.Rows.Count == 0) return;

            try
            {
                var selectedRows = dgResults.SelectedItems
                    .OfType<RecoveryRowDisplay>()
                    .Select(displayRow => displayRow.Row)
                    .OfType<RecoveredRow>()
                    .ToList();
                var rowsToGenerate = selectedRows.Count > 0
                    ? selectedRows
                    : _lastResult.Rows;
                var scripts = rowsToGenerate
                    .Select(row => UndoScriptGenerator.GenerateUndo(
                        row, _lastResult.TableName, _lastResult.Columns))
                    .Where(script => script is not null)
                    .Cast<string>()
                    .ToList();

                txtUndoScripts.Text = string.Join(
                    Environment.NewLine + Environment.NewLine, scripts);
                btnCopyScripts.IsEnabled = scripts.Count > 0;
                btnOpenInQuery.IsEnabled = scripts.Count > 0;

                if (scripts.Count == 0)
                {
                    SetStatus(selectedRows.Count > 0
                        ? "No undo scripts could be generated for the selected rows"
                        : "No undo scripts could be generated for the results");
                    return;
                }

                string scope = selectedRows.Count > 0
                    ? $"{selectedRows.Count} selected row(s)"
                    : "all recovered rows";
                SetStatus($"Generated {scripts.Count} undo script(s) for {scope}");
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Failed to generate undo scripts:\n{ex.Message}",
                    "SQL Row Recover", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void BtnCopyScripts_Click(object sender, RoutedEventArgs e)
        {
            if (!string.IsNullOrEmpty(txtUndoScripts.Text))
            {
                Clipboard.SetText(txtUndoScripts.Text);
                SetStatus("Undo scripts copied to clipboard");
            }
        }

        private void BtnOpenInQuery_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrEmpty(txtUndoScripts.Text)) return;

            try
            {
                // Open a new query window in SSMS with the undo scripts
                // This uses the EnvDTE automation to create a new document
                var dte = Microsoft.VisualStudio.Shell.Package.GetGlobalService(
                    typeof(EnvDTE.DTE)) as EnvDTE.DTE;

                if (dte != null)
                {
                    // Create a temp SQL file with the scripts
                    string tempFile = System.IO.Path.Combine(
                        System.IO.Path.GetTempPath(),
                        $"SqlRowRecover_Undo_{DateTime.Now:yyyyMMdd_HHmmss}.sql");

                    string header = string.Join(Environment.NewLine, new[]
                    {
                        "-- SQL Row Recover - Undo Scripts",
                        $"-- Generated: {DateTime.Now:yyyy-MM-dd HH:mm:ss}",
                        $"-- Database: {cmbDatabase.SelectedItem}",
                        $"-- Table: {cmbTable.SelectedItem}",
                        "-- WARNING: Review each statement carefully before executing!",
                        string.Empty,
                        $"USE {SqlIdentifier.Quote(cmbDatabase.SelectedItem.ToString()!)};",
                        "GO",
                        string.Empty
                    });

                    string sql = header + txtUndoScripts.Text;
                    sql = sql.Replace("\r\n", "\n")
                        .Replace('\r', '\n')
                        .Replace("\n", Environment.NewLine);
                    System.IO.File.WriteAllText(tempFile, sql);
                    dte.ItemOperations.OpenFile(tempFile);

                    SetStatus("Undo scripts opened in new query window");
                }
                else
                {
                    // Fallback: copy to clipboard
                    Clipboard.SetText(txtUndoScripts.Text);
                    SetStatus("Could not open query window. Scripts copied to clipboard instead.");
                }
            }
            catch (Exception ex)
            {
                // Fallback: copy to clipboard
                Clipboard.SetText(txtUndoScripts.Text);
                SetStatus($"Scripts copied to clipboard (query window error: {ex.Message})");
            }
        }

        #endregion

        #region Backup File Browse

        private void BtnBrowseBackup_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog
            {
                Title = "Select SQL Server Backup File",
                Filter = "Backup Files (*.bak)|*.bak|All Files (*.*)|*.*",
                CheckFileExists = true
            };

            if (dlg.ShowDialog() == true)
            {
                txtBackupPath.Text = dlg.FileName;
            }
        }

        #endregion

        #region UI Helpers

        private void SetBusy(bool busy, string? message = null)
        {
            progressBar.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
            if (message != null) txtStatus.Text = message;
            btnConnect.IsEnabled = !busy;
        }

        private void SetStatus(string message)
        {
            txtStatus.Text = message;
        }

        #endregion
    }

    /// <summary>
    /// Display model for the results DataGrid.
    /// </summary>
    public class RecoveryRowDisplay
    {
        public string LSN { get; set; } = "";
        public string Operation { get; set; } = "";
        public DateTime? Timestamp { get; set; }
        public string ValuesPreview { get; set; } = "";
        public RecoveredRow? Row { get; set; }
    }
}
