using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Runtime.Versioning;
using Pims.Core.Interfaces;
using Pims.Core.Models;
using Pims.Core.Services;

namespace Pims.Data.Providers;

/// <summary>
/// Connects to SharePoint-hosted (or local) Excel workbooks through Microsoft 365 Desktop Excel COM automation,
/// requiring zero Entra ID App Registration / Client ID while preserving live SharePoint co-authoring (AutoSave).
///
/// Session strategy:
/// 1. Checks all running Desktop Excel instances first; if the workbook is already open, attaches to that session.
/// 2. Otherwise starts a dedicated background Excel session, opens the saved SharePoint link, and runs minimized.
/// 3. Cleanly saves and closes only PIMS-managed background sessions when PIMS exits.
/// </summary>
public sealed class DesktopExcelComProvider : IRemoteDataProvider, IExcelSessionManager, IDisposable
{
    private const int ChunkSize = 200;
    private const int XlMinimized = -4140;
    private const int SwShowMinNoActive = 7;
    private const int RpcECallRejected = unchecked((int)0x80010001);
    private const int RpcEServerCallRetryLater = unchecked((int)0x8001010A);

    private readonly ILocalCacheRepository _cache;
    private readonly StaDispatcher _sta = new();
    private readonly Dictionary<string, ManagedExcelSession> _managedSessions = new(StringComparer.OrdinalIgnoreCase);
    private volatile bool _userDetached;
    private bool _disposed;

    public DesktopExcelComProvider(ILocalCacheRepository cache)
    {
        _cache = cache;
    }

    public RemoteProviderType ProviderType => RemoteProviderType.SharePointExcel;

    public bool HasManagedSessions
    {
        get
        {
            lock (_managedSessions)
            {
                return _managedSessions.Count > 0;
            }
        }
    }

    public bool UserDetached => _userDetached;

    public void ClearUserDetached() => _userDetached = false;

