using System.Globalization;
using Pims.Core.Models;

namespace Pims.Core.Services;

/// <summary>
/// Pure helper methods for normalizing SharePoint/Excel URLs, matching open Desktop Excel workbooks
/// against saved connection profiles, and parsing Excel COM 1-based 2D Range.Value2 arrays.
/// </summary>
public static class SharePointWorkbookMatcher
{
    private static readonly string[] ExcelExtensions = [".xlsx", ".xlsm", ".xlsb", ".xls"];

    /// <summary>
    /// Normalizes a SharePoint URL or local file path for reliable equality comparisons
    /// (decodes %20, strips query string and fragment, normalizes slashes).
    /// </summary>
    public static string NormalizeLocation(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        var trimmed = raw.Trim();

        if (Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) &&
            (uri.Scheme.Equals("http", StringComparison.OrdinalIgnoreCase) ||
             uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase)))
        {
            var decodedPath = Uri.UnescapeDataString(uri.AbsolutePath).TrimEnd('/');
            return $"{uri.Scheme.ToLowerInvariant()}://{uri.Host.ToLowerInvariant()}{decodedPath}";
        }

        // Strip trailing query/fragment if any, normalize path separators
        var qIdx = trimmed.IndexOfAny(['?', '#']);
        if (qIdx >= 0)
        {
            trimmed = trimmed[..qIdx];
        }

        return Uri.UnescapeDataString(trimmed).Replace('/', '\\').TrimEnd('\\');
    }

    public static bool IsHttpUrl(string? raw) =>
        !string.IsNullOrWhiteSpace(raw) &&
        Uri.TryCreate(raw.Trim(), UriKind.Absolute, out var uri) &&
        (uri.Scheme.Equals("http", StringComparison.OrdinalIgnoreCase) ||
         uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Returns true if the URL appears to be a SharePoint short sharing link (e.g. /:x:/s/... or /:x:/r/... or /:u:/...).
    /// </summary>
    public static bool IsSharePointSharingLink(string? raw)
    {
        if (!IsHttpUrl(raw))
        {
            return false;
        }

        var uri = new Uri(raw!.Trim());
        var path = uri.AbsolutePath;
        if (path.Contains("/:x:/", StringComparison.OrdinalIgnoreCase) ||
            path.Contains("/:w:/", StringComparison.OrdinalIgnoreCase) ||
            path.Contains("/:u:/", StringComparison.OrdinalIgnoreCase) ||
            path.Contains("/_layouts/15/Doc.aspx", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return !HasExcelFileExtension(path);
    }

    public static bool HasExcelFileExtension(string? pathOrUrl)
    {
        if (string.IsNullOrWhiteSpace(pathOrUrl))
        {
            return false;
        }

        var normalized = NormalizeLocation(pathOrUrl);
        return ExcelExtensions.Any(ext => normalized.EndsWith(ext, StringComparison.OrdinalIgnoreCase));
    }

    public static string? TryGetHost(string? raw)
    {
        if (!IsHttpUrl(raw))
        {
            return null;
        }

        return new Uri(raw!.Trim()).Host.ToLowerInvariant();
    }

    public static string ExtractFileName(string? pathOrUrl)
    {
        if (string.IsNullOrWhiteSpace(pathOrUrl))
        {
            return string.Empty;
        }

        var normalized = NormalizeLocation(pathOrUrl);
        var lastSep = normalized.LastIndexOfAny(['/', '\\']);
        var candidate = lastSep >= 0 ? normalized[(lastSep + 1)..] : normalized;
        return HasExcelFileExtension(candidate) ? candidate : string.Empty;
    }

    /// <summary>
    /// Determines whether an open Desktop Excel workbook (name + FullName) matches a saved profile.
    /// </summary>
    public static bool IsWorkbookMatch(ConnectionProfile profile, string openWorkbookName, string openWorkbookFullName)
    {
        var openNorm = NormalizeLocation(openWorkbookFullName);
        var openName = openWorkbookName.Trim();

        // 1. Exact normalized match against ResolvedWorkbookUrl
        if (!string.IsNullOrWhiteSpace(profile.ResolvedWorkbookUrl))
        {
            var resolvedNorm = NormalizeLocation(profile.ResolvedWorkbookUrl);
            if (!string.IsNullOrEmpty(resolvedNorm) &&
                string.Equals(openNorm, resolvedNorm, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        // 2. Exact normalized match against SharePointLinkUrl
        if (!string.IsNullOrWhiteSpace(profile.SharePointLinkUrl))
        {
            var savedNorm = NormalizeLocation(profile.SharePointLinkUrl);
            if (!string.IsNullOrEmpty(savedNorm) &&
                string.Equals(openNorm, savedNorm, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        // 3. Same SharePoint host + matching filename (handles short sharing link or cached display name)
        var targetHost = TryGetHost(profile.ResolvedWorkbookUrl) ?? TryGetHost(profile.SharePointLinkUrl);
        var openHost = TryGetHost(openWorkbookFullName);

        var targetFileName = !string.IsNullOrWhiteSpace(profile.WorkbookDisplayName)
            ? profile.WorkbookDisplayName.Trim()
            : ExtractFileName(profile.ResolvedWorkbookUrl);
        if (string.IsNullOrEmpty(targetFileName))
        {
            targetFileName = ExtractFileName(profile.SharePointLinkUrl);
        }

        if (!string.IsNullOrEmpty(targetFileName) &&
            string.Equals(openName, targetFileName, StringComparison.OrdinalIgnoreCase))
        {
            // If both have hosts, require host match; otherwise filename match when user saved a display name
            if (targetHost is null || openHost is null ||
                string.Equals(targetHost, openHost, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Chooses the best URL/path to pass to Excel when launching a new session.
    /// Prefers ResolvedWorkbookUrl when it points directly to an Excel file, falling back to SharePointLinkUrl.
    /// </summary>
    public static string GetPreferredOpenUrl(ConnectionProfile profile)
    {
        if (!string.IsNullOrWhiteSpace(profile.ResolvedWorkbookUrl) &&
            HasExcelFileExtension(profile.ResolvedWorkbookUrl))
        {
            return StripSharePointQuery(profile.ResolvedWorkbookUrl.Trim());
        }

        if (!string.IsNullOrWhiteSpace(profile.SharePointLinkUrl))
        {
            var raw = profile.SharePointLinkUrl.Trim();
            // For direct file URLs strip ?web=1 / ?d=... noise; for sharing links keep query tokens intact!
            return IsSharePointSharingLink(raw) ? raw : StripSharePointQuery(raw);
        }

        return string.Empty;
    }

    public static string StripSharePointQuery(string url)
    {
        if (!IsHttpUrl(url))
        {
            return url;
        }

        var idx = url.IndexOfAny(['?', '#']);
        return idx >= 0 ? url[..idx] : url;
    }

    /// <summary>
    /// Parses a 1-based or 0-based 2D array returned by Excel COM Range("A{start}:M{end}").Value2
    /// into normalized NcrItem records. Returns (Items, ChunkHadData).
    /// </summary>
    public static (List<NcrItem> Items, bool ChunkHadData) ParseScadaChunk(object? value2, int chunkStartRow)
    {
        var items = new List<NcrItem>();
        if (value2 is not Array arr || arr.Rank != 2)
        {
            return (items, false);
        }

        var rowLower = arr.GetLowerBound(0);
        var rowUpper = arr.GetUpperBound(0);
        var colLower = arr.GetLowerBound(1);
        var colUpper = arr.GetUpperBound(1);

        var chunkHadData = false;
        for (var r = rowLower; r <= rowUpper; r++)
        {
            var excelRow = chunkStartRow + (r - rowLower);

            var itemNo = GetCellString(arr, r, colLower + 0, colUpper);
            var section = GetCellString(arr, r, colLower + 6, colUpper);
            var details = GetCellString(arr, r, colLower + 7, colUpper);

            if (string.IsNullOrWhiteSpace(itemNo) &&
                string.IsNullOrWhiteSpace(section) &&
                string.IsNullOrWhiteSpace(details))
            {
                continue;
            }

            chunkHadData = true;
            var item = new NcrItem
            {
                ItemNo = string.IsNullOrWhiteSpace(itemNo) ? $"ROW-{excelRow}" : itemNo.Trim(),
                Date = ParseExcelValueDate(GetCellObject(arr, r, colLower + 1, colUpper)),
                Category = GetCellString(arr, r, colLower + 2, colUpper).Trim(),
                Type = GetCellString(arr, r, colLower + 3, colUpper).Trim(),
                Responsible = GetCellString(arr, r, colLower + 4, colUpper).Trim(),
                Priority = GetCellString(arr, r, colLower + 5, colUpper).Trim(),
                Section = section.Trim(),
                Details = details.Trim(),
                ChangesMade = GetCellString(arr, r, colLower + 8, colUpper).Trim(),
                ToBeActionedBy = GetCellString(arr, r, colLower + 9, colUpper).Trim(),
                WitnessedStatus = GetCellString(arr, r, colLower + 10, colUpper).Trim(),
                CompletedDate = ParseExcelValueDate(GetCellObject(arr, r, colLower + 11, colUpper)),
                Signed = SignedInitialsParser.Normalize(GetCellString(arr, r, colLower + 12, colUpper)),
                ExcelRowNumber = excelRow,
                LastSyncedUtc = DateTime.UtcNow,
                IsDirty = false,
                IsNew = false
            };

            item.RemoteRowHash = NcrRowHasher.ComputeHash(item);
            items.Add(item);
        }

        return (items, chunkHadData);
    }

    /// <summary>
    /// Parses a 2D array returned by Excel COM Range("B1:F40").Value2 into lookup dictionaries.
    /// </summary>
    public static Dictionary<LookupField, IReadOnlyList<string>> ParseDropDownRange(object? value2)
    {
        var types = new List<string>();
        var priorities = new List<string>();
        var categories = new List<string>();
        var orgs = new List<string>();
        var statuses = new List<string>();

        if (value2 is Array arr && arr.Rank == 2)
        {
            var rowLower = arr.GetLowerBound(0);
            var rowUpper = arr.GetUpperBound(0);
            var colLower = arr.GetLowerBound(1);
            var colUpper = arr.GetUpperBound(1);

            for (var r = rowLower; r <= rowUpper; r++)
            {
                AddUnique(types, GetCellString(arr, r, colLower + 0, colUpper));
                AddUnique(priorities, GetCellString(arr, r, colLower + 1, colUpper));
                AddUnique(categories, GetCellString(arr, r, colLower + 2, colUpper));
                AddUnique(orgs, GetCellString(arr, r, colLower + 3, colUpper));
                AddUnique(statuses, GetCellString(arr, r, colLower + 4, colUpper));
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

    /// <summary>
    /// Builds a 1x13 2D array representing columns A-M for writing back to Excel COM Range.Value2.
    /// </summary>
    public static object?[,] BuildRowWriteValues(NcrItem item)
    {
        var row = new object?[1, 13];
        row[0, 0] = item.ItemNo;
        row[0, 1] = item.Date.HasValue ? item.Date.Value.ToDateTime(TimeOnly.MinValue).ToOADate() : string.Empty;
        row[0, 2] = item.Category;
        row[0, 3] = item.Type;
        row[0, 4] = item.Responsible;
        row[0, 5] = item.Priority;
        row[0, 6] = item.Section;
        row[0, 7] = item.Details;
        row[0, 8] = item.ChangesMade;
        row[0, 9] = item.ToBeActionedBy;
        row[0, 10] = item.WitnessedStatus;
        row[0, 11] = item.CompletedDate.HasValue ? item.CompletedDate.Value.ToDateTime(TimeOnly.MinValue).ToOADate() : string.Empty;
        row[0, 12] = SignedInitialsParser.Normalize(item.Signed);
        return row;
    }

    public static DateOnly? ParseExcelValueDate(object? raw)
    {
        if (raw is null or DBNull)
        {
            return null;
        }

        switch (raw)
        {
            case DateTime dt:
                return DateOnly.FromDateTime(dt);
            case double oa when oa is > 1 and < 2958465:
                return DateOnly.FromDateTime(DateTime.FromOADate(oa));
            case float f when f is > 1 and < 2958465:
                return DateOnly.FromDateTime(DateTime.FromOADate(f));
            case int i when i is > 1 and < 2958465:
                return DateOnly.FromDateTime(DateTime.FromOADate(i));
            case long l when l is > 1 and < 2958465:
                return DateOnly.FromDateTime(DateTime.FromOADate(l));
            case string s:
                var trimmed = s.Trim();
                if (string.IsNullOrEmpty(trimmed))
                {
                    return null;
                }

                if (double.TryParse(trimmed, NumberStyles.Any, CultureInfo.InvariantCulture, out var parsedOa) &&
                    parsedOa is > 1 and < 2958465)
                {
                    return DateOnly.FromDateTime(DateTime.FromOADate(parsedOa));
                }

                if (DateOnly.TryParseExact(
                        trimmed,
                        ["dd/MM/yyyy", "d/M/yyyy", "yyyy-MM-dd", "MM/dd/yyyy"],
                        CultureInfo.InvariantCulture,
                        DateTimeStyles.None,
                        out var exact))
                {
                    return exact;
                }

                if (DateTime.TryParse(trimmed, CultureInfo.CurrentCulture, DateTimeStyles.None, out var parsedDt))
                {
                    return DateOnly.FromDateTime(parsedDt);
                }

                return null;
            default:
                return null;
        }
    }

    private static object? GetCellObject(Array arr, int row, int col, int colUpper) =>
        col <= colUpper ? arr.GetValue(row, col) : null;

    private static string GetCellString(Array arr, int row, int col, int colUpper)
    {
        var val = GetCellObject(arr, row, col, colUpper);
        if (val is null or DBNull)
        {
            return string.Empty;
        }

        // Excel COM error values arrive as boxed Int32 (e.g. -2146826281 for #DIV/0!, -2146826246 for #N/A)
        if (val is int errCode && errCode <= -2146826240)
        {
            return string.Empty;
        }

        return Convert.ToString(val, CultureInfo.InvariantCulture) ?? string.Empty;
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
