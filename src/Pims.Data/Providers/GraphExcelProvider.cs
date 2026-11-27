using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Pims.Core.Interfaces;
using Pims.Core.Models;
using Pims.Core.Services;

namespace Pims.Data.Providers;

/// <summary>
/// Reads and writes SharePoint-hosted Excel workbooks via the Microsoft Graph Workbook REST API.
/// Uses bounded A:M range reads in chunks to safely avoid Table243's 1,048,576-row span.
/// </summary>
public sealed class GraphExcelProvider : IRemoteDataProvider
{
    private const string GraphBase = "https://graph.microsoft.com/v1.0";
    private const int ChunkSize = 200;

    private readonly IAuthService _authService;
    private readonly HttpClient _http;

    public GraphExcelProvider(IAuthService authService, HttpClient? httpClient = null)
    {
        _authService = authService;
        _http = httpClient ?? new HttpClient();
    }

    public RemoteProviderType ProviderType => RemoteProviderType.SharePointGraph;

    public async Task<ConnectionTestResult> TestConnectionAsync(ConnectionProfile profile, CancellationToken ct = default)
    {
        try
        {
            var items = await ReadAllItemsAsync(profile, ct);
            var lookups = await ReadLookupsAsync(profile, ct);
            var lookupCount = lookups.Values.Sum(v => v.Count);

            return new ConnectionTestResult
            {
                Succeeded = true,
                DetectedRowCount = items.Count,
                DetectedLookupCount = lookupCount,
                Message = $"Connected to SharePoint workbook via Microsoft Graph: {items.Count} SCADA rows (A-M) and {lookupCount} DropDown options."
            };
        }
        catch (Exception ex)
        {
            return new ConnectionTestResult
            {
                Succeeded = false,
                Message = $"Microsoft Graph connection failed: {ex.Message}"
            };
        }
    }

