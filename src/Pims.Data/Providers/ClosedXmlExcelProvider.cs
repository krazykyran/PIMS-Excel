using System.Globalization;
using ClosedXML.Excel;
using Pims.Core.Interfaces;
using Pims.Core.Models;
using Pims.Core.Services;

namespace Pims.Data.Providers;

/// <summary>
/// Reads and writes local or OneDrive-synced Excel workbooks via ClosedXML.
/// Strictly restricts SCADA access to columns A-M (1-13) and guards against Table243 spanning A2:N1048576.
/// </summary>
public sealed class ClosedXmlExcelProvider : IRemoteDataProvider
{
    private const int MinColumn = 1;   // A
    private const int MaxColumn = 13;  // M

    public RemoteProviderType ProviderType => RemoteProviderType.LocalExcel;

    public async Task<ConnectionTestResult> TestConnectionAsync(ConnectionProfile profile, CancellationToken ct = default)
    {
        try
        {
            ValidateFilePath(profile);
            var items = await ReadAllItemsAsync(profile, ct);
            var lookups = await ReadLookupsAsync(profile, ct);
            var totalLookups = lookups.Values.Sum(v => v.Count);

            return new ConnectionTestResult
            {
                Succeeded = true,
                DetectedRowCount = items.Count,
                DetectedLookupCount = totalLookups,
                Message = $"Connected to '{Path.GetFileName(profile.LocalFilePath)}': {items.Count} SCADA items (cols A-M) and {totalLookups} DropDown values found."
            };
        }
        catch (Exception ex)
        {
            return new ConnectionTestResult
            {
                Succeeded = false,
                Message = $"Excel connection failed: {ex.Message}"
            };
        }
    }

    public Task<IReadOnlyList<NcrItem>> ReadAllItemsAsync(ConnectionProfile profile, CancellationToken ct = default)
    {
        return Task.Run<IReadOnlyList<NcrItem>>(() =>
        {
            ValidateFilePath(profile);

            // Copy via FileShare.ReadWrite into memory so reads succeed even while Excel has the workbook open
            using var memStream = OpenReadSnapshot(profile.LocalFilePath);
            using var workbook = new XLWorkbook(memStream);

            var sheetName = string.IsNullOrWhiteSpace(profile.WorksheetName) ? "SCADA" : profile.WorksheetName;
            if (!workbook.Worksheets.TryGetWorksheet(sheetName, out var ws))
            {
                throw new InvalidOperationException($"Worksheet '{sheetName}' was not found in '{profile.LocalFilePath}'.");
            }

            var startRow = Math.Max(1, profile.HeaderRow) + 1;
            var items = new List<NcrItem>();

            // Iterate only populated rows via ClosedXML RowsUsed() on columns A-M to avoid Table243's 1,048,576-row span
            var lastRow = FindLastPopulatedRow(ws, startRow);
            for (var r = startRow; r <= lastRow; r++)
            {
                ct.ThrowIfCancellationRequested();

                var itemNo = ReadCellString(ws.Cell(r, 1));
                var details = ReadCellString(ws.Cell(r, 8));
                var section = ReadCellString(ws.Cell(r, 7));

                // Skip completely blank spacer rows inside A-M
                if (string.IsNullOrWhiteSpace(itemNo) && string.IsNullOrWhiteSpace(details) && string.IsNullOrWhiteSpace(section))
                {
                    continue;
                }

                var item = new NcrItem
                {
                    ItemNo = string.IsNullOrWhiteSpace(itemNo) ? $"ROW-{r}" : itemNo.Trim(),
                    Date = ReadCellDate(ws.Cell(r, 2)),
                    Category = ReadCellString(ws.Cell(r, 3)).Trim(),
                    Type = ReadCellString(ws.Cell(r, 4)).Trim(),
                    Responsible = ReadCellString(ws.Cell(r, 5)).Trim(),
                    Priority = ReadCellString(ws.Cell(r, 6)).Trim(),
                    Section = section.Trim(),
                    Details = details.Trim(),
                    ChangesMade = ReadCellString(ws.Cell(r, 9)).Trim(),
                    ToBeActionedBy = ReadCellString(ws.Cell(r, 10)).Trim(),
                    WitnessedStatus = ReadCellString(ws.Cell(r, 11)).Trim(),
                    CompletedDate = ReadCellDate(ws.Cell(r, 12)),
                    Signed = SignedInitialsParser.Normalize(ReadCellString(ws.Cell(r, 13))),
                    ExcelRowNumber = r,
                    LastSyncedUtc = DateTime.UtcNow,
                    IsDirty = false,
                    IsNew = false
                };
                item.RemoteRowHash = NcrRowHasher.ComputeHash(item);
                items.Add(item);
            }

            return items;
        }, ct);
    }

