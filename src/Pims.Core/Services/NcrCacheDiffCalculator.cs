using Pims.Core.Models;

namespace Pims.Core.Services;

/// <summary>
/// Compares the local SQLite cache against a remote snapshot (Excel / SharePoint / SQL)
/// and produces per-NCR item & field-level diffs categorized into Push, Pull, and Conflict.
/// </summary>
public static class NcrCacheDiffCalculator
{
    public static CacheDiffReport ComputeDiff(
        IReadOnlyList<NcrItem> localItems,
        IReadOnlyList<NcrItem>? remoteItems,
        string profileName = "",
        string? warningMessage = null)
    {
        var remoteCompared = remoteItems is not null;
        var localByNo = localItems.ToDictionary(x => x.ItemNo, StringComparer.OrdinalIgnoreCase);
        var remoteByNo = (remoteItems ?? []).ToDictionary(x => x.ItemNo, StringComparer.OrdinalIgnoreCase);

        var diffs = new List<CacheDiffItem>();
        var inSyncCount = 0;

        if (!remoteCompared)
        {
            // Offline mode: list dirty / newly added local items that need pushing
            foreach (var local in localItems.Where(x => x.IsDirty || x.IsNew))
            {
                diffs.Add(new CacheDiffItem
                {
                    ItemNo = local.ItemNo,
                    Kind = local.IsNew ? CacheDiffKind.LocalAdded : CacheDiffKind.LocalModified,
                    Section = local.Section,
                    LocalItem = local.Clone(),
                    RemoteItem = null,
                    FieldDiffs = BuildFieldDiffs(local, null, markAllAsChanged: local.IsNew)
                });
            }

            inSyncCount = Math.Max(0, localItems.Count - diffs.Count);
        }
        else
        {
            var allItemNos = new HashSet<string>(localByNo.Keys, StringComparer.OrdinalIgnoreCase);
            foreach (var key in remoteByNo.Keys)
            {
                allItemNos.Add(key);
            }

            foreach (var itemNo in allItemNos)
            {
                var hasLocal = localByNo.TryGetValue(itemNo, out var local);
                var hasRemote = remoteByNo.TryGetValue(itemNo, out var remote);

                if (hasLocal && !hasRemote)
                {
                    // Item exists locally only (newly added or unsynced local edit)
                    if (local!.IsNew || local.IsDirty)
                    {
                        diffs.Add(new CacheDiffItem
                        {
                            ItemNo = local.ItemNo,
                            Kind = CacheDiffKind.LocalAdded,
                            Section = local.Section,
                            LocalItem = local.Clone(),
                            RemoteItem = null,
                            FieldDiffs = BuildFieldDiffs(local, null, markAllAsChanged: true)
                        });
                    }
                    else
                    {
                        // Present locally from an older sync / different source
                        diffs.Add(new CacheDiffItem
                        {
                            ItemNo = local.ItemNo,
                            Kind = CacheDiffKind.LocalAdded,
                            Section = local.Section,
                            LocalItem = local.Clone(),
                            RemoteItem = null,
                            FieldDiffs = BuildFieldDiffs(local, null, markAllAsChanged: true)
                        });
                    }

                    continue;
                }

                if (!hasLocal && hasRemote)
                {
                    diffs.Add(new CacheDiffItem
                    {
                        ItemNo = remote!.ItemNo,
                        Kind = CacheDiffKind.RemoteAdded,
                        Section = remote.Section,
                        LocalItem = null,
                        RemoteItem = remote.Clone(),
                        FieldDiffs = BuildFieldDiffs(null, remote, markAllAsChanged: true)
                    });
                    continue;
                }

                // Present on both sides
                var fieldDiffs = BuildFieldDiffs(local!, remote!, markAllAsChanged: false);
                var hasAnyFieldDiff = fieldDiffs.Any(f => f.IsChanged);

                if (!hasAnyFieldDiff)
                {
                    inSyncCount++;
                    continue;
                }

                CacheDiffKind kind;
                if (local!.IsDirty || local.IsNew)
                {
                    var remoteHash = string.IsNullOrEmpty(remote!.RemoteRowHash)
                        ? NcrRowHasher.ComputeHash(remote)
                        : remote.RemoteRowHash;

                    var remoteAlsoChanged = !local.IsNew &&
                                            !string.IsNullOrEmpty(local.RemoteRowHash) &&
                                            !string.Equals(remoteHash, local.RemoteRowHash, StringComparison.Ordinal);

                    kind = remoteAlsoChanged ? CacheDiffKind.Conflict : CacheDiffKind.LocalModified;
                }
                else
                {
                    kind = CacheDiffKind.RemoteModified;
                }

                diffs.Add(new CacheDiffItem
                {
                    ItemNo = local.ItemNo,
                    Kind = kind,
                    Section = !string.IsNullOrWhiteSpace(local.Section) ? local.Section : remote!.Section,
                    LocalItem = local.Clone(),
                    RemoteItem = remote!.Clone(),
                    FieldDiffs = fieldDiffs
                });
            }
        }

        // Order: Conflicts first, then Push (Added/Modified), then Pull (Added/Modified), naturally by ItemNo
        var ordered = diffs
            .OrderBy(d => d.Kind switch
            {
                CacheDiffKind.Conflict => 0,
                CacheDiffKind.LocalAdded => 1,
                CacheDiffKind.LocalModified => 2,
                CacheDiffKind.RemoteAdded => 3,
                CacheDiffKind.RemoteModified => 4,
                _ => 5
            })
            .ThenBy(d => ExtractItemNumericOrder(d.ItemNo))
            .ThenBy(d => d.ItemNo, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new CacheDiffReport
        {
            Items = ordered,
            TotalLocalCount = localItems.Count,
            TotalRemoteCount = remoteItems?.Count ?? 0,
            // Summary cards count by Kind (not CanPush/CanPull — those also allow
            // the opposite action on conflicts / either-way diffs).
            PushCount = ordered.Count(x => x.NeedsPush),
            PullCount = ordered.Count(x => x.NeedsPull),
            ConflictCount = ordered.Count(x => x.IsConflict),
            InSyncCount = inSyncCount,
            RemoteCompared = remoteCompared,
            ProfileName = profileName,
            WarningMessage = warningMessage,
            ComparedAtUtc = DateTime.UtcNow
        };
    }

    public static IReadOnlyList<FieldDiffEntry> BuildFieldDiffs(NcrItem? local, NcrItem? remote, bool markAllAsChanged)
    {
        var entries = new List<FieldDiffEntry>(13);

        void Add(string name, string? l, string? r, bool isMultiline = false)
        {
            var lv = isMultiline ? NormalizeMultiline(l) : (l ?? string.Empty).Trim();
            var rv = isMultiline ? NormalizeMultiline(r) : (r ?? string.Empty).Trim();
            var changed = markAllAsChanged
                ? (!string.IsNullOrEmpty(lv) || !string.IsNullOrEmpty(rv))
                : !string.Equals(lv, rv, StringComparison.Ordinal);

            entries.Add(new FieldDiffEntry(
                name,
                string.IsNullOrEmpty(lv) ? "—" : lv,
                string.IsNullOrEmpty(rv) ? "—" : rv,
                changed));
        }

        Add("Item No.", local?.ItemNo, remote?.ItemNo);
        Add("Date", FormatDate(local?.Date), FormatDate(remote?.Date));
        Add("Category", local?.Category, remote?.Category);
        Add("Type", local?.Type, remote?.Type);
        Add("Responsible", local?.Responsible, remote?.Responsible);
        Add("Priority", local?.Priority, remote?.Priority);
        Add("Section", local?.Section, remote?.Section);
        Add("NC / CR Details", local?.Details, remote?.Details, isMultiline: true);
        Add("Changes Made", local?.ChangesMade, remote?.ChangesMade, isMultiline: true);
        Add("To be Actioned By", local?.ToBeActionedBy, remote?.ToBeActionedBy);
        Add("Witnessed Status", local?.WitnessedStatus, remote?.WitnessedStatus);
        Add("Completed Date", FormatDate(local?.CompletedDate), FormatDate(remote?.CompletedDate));
        Add("Signed",
            local is null ? null : SignedInitialsParser.Normalize(local.Signed),
            remote is null ? null : SignedInitialsParser.Normalize(remote.Signed),
            isMultiline: true);

        return entries;
    }

    private static string FormatDate(DateOnly? d) => d.HasValue ? d.Value.ToString("dd/MM/yyyy") : string.Empty;

    private static string NormalizeMultiline(string? value) =>
        (value ?? string.Empty)
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace("\r", "\n", StringComparison.Ordinal)
            .Trim();

    private static int ExtractItemNumericOrder(string? itemNo)
    {
        if (string.IsNullOrWhiteSpace(itemNo))
        {
            return int.MaxValue;
        }

        var idx = itemNo.LastIndexOf('-');
        if (idx >= 0 && int.TryParse(itemNo[(idx + 1)..], out var num))
        {
            return num;
        }

        return int.MaxValue;
    }
}