    public async Task<IReadOnlyList<NcrItem>> ReadAllItemsAsync(ConnectionProfile profile, CancellationToken ct = default)
    {
        var token = await _authService.AcquireGraphTokenAsync(profile.TenantId, profile.ClientId, interactiveIfNeeded: true, ct);
        var (driveId, itemId) = await ResolveWorkbookIdsAsync(profile, token, ct);
        var sessionId = await CreateWorkbookSessionAsync(driveId, itemId, persistChanges: false, token, ct);

        try
        {
            var sheetName = Uri.EscapeDataString(string.IsNullOrWhiteSpace(profile.WorksheetName) ? "SCADA" : profile.WorksheetName);
            var startRow = Math.Max(1, profile.HeaderRow) + 1;
            var items = new List<NcrItem>();

            // Read A:M in 200-row chunks until an entire chunk is empty (immune to Table243's 1,048,576-row range)
            var currentStart = startRow;
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                var currentEnd = currentStart + ChunkSize - 1;
                var url = $"{GraphBase}/drives/{driveId}/items/{itemId}/workbook/worksheets('{sheetName}')/range(address='A{currentStart}:M{currentEnd}')?$select=values";

                using var doc = await SendGraphAsync(HttpMethod.Get, url, token, sessionId, body: null, ct);
                if (!doc.RootElement.TryGetProperty("values", out var valuesEl) || valuesEl.ValueKind != JsonValueKind.Array)
                {
                    break;
                }

                var chunkHadData = false;
                var rowOffset = 0;

                foreach (var rowEl in valuesEl.EnumerateArray())
                {
                    var excelRow = currentStart + rowOffset;
                    rowOffset++;

                    var cells = ReadRowArray(rowEl);
                    var itemNo = GetString(cells, 0);
                    var section = GetString(cells, 6);
                    var details = GetString(cells, 7);

                    if (string.IsNullOrWhiteSpace(itemNo) && string.IsNullOrWhiteSpace(section) && string.IsNullOrWhiteSpace(details))
                    {
                        continue;
                    }

                    chunkHadData = true;
                    var item = new NcrItem
                    {
                        ItemNo = string.IsNullOrWhiteSpace(itemNo) ? $"ROW-{excelRow}" : itemNo.Trim(),
                        Date = ParseGraphDate(cells.ElementAtOrDefault(1)),
                        Category = GetString(cells, 2).Trim(),
                        Type = GetString(cells, 3).Trim(),
                        Responsible = GetString(cells, 4).Trim(),
                        Priority = GetString(cells, 5).Trim(),
                        Section = section.Trim(),
                        Details = details.Trim(),
                        ChangesMade = GetString(cells, 8).Trim(),
                        ToBeActionedBy = GetString(cells, 9).Trim(),
                        WitnessedStatus = GetString(cells, 10).Trim(),
                        CompletedDate = ParseGraphDate(cells.ElementAtOrDefault(11)),
                        Signed = SignedInitialsParser.Normalize(GetString(cells, 12)),
                        ExcelRowNumber = excelRow,
                        LastSyncedUtc = DateTime.UtcNow,
                        IsDirty = false,
                        IsNew = false
                    };
                    item.RemoteRowHash = NcrRowHasher.ComputeHash(item);
                    items.Add(item);
                }

                if (!chunkHadData)
                {
                    break;
                }

                currentStart += ChunkSize;
            }

            return items;
        }
        finally
        {
            await CloseWorkbookSessionAsync(driveId, itemId, sessionId, token, ct);
        }
    }

    public async Task<IReadOnlyDictionary<LookupField, IReadOnlyList<string>>> ReadLookupsAsync(
        ConnectionProfile profile,
        CancellationToken ct = default)
    {
        var token = await _authService.AcquireGraphTokenAsync(profile.TenantId, profile.ClientId, interactiveIfNeeded: true, ct);
        var (driveId, itemId) = await ResolveWorkbookIdsAsync(profile, token, ct);
        var sessionId = await CreateWorkbookSessionAsync(driveId, itemId, persistChanges: false, token, ct);

        try
        {
            var ddName = Uri.EscapeDataString(string.IsNullOrWhiteSpace(profile.DropdownWorksheetName) ? "DropDown" : profile.DropdownWorksheetName);
            var url = $"{GraphBase}/drives/{driveId}/items/{itemId}/workbook/worksheets('{ddName}')/range(address='B1:F40')?$select=values";

            using var doc = await SendGraphAsync(HttpMethod.Get, url, token, sessionId, body: null, ct);
            var types = new List<string>();
            var priorities = new List<string>();
            var categories = new List<string>();
            var orgs = new List<string>();
            var statuses = new List<string>();

            if (doc.RootElement.TryGetProperty("values", out var valuesEl) && valuesEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var rowEl in valuesEl.EnumerateArray())
                {
                    var cells = ReadRowArray(rowEl);
                    AddUnique(types, GetString(cells, 0));
                    AddUnique(priorities, GetString(cells, 1));
                    AddUnique(categories, GetString(cells, 2));
                    AddUnique(orgs, GetString(cells, 3));
                    AddUnique(statuses, GetString(cells, 4));
                }
            }

            return new Dictionary<LookupField, IReadOnlyList<string>>
            {
                [LookupField.Type] = types,
                [LookupField.Priority] = priorities,
                [LookupField.Category] = categories,
                [LookupField.Responsible] = orgs,
                [LookupField.ToBeActionedBy] = orgs,
                [LookupField.WitnessedStatus] = statuses
            };
        }
        finally
        {
            await CloseWorkbookSessionAsync(driveId, itemId, sessionId, token, ct);
        }
    }

    public async Task<IReadOnlyList<NcrItem>> UpsertItemsAsync(
        ConnectionProfile profile,
        IReadOnlyList<NcrItem> items,
        CancellationToken ct = default)
    {
        if (items.Count == 0)
        {
            return [];
        }

        var token = await _authService.AcquireGraphTokenAsync(profile.TenantId, profile.ClientId, interactiveIfNeeded: true, ct);
        var (driveId, itemId) = await ResolveWorkbookIdsAsync(profile, token, ct);

        // Determine current remote row map before opening write session
        var existing = await ReadAllItemsAsync(profile, ct);
        var rowByItemNo = existing
            .Where(x => x.ExcelRowNumber.HasValue)
            .ToDictionary(x => x.ItemNo, x => x.ExcelRowNumber!.Value, StringComparer.OrdinalIgnoreCase);

        var lastRow = existing.Count == 0
            ? Math.Max(1, profile.HeaderRow)
            : existing.Max(x => x.ExcelRowNumber ?? profile.HeaderRow);

        var sessionId = await CreateWorkbookSessionAsync(driveId, itemId, persistChanges: true, token, ct);
        try
        {
            var sheetName = Uri.EscapeDataString(string.IsNullOrWhiteSpace(profile.WorksheetName) ? "SCADA" : profile.WorksheetName);
            var updated = new List<NcrItem>(items.Count);

            foreach (var item in items)
            {
                ct.ThrowIfCancellationRequested();

                int targetRow;
                if (rowByItemNo.TryGetValue(item.ItemNo, out var existingRow))
                {
                    targetRow = existingRow;
                }
                else
                {
                    lastRow++;
                    targetRow = lastRow;
                    rowByItemNo[item.ItemNo] = targetRow;
                }

                // Write strictly columns A-M so columns N+ are never modified
                var rowValues = new object?[]
                {
                    item.ItemNo,
                    item.Date.HasValue ? item.Date.Value.ToDateTime(TimeOnly.MinValue).ToOADate() : string.Empty,
                    item.Category,
                    item.Type,
                    item.Responsible,
                    item.Priority,
                    item.Section,
                    item.Details,
                    item.ChangesMade,
                    item.ToBeActionedBy,
                    item.WitnessedStatus,
                    item.CompletedDate.HasValue ? item.CompletedDate.Value.ToDateTime(TimeOnly.MinValue).ToOADate() : string.Empty,
                    SignedInitialsParser.Normalize(item.Signed)
                };

                var payload = JsonSerializer.Serialize(new { values = new[] { rowValues } });
                var url = $"{GraphBase}/drives/{driveId}/items/{itemId}/workbook/worksheets('{sheetName}')/range(address='A{targetRow}:M{targetRow}')";
                using var _ = await SendGraphAsync(HttpMethod.Patch, url, token, sessionId, payload, ct);

                var clone = item.Clone();
                clone.ExcelRowNumber = targetRow;
                clone.Signed = SignedInitialsParser.Normalize(clone.Signed);
                clone.RemoteRowHash = NcrRowHasher.ComputeHash(clone);
                clone.LastSyncedUtc = DateTime.UtcNow;
                clone.IsDirty = false;
                clone.IsNew = false;
                updated.Add(clone);
            }

            return updated;
        }
        finally
        {
            await CloseWorkbookSessionAsync(driveId, itemId, sessionId, token, ct);
        }
    }

    public async Task WriteLookupsAsync(
        ConnectionProfile profile,
        LookupField field,
        IReadOnlyList<string> values,
        CancellationToken ct = default)
    {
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

        var token = await _authService.AcquireGraphTokenAsync(profile.TenantId, profile.ClientId, interactiveIfNeeded: true, ct);
        var (driveId, itemId) = await ResolveWorkbookIdsAsync(profile, token, ct);
        var sessionId = await CreateWorkbookSessionAsync(driveId, itemId, persistChanges: true, token, ct);

        try
        {
            var ddName = Uri.EscapeDataString(string.IsNullOrWhiteSpace(profile.DropdownWorksheetName) ? "DropDown" : profile.DropdownWorksheetName);
            var rows = values.Select(v => new object[] { v }).ToArray();
            var payload = JsonSerializer.Serialize(new { values = rows });
            var url = $"{GraphBase}/drives/{driveId}/items/{itemId}/workbook/worksheets('{ddName}')/range(address='{colLetter}1:{colLetter}{values.Count}')";
            using var _ = await SendGraphAsync(HttpMethod.Patch, url, token, sessionId, payload, ct);
        }
        finally
        {
            await CloseWorkbookSessionAsync(driveId, itemId, sessionId, token, ct);
        }
    }

    private async Task<(string DriveId, string ItemId)> ResolveWorkbookIdsAsync(
        ConnectionProfile profile,
        string token,
        CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(profile.DriveId) && !string.IsNullOrWhiteSpace(profile.DriveItemId))
        {
            return (profile.DriveId.Trim(), profile.DriveItemId.Trim());
        }

        if (string.IsNullOrWhiteSpace(profile.SharePointSiteUrl) || string.IsNullOrWhiteSpace(profile.WorkbookRelativePath))
        {
            throw new InvalidOperationException("Provide either Drive ID + Drive Item ID, or SharePoint Site URL + Workbook Relative Path.");
        }

        var uri = new Uri(profile.SharePointSiteUrl.Trim());
        var host = uri.Host;
        var sitePath = uri.AbsolutePath.Trim('/');

        using var siteDoc = await SendGraphAsync(
            HttpMethod.Get,
            $"{GraphBase}/sites/{host}:/{sitePath}?$select=id",
            token,
            sessionId: null,
            body: null,
            ct);
        var siteId = siteDoc.RootElement.GetProperty("id").GetString()
            ?? throw new InvalidOperationException("Could not resolve SharePoint site ID.");

        var relPath = Uri.EscapeDataString(profile.WorkbookRelativePath.Trim().TrimStart('/'));
        using var itemDoc = await SendGraphAsync(
            HttpMethod.Get,
            $"{GraphBase}/sites/{siteId}/drive/root:/{relPath}?$select=id,parentReference",
            token,
            sessionId: null,
            body: null,
            ct);

        var itemId = itemDoc.RootElement.GetProperty("id").GetString()
            ?? throw new InvalidOperationException("Could not resolve workbook DriveItem ID.");
        var driveId = itemDoc.RootElement.GetProperty("parentReference").GetProperty("driveId").GetString()
            ?? throw new InvalidOperationException("Could not resolve SharePoint Drive ID.");

        return (driveId, itemId);
    }

    private async Task<string> CreateWorkbookSessionAsync(
        string driveId,
        string itemId,
        bool persistChanges,
        string token,
        CancellationToken ct)
    {
        var url = $"{GraphBase}/drives/{driveId}/items/{itemId}/workbook/createSession";
        var payload = JsonSerializer.Serialize(new { persistChanges });
        using var doc = await SendGraphAsync(HttpMethod.Post, url, token, sessionId: null, payload, ct);
        return doc.RootElement.GetProperty("id").GetString() ?? string.Empty;
    }

    private async Task CloseWorkbookSessionAsync(
        string driveId,
        string itemId,
        string sessionId,
        string token,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(sessionId))
        {
            return;
        }

        try
        {
            var url = $"{GraphBase}/drives/{driveId}/items/{itemId}/workbook/closeSession";
            using var _ = await SendGraphAsync(HttpMethod.Post, url, token, sessionId, body: "{}", ct);
        }
        catch
        {
            // Ignore cleanup errors on session close
        }
    }

    private async Task<JsonDocument> SendGraphAsync(
        HttpMethod method,
        string url,
        string token,
        string? sessionId,
        string? body,
        CancellationToken ct)
    {
        using var req = new HttpRequestMessage(method, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (!string.IsNullOrWhiteSpace(sessionId))
        {
            req.Headers.TryAddWithoutValidation("workbook-session-id", sessionId);
        }

        if (body is not null)
        {
            req.Content = new StringContent(body, Encoding.UTF8, "application/json");
        }

        using var resp = await _http.SendAsync(req, ct);
        var content = await resp.Content.ReadAsStringAsync(ct);

        if (!resp.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"Graph API {(int)resp.StatusCode} ({resp.ReasonPhrase}): {content}");
        }

        return string.IsNullOrWhiteSpace(content)
            ? JsonDocument.Parse("{}")
            : JsonDocument.Parse(content);
    }

    private static List<JsonElement> ReadRowArray(JsonElement rowEl)
    {
        var list = new List<JsonElement>();
        if (rowEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var c in rowEl.EnumerateArray())
            {
                list.Add(c);
            }
        }

        return list;
    }

    private static string GetString(IReadOnlyList<JsonElement> cells, int index)
    {
        if (index < 0 || index >= cells.Count)
        {
            return string.Empty;
        }

        var el = cells[index];
        return el.ValueKind switch
        {
            JsonValueKind.String => el.GetString() ?? string.Empty,
            JsonValueKind.Number => el.GetRawText(),
            JsonValueKind.True => "True",
            JsonValueKind.False => "False",
            _ => string.Empty
        };
    }

    private static DateOnly? ParseGraphDate(JsonElement el)
    {
        if (el.ValueKind == JsonValueKind.Number && el.TryGetDouble(out var oa) && oa is > 1 and < 2958465)
        {
            return DateOnly.FromDateTime(DateTime.FromOADate(oa));
        }

        if (el.ValueKind == JsonValueKind.String)
        {
            var raw = el.GetString()?.Trim();
            if (string.IsNullOrEmpty(raw))
            {
                return null;
            }

            if (double.TryParse(raw, NumberStyles.Any, CultureInfo.InvariantCulture, out var parsedOa) && parsedOa is > 1 and < 2958465)
            {
                return DateOnly.FromDateTime(DateTime.FromOADate(parsedOa));
            }

            if (DateOnly.TryParseExact(raw, ["dd/MM/yyyy", "d/M/yyyy", "yyyy-MM-dd", "MM/dd/yyyy"],
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
            {
                return d;
            }
        }

        return null;
    }

    private static void AddUnique(List<string> list, string value)
    {
        var trimmed = value.Trim();
        if (!string.IsNullOrEmpty(trimmed) && !list.Contains(trimmed, StringComparer.OrdinalIgnoreCase))
        {
            list.Add(trimmed);
        }
    }
}