    public Task<IReadOnlyDictionary<LookupField, IReadOnlyList<string>>> ReadLookupsAsync(
        ConnectionProfile profile,
        CancellationToken ct = default)
    {
        return Task.Run<IReadOnlyDictionary<LookupField, IReadOnlyList<string>>>(() =>
        {
            ValidateFilePath(profile);
            using var memStream = OpenReadSnapshot(profile.LocalFilePath);
            using var workbook = new XLWorkbook(memStream);

            var ddName = string.IsNullOrWhiteSpace(profile.DropdownWorksheetName) ? "DropDown" : profile.DropdownWorksheetName;
            var result = new Dictionary<LookupField, IReadOnlyList<string>>();

            if (!workbook.Worksheets.TryGetWorksheet(ddName, out var ws))
            {
                return result;
            }

            // DropDown sheet column mapping discovered from Software FAT NCR Items.xlsx:
            // Col B = Type, Col C = Priority, Col D = Category, Col E = Responsible / To be Actioned By, Col F = Witnessed Status
            result[LookupField.Type] = ReadColumnValues(ws, 2);
            result[LookupField.Priority] = ReadColumnValues(ws, 3);
            result[LookupField.Category] = ReadColumnValues(ws, 4);
            var orgs = ReadColumnValues(ws, 5);
            result[LookupField.Responsible] = orgs;
            result[LookupField.ToBeActionedBy] = orgs;
            result[LookupField.WitnessedStatus] = ReadColumnValues(ws, 6);

            return result;
        }, ct);
    }

    public Task<IReadOnlyList<NcrItem>> UpsertItemsAsync(
        ConnectionProfile profile,
        IReadOnlyList<NcrItem> items,
        CancellationToken ct = default)
    {
        return Task.Run<IReadOnlyList<NcrItem>>(() =>
        {
            ValidateFilePath(profile);
            if (items.Count == 0)
            {
                return [];
            }

            return ExecuteWithFileLockRetry(() =>
            {
                using var workbook = new XLWorkbook(profile.LocalFilePath);
                var sheetName = string.IsNullOrWhiteSpace(profile.WorksheetName) ? "SCADA" : profile.WorksheetName;
                if (!workbook.Worksheets.TryGetWorksheet(sheetName, out var ws))
                {
                    throw new InvalidOperationException($"Worksheet '{sheetName}' was not found.");
                }

                var startRow = Math.Max(1, profile.HeaderRow) + 1;
                var lastRow = FindLastPopulatedRow(ws, startRow);

                // Build current ItemNo -> Row lookup strictly across populated A-M rows
                var rowByItemNo = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                for (var r = startRow; r <= lastRow; r++)
                {
                    var key = ReadCellString(ws.Cell(r, 1)).Trim();
                    if (!string.IsNullOrEmpty(key) && !rowByItemNo.ContainsKey(key))
                    {
                        rowByItemNo[key] = r;
                    }
                }

                var updated = new List<NcrItem>(items.Count);

                foreach (var item in items)
                {
                    ct.ThrowIfCancellationRequested();

                    int targetRow;
                    if (rowByItemNo.TryGetValue(item.ItemNo, out var existingRow))
                    {
                        targetRow = existingRow;
                    }
                    else if (item.ExcelRowNumber.HasValue &&
                             item.ExcelRowNumber.Value >= startRow &&
                             string.Equals(ReadCellString(ws.Cell(item.ExcelRowNumber.Value, 1)).Trim(), item.ItemNo, StringComparison.OrdinalIgnoreCase))
                    {
                        targetRow = item.ExcelRowNumber.Value;
                    }
                    else
                    {
                        lastRow++;
                        targetRow = lastRow;
                        rowByItemNo[item.ItemNo] = targetRow;
                    }

                    // Write strictly columns A (1) through M (13); never touch columns N onward
                    WriteItemToRow(ws, targetRow, item);

                    var clone = item.Clone();
                    clone.ExcelRowNumber = targetRow;
                    clone.Signed = SignedInitialsParser.Normalize(clone.Signed);
                    clone.RemoteRowHash = NcrRowHasher.ComputeHash(clone);
                    clone.LastSyncedUtc = DateTime.UtcNow;
                    clone.IsDirty = false;
                    clone.IsNew = false;
                    updated.Add(clone);
                }

                workbook.Save();
                return updated;
            }, ct);
        }, ct);
    }

