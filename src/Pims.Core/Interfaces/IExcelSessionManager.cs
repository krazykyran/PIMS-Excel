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
    bool HasManagedSessions { get; }
}
