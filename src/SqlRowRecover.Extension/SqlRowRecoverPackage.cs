using System;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Task = System.Threading.Tasks.Task;
using SqlRowRecover.Extension.Commands;

namespace SqlRowRecover.Extension
{
    /// <summary>
    /// SQL Row Recover SSMS Extension Package.
    /// Provides point-in-time row-level recovery from SQL Server transaction logs.
    /// </summary>
    [PackageRegistration(UseManagedResourcesOnly = true, AllowsBackgroundLoading = true)]
    [Guid(PackageGuidString)]
    [ProvideMenuResource("Menus.ctmenu", 1)]
    [ProvideAutoLoad(UIContextGuids80.NoSolution, PackageAutoLoadFlags.BackgroundLoad)]
    [ProvideAutoLoad(UIContextGuids80.SolutionExists, PackageAutoLoadFlags.BackgroundLoad)]
    public sealed class SqlRowRecoverPackage : AsyncPackage
    {
        public const string PackageGuidString = "C3D4E5F6-A7B8-9012-CDEF-345678901234";

        protected override async Task InitializeAsync(
            CancellationToken cancellationToken,
            IProgress<ServiceProgressData> progress)
        {
            await JoinableTaskFactory.SwitchToMainThreadAsync(cancellationToken);
            await RecoverRowsCommand.InitializeAsync(this);
        }
    }
}