    public Task WriteLookupsAsync(
        ConnectionProfile profile,
        LookupField field,
        IReadOnlyList<string> values,
        CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            ValidateFilePath(profile);
            var col = field switch
            {
                LookupField.Type => 2,
                LookupField.Priority => 3,
                LookupField.Category => 4,
                LookupField.Responsible or LookupField.ToBeActionedBy => 5,
                LookupField.WitnessedStatus => 6,
                _ => 0
            };

            if (col == 0)
            {
                return;
            }

            ExecuteWithFileLockRetry(() =>
            {
                using var workbook = new XLWorkbook(profile.LocalFilePath);
                var ddName = string.IsNullOrWhiteSpace(profile.DropdownWorksheetName) ? "DropDown" : profile.DropdownWorksheetName;
                var ws = workbook.Worksheets.TryGetWorksheet(ddName, out var existing)
                    ? existing
                    : workbook.AddWorksheet(ddName);

                var maxExisting = Math.Max(values.Count, ws.Column(col).LastCellUsed()?.Address.RowNumber ?? 0);
                for (var r = 1; r <= maxExisting; r++)
                {
                    if (r <= values.Count)
                    {
                        ws.Cell(r, col).Value = values[r - 1];
                    }
                    else
                    {
                        ws.Cell(r, col).Clear(XLClearOptions.Contents);
                    }
                }

                workbook.Save();
                return true;
            }, ct);
        }, ct);
    }

    private static void WriteItemToRow(IXLWorksheet ws, int row, NcrItem item)
    {
        ws.Cell(row, 1).Value = item.ItemNo;

        if (item.Date.HasValue)
        {
            ws.Cell(row, 2).Value = item.Date.Value.ToDateTime(TimeOnly.MinValue);
            ws.Cell(row, 2).Style.DateFormat.Format = "dd/MM/yyyy";
        }
        else
        {
            ws.Cell(row, 2).Clear(XLClearOptions.Contents);
        }

        ws.Cell(row, 3).Value = item.Category;
        ws.Cell(row, 4).Value = item.Type;
        ws.Cell(row, 5).Value = item.Responsible;
        ws.Cell(row, 6).Value = item.Priority;
        ws.Cell(row, 7).Value = item.Section;
        ws.Cell(row, 8).Value = item.Details;
        ws.Cell(row, 8).Style.Alignment.WrapText = true;
        ws.Cell(row, 8).Style.Alignment.Vertical = XLAlignmentVerticalValues.Top;
        ws.Cell(row, 9).Value = item.ChangesMade;
        ws.Cell(row, 9).Style.Alignment.WrapText = true;
        ws.Cell(row, 9).Style.Alignment.Vertical = XLAlignmentVerticalValues.Top;
        ws.Cell(row, 10).Value = item.ToBeActionedBy;
        ws.Cell(row, 11).Value = item.WitnessedStatus;

        if (item.CompletedDate.HasValue)
        {
            ws.Cell(row, 12).Value = item.CompletedDate.Value.ToDateTime(TimeOnly.MinValue);
            ws.Cell(row, 12).Style.DateFormat.Format = "dd/MM/yyyy";
        }
        else
        {
            ws.Cell(row, 12).Clear(XLClearOptions.Contents);
        }

        ws.Cell(row, 13).Value = SignedInitialsParser.Normalize(item.Signed);
    }

    private static int FindLastPopulatedRow(IXLWorksheet ws, int startRow)
    {
        var lastRow = startRow - 1;
        // Scan only cells that actually have values in columns A-M (fast even when Table243 extends to row 1,048,576)
        foreach (var cell in ws.CellsUsed(XLCellsUsedOptions.Contents))
        {
            var col = cell.Address.ColumnNumber;
            if (col >= MinColumn && col <= MaxColumn && cell.Address.RowNumber >= startRow)
            {
                if (!cell.IsEmpty() && cell.Address.RowNumber > lastRow)
                {
                    lastRow = cell.Address.RowNumber;
                }
            }
        }

        return lastRow;
    }

    private static IReadOnlyList<string> ReadColumnValues(IXLWorksheet ws, int colNumber)
    {
        var values = new List<string>();
        var lastCell = ws.Column(colNumber).LastCellUsed();
        if (lastCell is null)
        {
            return values;
        }

        var maxRow = Math.Min(lastCell.Address.RowNumber, 200);
        for (var r = 1; r <= maxRow; r++)
        {
            var val = ReadCellString(ws.Cell(r, colNumber)).Trim();
            if (!string.IsNullOrEmpty(val) && !values.Contains(val, StringComparer.OrdinalIgnoreCase))
            {
                values.Add(val);
            }
        }

        return values;
    }

    private static string ReadCellString(IXLCell cell)
    {
        if (cell.IsEmpty())
        {
            return string.Empty;
        }

        return cell.DataType switch
        {
            XLDataType.Text => cell.GetString(),
            XLDataType.Number => cell.GetDouble().ToString(CultureInfo.InvariantCulture),
            XLDataType.DateTime => cell.GetDateTime().ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
            XLDataType.Boolean => cell.GetBoolean().ToString(),
            _ => cell.GetFormattedString()
        };
    }

    private static DateOnly? ReadCellDate(IXLCell cell)
    {
        if (cell.IsEmpty())
        {
            return null;
        }

        if (cell.DataType == XLDataType.DateTime)
        {
            return DateOnly.FromDateTime(cell.GetDateTime());
        }

        if (cell.DataType == XLDataType.Number)
        {
            var serial = cell.GetDouble();
            if (serial is > 1 and < 2958465)
            {
                return DateOnly.FromDateTime(DateTime.FromOADate(serial));
            }
        }

        var raw = cell.GetFormattedString().Trim();
        if (DateOnly.TryParseExact(raw, ["dd/MM/yyyy", "d/M/yyyy", "yyyy-MM-dd", "MM/dd/yyyy"],
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
        {
            return parsed;
        }

        if (DateTime.TryParse(raw, CultureInfo.CurrentCulture, DateTimeStyles.None, out var dt))
        {
            return DateOnly.FromDateTime(dt);
        }

        return null;
    }

    private static MemoryStream OpenReadSnapshot(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var ms = new MemoryStream();
        fs.CopyTo(ms);
        ms.Position = 0;
        return ms;
    }

    private static T ExecuteWithFileLockRetry<T>(Func<T> action, CancellationToken ct)
    {
        const int maxAttempts = 4;
        for (var attempt = 1; ; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                return action();
            }
            catch (IOException) when (attempt < maxAttempts)
            {
                Thread.Sleep(250 * attempt);
            }
        }
    }

    private static void ValidateFilePath(ConnectionProfile profile)
    {
        if (string.IsNullOrWhiteSpace(profile.LocalFilePath))
        {
            throw new InvalidOperationException("Local Excel file path is not configured.");
        }

        if (!File.Exists(profile.LocalFilePath))
        {
            throw new FileNotFoundException($"Excel file not found: '{profile.LocalFilePath}'.", profile.LocalFilePath);
        }
    }
}
