using Pims.Core.Models;

namespace Pims.Core.Interfaces;

public sealed record DetectedExcelWorkbook(
    string Name,
    string FullName,
    bool IsReadOnly,
    bool IsSharePointUrl,
    bool IsManagedByPims)
{
    public string DisplayLabel => IsSharePointUrl
        ? $"{Name}  (SharePoint)"
        : $"{Name}  (Local)";
}

public sealed record ExcelSessionStatus(
    bool IsConnected,
    bool IsManagedByPims,
    bool IsAttachedToUserExcel,
    string SummaryText,
    string? WorkbookName = null,
    string? WorkbookPath = null,
    bool? IsReadOnly = null);

public interface IExcelSessionManager
{
    Task<IReadOnlyList<DetectedExcelWorkbook>> DetectOpenWorkbooksAsync(CancellationToken ct = default);
    Task<ExcelSessionStatus> GetSessionStatusAsync(ConnectionProfile profile, CancellationToken ct = default);

    /// <summary>
    /// When true, PIMS will not treat an open Excel workbook as Connected until the user clicks Connect again.
    /// Excel itself may still be running with the workbook open.
    /// </summary>
    bool UserDetached { get; }

    /// <summary>Clear the detached flag so an open workbook (or a new launch) can be used again.</summary>
    void ClearUserDetached();

    /// <summary>
    /// Detach from Excel without quitting it: drop managed session tracking and set <see cref="UserDetached"/>.
    /// </summary>
    Task DetachLeavingExcelRunningAsync(CancellationToken ct = default);

    /// <summary>
    /// Explicitly close PIMS-managed Excel sessions (Quit). Does not close workbooks the user opened themselves.
    /// </summary>
    Task CloseManagedSessionsAsync(CancellationToken ct = default);

    /// <summary>
    /// App-exit cleanup: release COM / forget managed sessions only. Never Quit or kill Excel.
    /// </summary>
    void ShutdownBestEffort(TimeSpan timeout);

    bool HasManagedSessions { get; }
}
