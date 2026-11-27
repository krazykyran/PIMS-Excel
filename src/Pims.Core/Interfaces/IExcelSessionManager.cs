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
    string SummaryText);

public interface IExcelSessionManager
{
    Task<IReadOnlyList<DetectedExcelWorkbook>> DetectOpenWorkbooksAsync(CancellationToken ct = default);
    Task<ExcelSessionStatus> GetSessionStatusAsync(ConnectionProfile profile, CancellationToken ct = default);
    Task CloseManagedSessionsAsync(CancellationToken ct = default);

    /// <summary>
    /// Best-effort shutdown for app exit: closes PIMS-managed Excel sessions with a hard timeout
    /// and force-kills only those Excel processes if COM hangs (e.g. SharePoint AutoSave).
    /// Must never block the UI thread indefinitely.
    /// </summary>
    void ShutdownBestEffort(TimeSpan timeout);

    bool HasManagedSessions { get; }
}