    public async Task<IReadOnlyList<DetectedExcelWorkbook>> DetectOpenWorkbooksAsync(CancellationToken ct = default)
    {
        EnsureWindows();
        return await _sta.InvokeAsync(() =>
        {
            PruneDeadManagedSessions();
            var managedHwnds = GetManagedHwnds();
            var list = new List<DetectedExcelWorkbook>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var app in EnumerateRunningExcelApps())
            {
                var hwnd = TryGetHwnd(app);
                foreach (var wb in EnumerateWorkbooks(app))
                {
                    var name = SafeGetString(() => (string)wb.Name);
                    var fullName = SafeGetString(() => (string)wb.FullName);
                    if (string.IsNullOrWhiteSpace(name))
                    {
                        continue;
                    }

                    var key = $"{hwnd}|{SharePointWorkbookMatcher.NormalizeLocation(fullName)}";
                    if (!seen.Add(key))
                    {
                        continue;
                    }

                    var isReadOnly = SafeGetBool(() => (bool)wb.ReadOnly);
                    list.Add(new DetectedExcelWorkbook(
                        Name: name,
                        FullName: string.IsNullOrWhiteSpace(fullName) ? name : fullName,
                        IsReadOnly: isReadOnly,
                        IsSharePointUrl: SharePointWorkbookMatcher.IsHttpUrl(fullName),
                        IsManagedByPims: hwnd != 0 && managedHwnds.Contains(hwnd)));
                }
            }

            return (IReadOnlyList<DetectedExcelWorkbook>)list
                .OrderByDescending(x => x.IsSharePointUrl)
                .ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }, ct);
    }

    public async Task<ExcelSessionStatus> GetSessionStatusAsync(ConnectionProfile profile, CancellationToken ct = default)
    {
        EnsureWindows();
        return await _sta.InvokeAsync(() =>
        {
            PruneDeadManagedSessions();

            var managed = TryFindManagedSession(profile);
            if (managed is not null)
            {
                var managedReadOnly = SafeGetBool(() => (bool)managed.Workbook.ReadOnly);
                var managedSummary = _userDetached
                    ? $"Excel still running with '{managed.WorkbookName}', but PIMS is detached — click Connect to attach again."
                    : $"Background Excel session running{(profile.RunExcelMinimized ? " (minimized)" : string.Empty)}: {managed.WorkbookName}";
                return new ExcelSessionStatus(
                    IsConnected: true,
                    IsManagedByPims: true,
                    IsAttachedToUserExcel: false,
                    SummaryText: managedSummary,
                    WorkbookName: managed.WorkbookName,
                    WorkbookPath: managed.WorkbookFullName,
                    IsReadOnly: managedReadOnly);
            }

            var existing = TryFindOpenWorkbook(profile);
            if (existing is not null)
            {
                var attachedReadOnly = SafeGetBool(() => (bool)existing.Value.Workbook.ReadOnly);
                var attachedSummary = _userDetached
                    ? $"Workbook '{existing.Value.Name}' is open in Excel, but PIMS is detached — click Connect to attach again."
                    : $"Attached to your open Excel window: {existing.Value.Name}";
                return new ExcelSessionStatus(
                    IsConnected: true,
                    IsManagedByPims: false,
                    IsAttachedToUserExcel: true,
                    SummaryText: attachedSummary,
                    WorkbookName: existing.Value.Name,
                    WorkbookPath: existing.Value.FullName,
                    IsReadOnly: attachedReadOnly);
            }

            var configuredPath = FirstNonEmpty(profile.WorkbookDisplayName, profile.ResolvedWorkbookUrl, profile.SharePointLinkUrl);
            return new ExcelSessionStatus(
                IsConnected: false,
                IsManagedByPims: false,
                IsAttachedToUserExcel: false,
                SummaryText: string.IsNullOrWhiteSpace(profile.SharePointLinkUrl) && string.IsNullOrWhiteSpace(profile.ResolvedWorkbookUrl)
                    ? "Not configured — paste a SharePoint link or detect an open Excel workbook."
                    : "Not open in Excel yet — will attach if opened or launch a minimized background session on sync.",
                WorkbookName: string.IsNullOrWhiteSpace(profile.WorkbookDisplayName) ? null : profile.WorkbookDisplayName,
                WorkbookPath: configuredPath);
        }, ct);
    }

    public async Task DetachLeavingExcelRunningAsync(CancellationToken ct = default)
    {
        _userDetached = true;

        if (!OperatingSystem.IsWindows() || _disposed)
        {
            return;
        }

        await _sta.InvokeAsync(() =>
        {
            DetachAllManagedSessionsCore();
            return true;
        }, ct);
    }

    public async Task CloseManagedSessionsAsync(CancellationToken ct = default)
    {
        if (!OperatingSystem.IsWindows() || _disposed)
        {
            return;
        }

        _userDetached = true;
        await _sta.InvokeAsync(() =>
        {
            CloseAllManagedSessionsCore(forceQuitWithoutSave: false);
            return true;
        }, ct);
    }

    public void ShutdownBestEffort(TimeSpan timeout)
    {
        if (!OperatingSystem.IsWindows() || _disposed)
        {
            return;
        }

        // Leave Excel running on app exit — only drop our COM tracking so SharePoint AutoSave
        // and the user's workbook stay intact (no Quit / no process kill).
        try
        {
            var detachTask = _sta.InvokeAsync(() =>
            {
                DetachAllManagedSessionsCore();
                return true;
            });

            _ = detachTask.Wait(timeout);
        }
        catch
        {
            // Ignore shutdown detach errors — Excel is intentionally left running.
        }
        finally
        {
            _disposed = true;
            try { _sta.Dispose(); } catch { }
        }
    }

    public async Task<ConnectionTestResult> TestConnectionAsync(ConnectionProfile profile, CancellationToken ct = default)
    {
        try
        {
            var items = await ReadAllItemsAsync(profile, ct);
            var lookups = await ReadLookupsAsync(profile, ct);
            var lookupCount = lookups.Values.Sum(v => v.Count);
            var status = await GetSessionStatusAsync(profile, ct);

            return new ConnectionTestResult
            {
                Succeeded = true,
                DetectedRowCount = items.Count,
                DetectedLookupCount = lookupCount,
                Message = $"Connected via Desktop Excel ({status.SummaryText}): {items.Count} SCADA rows (A-M) and {lookupCount} DropDown options."
            };
        }
        catch (Exception ex)
        {
            return new ConnectionTestResult
            {
                Succeeded = false,
                Message = $"Desktop Excel connection failed: {ex.Message}"
            };
        }
    }

    public async Task<IReadOnlyList<NcrItem>> ReadAllItemsAsync(ConnectionProfile profile, CancellationToken ct = default)
    {
        EnsureWindows();
        var (items, resolvedUrl, displayName) = await _sta.InvokeAsync(() =>
        {
            var handle = AcquireWorkbook(profile, ct);
            try
            {
                var sheetName = string.IsNullOrWhiteSpace(profile.WorksheetName) ? "SCADA" : profile.WorksheetName.Trim();
                var sheet = GetWorksheet(handle.Workbook, sheetName);
                var startRow = Math.Max(1, profile.HeaderRow) + 1;
                var collected = new List<NcrItem>();

                var currentStart = startRow;
                while (true)
                {
                    ct.ThrowIfCancellationRequested();
                    var currentEnd = currentStart + ChunkSize - 1;
                    var value2 = WithComRetry(() =>
                    {
                        dynamic range = sheet.Range[$"A{currentStart}:M{currentEnd}"];
                        try
                        {
                            return (object?)range.Value2;
                        }
                        finally
                        {
                            ReleaseCom(range);
                        }
                    });

                    var (chunkItems, chunkHadData) = SharePointWorkbookMatcher.ParseScadaChunk(value2, currentStart);
                    collected.AddRange(chunkItems);

                    if (!chunkHadData)
                    {
                        break;
                    }

                    currentStart += ChunkSize;
                }

                ReleaseCom(sheet);
                return ((IReadOnlyList<NcrItem>)collected, handle.FullName, handle.Name);
            }
            finally
            {
                ReleaseHandleAfterOperation(handle, profile);
            }
        }, ct);

        await PersistResolvedMetadataIfChangedAsync(profile, resolvedUrl, displayName, ct);
        return items;
    }

    public async Task<IReadOnlyDictionary<LookupField, IReadOnlyList<string>>> ReadLookupsAsync(
        ConnectionProfile profile,
        CancellationToken ct = default)
    {
        EnsureWindows();
        var (lookups, resolvedUrl, displayName) = await _sta.InvokeAsync(() =>
        {
            var handle = AcquireWorkbook(profile, ct);
            try
            {
                var ddName = string.IsNullOrWhiteSpace(profile.DropdownWorksheetName)
                    ? "DropDown"
                    : profile.DropdownWorksheetName.Trim();
                var sheet = TryGetWorksheet(handle.Workbook, ddName);
                if (sheet is null)
                {
                    return ((IReadOnlyDictionary<LookupField, IReadOnlyList<string>>)
                        new Dictionary<LookupField, IReadOnlyList<string>>(), handle.FullName, handle.Name);
                }

                try
                {
                    var value2 = WithComRetry(() =>
                    {
                        dynamic range = sheet.Range["B1:F40"];
                        try
                        {
                            return (object?)range.Value2;
                        }
                        finally
                        {
                            ReleaseCom(range);
                        }
                    });

                    return ((IReadOnlyDictionary<LookupField, IReadOnlyList<string>>)
                        SharePointWorkbookMatcher.ParseDropDownRange(value2), handle.FullName, handle.Name);
                }
                finally
                {
                    ReleaseCom(sheet);
                }
            }
            finally
            {
                ReleaseHandleAfterOperation(handle, profile);
            }
        }, ct);

        await PersistResolvedMetadataIfChangedAsync(profile, resolvedUrl, displayName, ct);
        return lookups;
    }

    public async Task<IReadOnlyList<NcrItem>> UpsertItemsAsync(
        ConnectionProfile profile,
        IReadOnlyList<NcrItem> items,
        CancellationToken ct = default)
    {
        EnsureWindows();
        if (items.Count == 0)
        {
            return [];
        }

        var (updated, resolvedUrl, displayName) = await _sta.InvokeAsync(() =>
        {
            var handle = AcquireWorkbook(profile, ct);
            try
            {
                var isReadOnly = WithComRetry(() => (bool)handle.Workbook.ReadOnly);
                if (isReadOnly)
                {
                    throw new InvalidOperationException(
                        $"Workbook '{handle.Name}' is open Read-Only in Excel. Ensure you have Edit permission in SharePoint and close any Read-Only copy.");
                }

                var sheetName = string.IsNullOrWhiteSpace(profile.WorksheetName) ? "SCADA" : profile.WorksheetName.Trim();
                var sheet = GetWorksheet(handle.Workbook, sheetName);
                try
                {
                    var startRow = Math.Max(1, profile.HeaderRow) + 1;
                    var existingRowByItemNo = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                    var lastPopulatedRow = Math.Max(1, profile.HeaderRow);

                    // Scan A:M in chunks to map existing ItemNo -> ExcelRowNumber without touching Table243's 1M rows
                    var currentStart = startRow;
                    while (true)
                    {
                        ct.ThrowIfCancellationRequested();
                        var currentEnd = currentStart + ChunkSize - 1;
                        var value2 = WithComRetry(() =>
                        {
                            dynamic range = sheet.Range[$"A{currentStart}:M{currentEnd}"];
                            try
                            {
                                return (object?)range.Value2;
                            }
                            finally
                            {
                                ReleaseCom(range);
                            }
                        });

                        var (chunkItems, chunkHadData) = SharePointWorkbookMatcher.ParseScadaChunk(value2, currentStart);
                        foreach (var existingItem in chunkItems)
                        {
                            if (existingItem.ExcelRowNumber.HasValue)
                            {
                                existingRowByItemNo[existingItem.ItemNo] = existingItem.ExcelRowNumber.Value;
                                if (existingItem.ExcelRowNumber.Value > lastPopulatedRow)
                                {
                                    lastPopulatedRow = existingItem.ExcelRowNumber.Value;
                                }
                            }
                        }

                        if (!chunkHadData)
                        {
                            break;
                        }

                        currentStart += ChunkSize;
                    }

                    var results = new List<NcrItem>(items.Count);

                    foreach (var item in items)
                    {
                        ct.ThrowIfCancellationRequested();

                        int targetRow;
                        var isAppending = false;
                        if (existingRowByItemNo.TryGetValue(item.ItemNo, out var existingRow))
                        {
                            targetRow = existingRow;
                        }
                        else
                        {
                            lastPopulatedRow++;
                            targetRow = lastPopulatedRow;
                            existingRowByItemNo[item.ItemNo] = targetRow;
                            isAppending = true;
                        }

                        var rowValues = SharePointWorkbookMatcher.BuildRowWriteValues(item);
                        WithComRetry(() =>
                        {
                            // Write strictly columns A-M so columns N+ are never modified
                            dynamic rowRange = sheet.Range[$"A{targetRow}:M{targetRow}"];
                            try
                            {
                                rowRange.Value2 = rowValues;
                            }
                            finally
                            {
                                ReleaseCom(rowRange);
                            }

                            if (isAppending || item.Date.HasValue)
                            {
                                dynamic dateCell = sheet.Range[$"B{targetRow}"];
                                try
                                {
                                    dateCell.NumberFormat = "dd/mm/yyyy";
                                }
                                finally
                                {
                                    ReleaseCom(dateCell);
                                }
                            }

                            if (item.CompletedDate.HasValue)
                            {
                                dynamic completedCell = sheet.Range[$"L{targetRow}"];
                                try
                                {
                                    completedCell.NumberFormat = "dd/mm/yyyy";
                                }
                                finally
                                {
                                    ReleaseCom(completedCell);
                                }
                            }

                            // Columns H/I: wrap + re-commit value (formula-bar green-tick equivalent)
                            // so Excel actually remeasures multiline layout after Value2 row writes.
                            ApplyWrappedTextCellLayout(sheet, targetRow, "H", item.Details);
                            ApplyWrappedTextCellLayout(sheet, targetRow, "I", item.ChangesMade);

                            if (ContainsExcelLineBreak(item.Details) || ContainsExcelLineBreak(item.ChangesMade))
                            {
                                AutoFitRowHeight(sheet, targetRow);
                            }
                        });

                        var clone = item.Clone();
                        clone.ExcelRowNumber = targetRow;
                        clone.Signed = SignedInitialsParser.Normalize(clone.Signed);
                        clone.RemoteRowHash = NcrRowHasher.ComputeHash(clone);
                        clone.LastSyncedUtc = DateTime.UtcNow;
                        clone.IsDirty = false;
                        clone.IsNew = false;
                        results.Add(clone);
                    }

                    // Flush through Desktop Excel so SharePoint AutoSave / co-authoring uploads immediately
                    WithComRetry(() => handle.Workbook.Save());

                    return ((IReadOnlyList<NcrItem>)results, handle.FullName, handle.Name);
                }
                finally
                {
                    ReleaseCom(sheet);
                }
            }
            finally
            {
                ReleaseHandleAfterOperation(handle, profile);
            }
        }, ct);

        await PersistResolvedMetadataIfChangedAsync(profile, resolvedUrl, displayName, ct);
        return updated;
    }

    public async Task WriteLookupsAsync(
        ConnectionProfile profile,
        LookupField field,
        IReadOnlyList<string> values,
        CancellationToken ct = default)
    {
        EnsureWindows();
        var colLetter = field switch
        {
            LookupField.Type => "B",
            LookupField.Priority => "C",
            LookupField.Category => "D",
            LookupField.Responsible or LookupField.ToBeActionedBy => "E",
            LookupField.WitnessedStatus => "F",
            _ => string.Empty
        };

        if (string.IsNullOrEmpty(colLetter) || values.Count == 0)
        {
            return;
        }

        var (resolvedUrl, displayName) = await _sta.InvokeAsync(() =>
        {
            var handle = AcquireWorkbook(profile, ct);
            try
            {
                var isReadOnly = WithComRetry(() => (bool)handle.Workbook.ReadOnly);
                if (isReadOnly)
                {
                    throw new InvalidOperationException($"Workbook '{handle.Name}' is open Read-Only in Excel.");
                }

                var ddName = string.IsNullOrWhiteSpace(profile.DropdownWorksheetName)
                    ? "DropDown"
                    : profile.DropdownWorksheetName.Trim();
                var sheet = GetWorksheet(handle.Workbook, ddName);
                try
                {
                    var colValues = new object?[values.Count, 1];
                    for (var i = 0; i < values.Count; i++)
                    {
                        colValues[i, 0] = values[i];
                    }

                    WithComRetry(() =>
                    {
                        dynamic clearRange = sheet.Range[$"{colLetter}1:{colLetter}40"];
                        try
                        {
                            clearRange.ClearContents();
                        }
                        finally
                        {
                            ReleaseCom(clearRange);
                        }

                        dynamic writeRange = sheet.Range[$"{colLetter}1:{colLetter}{values.Count}"];
                        try
                        {
                            writeRange.Value2 = colValues;
                        }
                        finally
                        {
                            ReleaseCom(writeRange);
                        }

                        handle.Workbook.Save();
                    });
                }
                finally
                {
                    ReleaseCom(sheet);
                }

                return (handle.FullName, handle.Name);
            }
            finally
            {
                ReleaseHandleAfterOperation(handle, profile);
            }
        }, ct);

        await PersistResolvedMetadataIfChangedAsync(profile, resolvedUrl, displayName, ct);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        ShutdownBestEffort(TimeSpan.FromSeconds(3));
    }

    // =========================================================================
    // Session Discovery (Attach First -> Dedicated Minimized Launch Fallback)
    // =========================================================================

    private WorkbookHandle AcquireWorkbook(ConnectionProfile profile, CancellationToken ct)
    {
        PruneDeadManagedSessions();

        // 1. Reuse an already-open PIMS-managed background session if alive and matching
        var managed = TryFindManagedSession(profile);
        if (managed is not null)
        {
            if (profile.RunExcelMinimized)
            {
                MinimizeExcelWindow(managed.App);
            }

            return new WorkbookHandle(
                managed.App,
                managed.Workbook,
                managed.WorkbookName,
                managed.WorkbookFullName,
                IsManagedByPims: true,
                ManagedSession: managed);
        }

        // 2. Check all currently running Desktop Excel instances — attach if already open!
        var existing = TryFindOpenWorkbook(profile);
        if (existing is not null)
        {
            return new WorkbookHandle(
                existing.Value.App,
                existing.Value.Workbook,
                existing.Value.Name,
                existing.Value.FullName,
                IsManagedByPims: false,
                ManagedSession: null);
        }

        // 3. Not currently open in Desktop Excel — launch a new background session with the saved link
        var openUrl = SharePointWorkbookMatcher.GetPreferredOpenUrl(profile);
        if (string.IsNullOrWhiteSpace(openUrl))
        {
            throw new InvalidOperationException(
                "No SharePoint workbook link is configured. Paste your SharePoint link or click 'Detect Open Excel Workbooks' in Connections.");
        }

        if (!SharePointWorkbookMatcher.IsSharePointSharingLink(openUrl))
        {
            try
            {
                return LaunchDedicatedExcelSession(openUrl, profile);
            }
            catch (Exception ex) when (SharePointWorkbookMatcher.IsHttpUrl(openUrl))
            {
                // Fall back to Office ms-excel: protocol handler if direct COM Open fails on a SharePoint URL
                Debug.WriteLine($"Direct Excel COM Open failed ({ex.Message}); attempting ms-excel: protocol fallback.");
                return LaunchViaOfficeProtocol(openUrl, profile, ct);
            }
        }

        // Short SharePoint sharing links (/:x:/s/...) are resolved via Office's ms-excel: protocol handler,
        // after which we capture Workbook.FullName so all future opens use the silent direct COM path.
        return LaunchViaOfficeProtocol(openUrl, profile, ct);
    }

    private WorkbookHandle LaunchDedicatedExcelSession(string openUrl, ConnectionProfile profile)
    {
        var excelType = Type.GetTypeFromProgID("Excel.Application")
            ?? throw new InvalidOperationException("Microsoft Excel Desktop is not installed or COM registration is missing.");

        dynamic app = Activator.CreateInstance(excelType)
            ?? throw new InvalidOperationException("Could not start Microsoft Excel.");

        var openedSuccessfully = false;
        try
        {
            WithComRetry(() =>
            {
                app.DisplayAlerts = false;
                app.Visible = true;
            });

            if (profile.RunExcelMinimized)
            {
                MinimizeExcelWindow(app);
            }

            dynamic workbooks = app.Workbooks;
            dynamic workbook;
            try
            {
                // Workbooks.Open(Filename, UpdateLinks=0, ReadOnly=false)
                workbook = WithComRetry(() =>
                    workbooks.GetType().InvokeMember(
                        "Open",
                        BindingFlags.InvokeMethod,
                        null,
                        workbooks,
                        new object[] { openUrl, 0, false })!)!;
            }
            finally
            {
                ReleaseCom(workbooks);
            }

            if (profile.RunExcelMinimized)
            {
                MinimizeExcelWindow(app);
            }

            var name = SafeGetString(() => (string)workbook.Name);
            var fullName = SafeGetString(() => (string)workbook.FullName);
            if (string.IsNullOrWhiteSpace(fullName))
            {
                fullName = openUrl;
            }

            var hwnd = TryGetHwnd(app);
            var processId = TryGetProcessId(hwnd);
            var sessionKey = SharePointWorkbookMatcher.NormalizeLocation(fullName);
            var session = new ManagedExcelSession(sessionKey, app, workbook, name, fullName, hwnd, processId);

            lock (_managedSessions)
            {
                _managedSessions[sessionKey] = session;
            }

            openedSuccessfully = true;
            return new WorkbookHandle(app, workbook, name, fullName, IsManagedByPims: true, ManagedSession: session);
        }
        finally
        {
            if (!openedSuccessfully)
            {
                try
                {
                    app.Quit();
                }
                catch
                {
                    // Ignore cleanup errors
                }

                ReleaseCom(app);
            }
        }
    }

    private WorkbookHandle LaunchViaOfficeProtocol(string shareUrl, ConnectionProfile profile, CancellationToken ct)
    {
        // Snapshot currently open workbooks & Excel HWNDs before launching
        var beforeWorkbooks = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var beforeHwnds = new HashSet<int>();
        foreach (var app in EnumerateRunningExcelApps())
        {
            var hwnd = TryGetHwnd(app);
            if (hwnd != 0)
            {
                beforeHwnds.Add(hwnd);
            }

            foreach (var wb in EnumerateWorkbooks(app))
            {
                var fn = SafeGetString(() => (string)wb.FullName);
                if (!string.IsNullOrWhiteSpace(fn))
                {
                    beforeWorkbooks.Add(SharePointWorkbookMatcher.NormalizeLocation(fn));
                }
            }
        }

        var targetHost = SharePointWorkbookMatcher.TryGetHost(shareUrl);
        var officeUri = $"ms-excel:ofe|u|{shareUrl}";

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = officeUri,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException(
                $"Could not launch Desktop Excel with the SharePoint link ({ex.Message}). " +
                "Tip: open the file once in Desktop Excel, then click 'Detect Open Excel Workbooks' in PIMS.",
                ex);
        }

        // Poll running Excel instances up to 30 seconds for the SharePoint workbook to finish opening
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (DateTime.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            Thread.Sleep(500);

            foreach (var app in EnumerateRunningExcelApps())
            {
                var hwnd = TryGetHwnd(app);
                foreach (var wb in EnumerateWorkbooks(app))
                {
                    var name = SafeGetString(() => (string)wb.Name);
                    var fullName = SafeGetString(() => (string)wb.FullName);
                    if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(fullName))
                    {
                        continue;
                    }

                    var norm = SharePointWorkbookMatcher.NormalizeLocation(fullName);
                    var isMatch = SharePointWorkbookMatcher.IsWorkbookMatch(profile, name, fullName);
                    var isNewOnSameHost = !beforeWorkbooks.Contains(norm) &&
                                          targetHost is not null &&
                                          string.Equals(SharePointWorkbookMatcher.TryGetHost(fullName), targetHost, StringComparison.OrdinalIgnoreCase);

                    if (!isMatch && !isNewOnSameHost)
                    {
                        continue;
                    }

                    if (profile.RunExcelMinimized)
                    {
                        MinimizeExcelWindow(app);
                    }

                    // Only mark as PIMS-managed (auto-quit on exit) if a brand-new Excel window was spawned
                    var isNewExcelInstance = hwnd != 0 && !beforeHwnds.Contains(hwnd);
                    ManagedExcelSession? session = null;
                    if (isNewExcelInstance)
                    {
                        session = new ManagedExcelSession(norm, app, wb, name, fullName, hwnd, TryGetProcessId(hwnd));
                        lock (_managedSessions)
                        {
                            _managedSessions[norm] = session;
                        }
                    }

                    return new WorkbookHandle(app, wb, name, fullName, isNewExcelInstance, session);
                }
            }
        }

        throw new TimeoutException(
            "Timed out waiting for Desktop Excel to open the SharePoint link. " +
            "If Excel showed a Microsoft 365 sign-in or sensitivity prompt, complete it in Excel and retry, " +
            "or paste the direct path from Excel (File -> Info -> Copy path).");
    }

    private void ReleaseHandleAfterOperation(WorkbookHandle handle, ConnectionProfile profile)
    {
        if (handle.IsManagedByPims && !profile.KeepExcelSessionOpen && handle.ManagedSession is not null)
        {
            lock (_managedSessions)
            {
                _managedSessions.Remove(handle.ManagedSession.Key);
            }

            CloseManagedSessionCore(handle.ManagedSession, forceQuitWithoutSave: false);
        }
    }

    private ManagedExcelSession? TryFindManagedSession(ConnectionProfile profile)
    {
        lock (_managedSessions)
        {
            foreach (var session in _managedSessions.Values)
            {
                if (SharePointWorkbookMatcher.IsWorkbookMatch(profile, session.WorkbookName, session.WorkbookFullName))
                {
                    return session;
                }
            }
        }

        return null;
    }

    private (dynamic App, dynamic Workbook, string Name, string FullName)? TryFindOpenWorkbook(ConnectionProfile profile)
    {
        foreach (var app in EnumerateRunningExcelApps())
        {
            foreach (var wb in EnumerateWorkbooks(app))
            {
                var name = SafeGetString(() => (string)wb.Name);
                var fullName = SafeGetString(() => (string)wb.FullName);
                if (string.IsNullOrWhiteSpace(name))
                {
                    continue;
                }

                if (SharePointWorkbookMatcher.IsWorkbookMatch(profile, name, fullName))
                {
                    return (app, wb, name, string.IsNullOrWhiteSpace(fullName) ? name : fullName);
                }
            }
        }

        return null;
    }

    private void PruneDeadManagedSessions()
    {
        lock (_managedSessions)
        {
            var deadKeys = new List<string>();
            foreach (var kvp in _managedSessions)
            {
                try
                {
                    var _ = (string)kvp.Value.Workbook.Name;
                }
                catch
                {
                    deadKeys.Add(kvp.Key);
                }
            }

            foreach (var key in deadKeys)
            {
                _managedSessions.Remove(key);
            }
        }
    }

    private HashSet<int> GetManagedHwnds()
    {
        lock (_managedSessions)
        {
            return _managedSessions.Values
                .Where(s => s.Hwnd != 0)
                .Select(s => s.Hwnd)
                .ToHashSet();
        }
    }

    /// <summary>
    /// Forget managed sessions and release RCWs without Closing/Quitting Excel.
    /// </summary>
    private void DetachAllManagedSessionsCore()
    {
        List<ManagedExcelSession> sessions;
        lock (_managedSessions)
        {
            sessions = [.. _managedSessions.Values];
            _managedSessions.Clear();
        }

        foreach (var session in sessions)
        {
            try
            {
                // Leave the window as-is (including minimized background sessions).
                ReleaseCom(session.Workbook);
                ReleaseCom(session.App);
            }
            catch
            {
                // Ignore detach cleanup errors
            }
        }
    }

    private void CloseAllManagedSessionsCore(bool forceQuitWithoutSave)
    {
        List<ManagedExcelSession> sessions;
        lock (_managedSessions)
        {
            sessions = [.. _managedSessions.Values];
            _managedSessions.Clear();
        }

        foreach (var session in sessions)
        {
            CloseManagedSessionCore(session, forceQuitWithoutSave);
        }
    }

    private static void CloseManagedSessionCore(ManagedExcelSession session, bool forceQuitWithoutSave = false)
    {
        try
        {
            try
            {
                WithComRetry(() =>
                {
                    session.App.DisplayAlerts = false;
                    try { session.App.EnableEvents = false; } catch { /* older Excel */ }
                });
            }
            catch
            {
                // Ignore
            }

            if (!forceQuitWithoutSave)
            {
                try
                {
                    var saved = SafeGetBool(() => (bool)session.Workbook.Saved);
                    var readOnly = SafeGetBool(() => (bool)session.Workbook.ReadOnly);
                    if (!saved && !readOnly)
                    {
                        session.Workbook.Save();
                    }
                }
                catch
                {
                    // Ignore save errors during shutdown
                }
            }

            try
            {
                // false = don't save again (critical for SharePoint AutoSave hang avoidance on exit)
                session.Workbook.Close(false);
            }
            catch
            {
                // Ignore if already closed
            }

            try
            {
                session.App.Quit();
            }
            catch
            {
                // Ignore if already exited
            }
        }
        finally
        {
            // Releasing COM after Quit frequently hangs the calling thread on cloud workbooks.
            // Skip ReleaseComObject during forced app-exit cleanup; allow GC to reclaim later.
            if (!forceQuitWithoutSave)
            {
                ReleaseCom(session.Workbook);
                ReleaseCom(session.App);
            }
        }
    }

    private static void ForceKillExcelProcesses(IReadOnlyList<int> processIds, bool onlyIfStillRunning = false)
    {
        foreach (var pid in processIds.Distinct())
        {
            if (pid <= 0)
            {
                continue;
            }

            try
            {
                using var process = Process.GetProcessById(pid);
                if (!string.Equals(process.ProcessName, "EXCEL", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (onlyIfStillRunning && process.HasExited)
                {
                    continue;
                }

                process.Kill(entireProcessTree: true);
            }
            catch
            {
                // Process already gone or access denied
            }
        }
    }

    private async Task PersistResolvedMetadataIfChangedAsync(
        ConnectionProfile profile,
        string resolvedFullName,
        string displayName,
        CancellationToken ct)
    {
        var changed = false;

        if (!string.IsNullOrWhiteSpace(resolvedFullName) &&
            SharePointWorkbookMatcher.HasExcelFileExtension(resolvedFullName) &&
            !string.Equals(profile.ResolvedWorkbookUrl, resolvedFullName, StringComparison.OrdinalIgnoreCase))
        {
            profile.ResolvedWorkbookUrl = resolvedFullName;
            changed = true;
        }

        if (!string.IsNullOrWhiteSpace(displayName) &&
            !string.Equals(profile.WorkbookDisplayName, displayName, StringComparison.OrdinalIgnoreCase))
        {
            profile.WorkbookDisplayName = displayName;
            changed = true;
        }

        if (changed && profile.Id > 0)
        {
            try
            {
                await _cache.SaveConnectionProfileAsync(profile, ct);
            }
            catch
            {
                // Non-fatal: metadata caching will retry on next sync
            }
        }
    }

    // =========================================================================
    // Multi-Instance Excel ROT Discovery & COM Helpers
    // =========================================================================

    private static List<dynamic> EnumerateRunningExcelApps()
    {
        var apps = new List<dynamic>();
        var seenHwnds = new HashSet<int>();

        void TryAddApp(dynamic? candidate)
        {
            if (candidate is null)
            {
                return;
            }

            try
            {
                var appName = (string?)candidate.Name;
                if (!string.Equals(appName, "Microsoft Excel", StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }

                var hwnd = TryGetHwnd(candidate);
                if (hwnd == 0 || seenHwnds.Add(hwnd))
                {
                    apps.Add(candidate);
                }
            }
            catch
            {
                // Ignore inaccessible COM instances
            }
        }

        // 1. Primary active Excel instance
        TryAddApp(TryGetActiveExcelApplication());

        // 2. Enumerate Running Object Table (finds workbooks across ALL running EXCEL.EXE instances)
        try
        {
            if (GetRunningObjectTable(0, out var rot) == 0 && rot is not null)
            {
                rot.EnumRunning(out var enumMoniker);
                if (enumMoniker is not null)
                {
                    var monikers = new IMoniker[1];
                    while (enumMoniker.Next(1, monikers, nint.Zero) == 0)
                    {
                        var moniker = monikers[0];
                        if (moniker is null)
                        {
                            continue;
                        }

                        try
                        {
                            if (CreateBindCtx(0, out var bindCtx) != 0 || bindCtx is null)
                            {
                                continue;
                            }

                            moniker.GetDisplayName(bindCtx, null, out var displayName);
                            if (string.IsNullOrWhiteSpace(displayName))
                            {
                                continue;
                            }

                            var looksLikeExcel =
                                SharePointWorkbookMatcher.HasExcelFileExtension(displayName) ||
                                displayName.Contains("sharepoint.com", StringComparison.OrdinalIgnoreCase) ||
                                displayName.Contains("Excel", StringComparison.OrdinalIgnoreCase);

                            if (!looksLikeExcel)
                            {
                                continue;
                            }

                            if (rot.GetObject(moniker, out var comObj) == 0 && comObj is not null)
                            {
                                try
                                {
                                    dynamic dyn = comObj;
                                    dynamic? app = null;
                                    try
                                    {
                                        app = dyn.Application;
                                    }
                                    catch
                                    {
                                        app = dyn;
                                    }

                                    TryAddApp(app);
                                }
                                catch
                                {
                                    // Not an Excel workbook/app moniker
                                }
                            }
                        }
                        catch
                        {
                            // Skip inaccessible ROT entries
                        }
                    }
                }
            }
        }
        catch
        {
            // ROT enumeration failed — rely on GetActiveObject result
        }

        return apps;
    }

    private static List<dynamic> EnumerateWorkbooks(dynamic app)
    {
        var result = new List<dynamic>();
        try
        {
            dynamic workbooks = app.Workbooks;
            var count = (int)workbooks.Count;
            for (var i = 1; i <= count; i++)
            {
                try
                {
                    result.Add(workbooks.Item(i));
                }
                catch
                {
                    // Skip transient workbook
                }
            }
        }
        catch
        {
            // Excel busy or shutting down
        }

        return result;
    }

    private static dynamic GetWorksheet(dynamic workbook, string sheetName)
    {
        var sheet = TryGetWorksheet(workbook, sheetName);
        return sheet ?? throw new InvalidOperationException(
            $"Worksheet '{sheetName}' was not found in the open Excel workbook.");
    }

    private static dynamic? TryGetWorksheet(dynamic workbook, string sheetName)
    {
        return WithComRetry(() =>
        {
            dynamic sheets = workbook.Worksheets;
            try
            {
                var count = (int)sheets.Count;
                for (var i = 1; i <= count; i++)
                {
                    dynamic ws = sheets.Item(i);
                    var wsName = (string)ws.Name;
                    if (string.Equals(wsName, sheetName, StringComparison.OrdinalIgnoreCase))
                    {
                        return (object?)ws;
                    }

                    ReleaseCom(ws);
                }

                return null;
            }
            finally
            {
                ReleaseCom(sheets);
            }
        });
    }

    private static void MinimizeExcelWindow(dynamic app)
    {
        try
        {
            var hwnd = TryGetHwnd(app);
            if (hwnd != 0)
            {
                ShowWindow(hwnd, SwShowMinNoActive);
            }

            WithComRetry(() => app.WindowState = XlMinimized);
        }
        catch
        {
            // Non-fatal if Excel temporarily ignores WindowState while opening a cloud file
        }
    }

    private static int TryGetHwnd(dynamic app)
    {
        try
        {
            return (int)app.Hwnd;
        }
        catch
        {
            return 0;
        }
    }

    private static int TryGetProcessId(int hwnd)
    {
        if (hwnd == 0)
        {
            return 0;
        }

        try
        {
            _ = GetWindowThreadProcessId((nint)hwnd, out var processId);
            return processId;
        }
        catch
        {
            return 0;
        }
    }

    private static string? FirstNonEmpty(params string?[] values)
    {
        foreach (var value in values)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                return value;
            }
        }

        return null;
    }

    private static string SafeGetString(Func<string> getter)
    {
        try
        {
            return getter() ?? string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    private static bool SafeGetBool(Func<bool> getter)
    {
        try
        {
            return getter();
        }
        catch
        {
            return false;
        }
    }

    private static T WithComRetry<T>(Func<T> action)
    {
        for (var attempt = 1; attempt <= 6; attempt++)
        {
            try
            {
                return action();
            }
            catch (COMException ex) when (ex.ErrorCode is RpcECallRejected or RpcEServerCallRetryLater)
            {
                if (attempt == 6)
                {
                    throw new InvalidOperationException(
                        "Desktop Excel is currently busy (a cell or dialog may be open for editing). Finish editing in Excel and retry.",
                        ex);
                }

                Thread.Sleep(350 * attempt);
            }
        }

        return action();
    }

    private static void WithComRetry(Action action) =>
        WithComRetry(() =>
        {
            action();
            return true;
        });

    private static void ReleaseCom(object? obj)
    {
        if (obj is not null && Marshal.IsComObject(obj))
        {
            try
            {
                Marshal.ReleaseComObject(obj);
            }
            catch
            {
                // Ignore COM release errors
            }
        }
    }

    private static bool ContainsExcelLineBreak(string? value) =>
        !string.IsNullOrEmpty(value) && (value.Contains('\n') || value.Contains('\r'));

    /// <summary>
    /// Excel stores Alt+Enter breaks as LF. Normalize CRLF/CR so wrap layout is consistent.
    /// </summary>
    private static string NormalizeExcelMultiline(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        return value
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n');
    }

    /// <summary>
    /// Sets WrapText and re-assigns the cell value so Desktop Excel remeasures layout
    /// (same effect as editing in the formula bar and confirming with the green tick).
    /// </summary>
    private static void ApplyWrappedTextCellLayout(dynamic sheet, int row, string columnLetter, string? text)
    {
        dynamic cell = sheet.Range[$"{columnLetter}{row}"];
        try
        {
            cell.WrapText = true;
            try
            {
                // xlTop = -4160 — keeps wrapped lines readable when the row grows.
                cell.VerticalAlignment = -4160;
            }
            catch
            {
                // Some Excel builds/locales may reject alignment; wrap + re-commit still helps.
            }

            var normalized = NormalizeExcelMultiline(text);
            // Re-commit value after WrapText — required for Excel to refresh visual wrap.
            cell.Value2 = string.IsNullOrEmpty(normalized) ? string.Empty : normalized;
        }
        finally
        {
            ReleaseCom(cell);
        }
    }

    private static void AutoFitRowHeight(dynamic sheet, int row)
    {
        dynamic fitAnchor = sheet.Range[$"A{row}"];
        try
        {
            dynamic entireRow = fitAnchor.EntireRow;
            try
            {
                entireRow.AutoFit();
            }
            finally
            {
                ReleaseCom(entireRow);
            }
        }
        finally
        {
            ReleaseCom(fitAnchor);
        }
    }

    private static void EnsureWindows()
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("Desktop Excel COM automation is only supported on Windows.");
        }
    }

    private static object? TryGetActiveExcelApplication()
    {
        try
        {
            if (CLSIDFromProgID("Excel.Application", out var clsid) != 0)
            {
                return null;
            }

            var hr = GetActiveObject(ref clsid, nint.Zero, out var obj);
            return hr == 0 ? obj : null;
        }
        catch
        {
            return null;
        }
    }

    // =========================================================================
    // Win32 COM / Window P/Invokes
    // =========================================================================

    [DllImport("ole32.dll", CharSet = CharSet.Unicode)]
    private static extern int CLSIDFromProgID([MarshalAs(UnmanagedType.LPWStr)] string lpszProgID, out Guid pclsid);

    [DllImport("oleaut32.dll")]
    private static extern int GetActiveObject(ref Guid rclsid, nint pvReserved, [MarshalAs(UnmanagedType.IUnknown)] out object ppunk);

    [DllImport("ole32.dll")]
    private static extern int GetRunningObjectTable(uint reserved, out IRunningObjectTable pprot);

    [DllImport("ole32.dll")]
    private static extern int CreateBindCtx(uint reserved, out IBindCtx ppbc);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(nint hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint hWnd, out int lpdwProcessId);

    // =========================================================================
    // Helper Types (Managed Session + Dedicated STA Worker Thread)
    // =========================================================================

    private sealed record ManagedExcelSession(
        string Key,
        dynamic App,
        dynamic Workbook,
        string WorkbookName,
        string WorkbookFullName,
        int Hwnd,
        int ProcessId);

    private sealed record WorkbookHandle(
        dynamic App,
        dynamic Workbook,
        string Name,
        string FullName,
        bool IsManagedByPims,
        ManagedExcelSession? ManagedSession);

    private sealed class StaDispatcher : IDisposable
    {
        private readonly BlockingCollection<Action> _queue = new();
        private readonly Thread _thread;
        private bool _disposed;

        public StaDispatcher()
        {
            _thread = new Thread(RunLoop)
            {
                IsBackground = true,
                Name = "Pims.ExcelCom.STA"
            };
            _thread.SetApartmentState(ApartmentState.STA);
            _thread.Start();
        }

        public Task<T> InvokeAsync<T>(Func<T> func, CancellationToken ct = default)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            _queue.Add(() =>
            {
                if (ct.IsCancellationRequested)
                {
                    tcs.TrySetCanceled(ct);
                    return;
                }

                try
                {
                    tcs.TrySetResult(func());
                }
                catch (OperationCanceledException oce)
                {
                    tcs.TrySetCanceled(oce.CancellationToken);
                }
                catch (Exception ex)
                {
                    tcs.TrySetException(ex);
                }
            }, ct);

            return tcs.Task;
        }

        private void RunLoop()
        {
            foreach (var action in _queue.GetConsumingEnumerable())
            {
                action();
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _queue.CompleteAdding();
            if (Thread.CurrentThread != _thread)
            {
                // Keep this short — a stuck Excel COM call must not delay app exit.
                _thread.Join(TimeSpan.FromSeconds(1));
            }

            _queue.Dispose();
        }
    }
}
