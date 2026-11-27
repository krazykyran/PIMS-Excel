using Pims.Core.Models;
using Pims.Core.Services;
using Xunit;

namespace Pims.Tests;

public class NcrCacheDiffCalculatorTests
{
    [Fact]
    public void ComputeDiff_ClassifiesLocalDirty_RemoteOnly_AndConflicts()
    {
        var local = new List<NcrItem>
        {
            MakeItem("SFAT-NCR-100", "Local only detail", "Not Ready", isDirty: true, isNew: false, remoteHash: "hash-old"),
            MakeItem("SFAT-NCR-101", "Conflict local", "Ready", isDirty: true, isNew: false, remoteHash: "hash-base"),
            MakeItem("SFAT-NCR-103", "Brand new local", "Not Ready", isDirty: true, isNew: true, remoteHash: string.Empty),
            MakeItem("SFAT-NCR-104", "In sync detail", "Witnessed", isDirty: false, isNew: false, remoteHash: "hash-104")
        };

        var remote = new List<NcrItem>
        {
            MakeItem("SFAT-NCR-100", "Local only detail", "Not Ready", isDirty: false, isNew: false, remoteHash: "hash-old"), // same content -> wait, local is dirty with same content?
            MakeItem("SFAT-NCR-101", "Conflict remote", "Witnessed", isDirty: false, isNew: false, remoteHash: "hash-remote-changed"),
            MakeItem("SFAT-NCR-102", "Remote only item", "TBC @ SAT", isDirty: false, isNew: false, remoteHash: "hash-102"),
            MakeItem("SFAT-NCR-104", "In sync detail", "Witnessed", isDirty: false, isNew: false, remoteHash: "hash-104")
        };

        // Force local 100 to actually differ from remote so it is LocalModified (not conflict: remote hash matches local.RemoteRowHash)
        local[0].Details = "Edited locally";
        remote[0].Details = "Local only detail";
        remote[0].RemoteRowHash = "hash-old";

        // Ensure 101 is a true conflict: local dirty, remote hash differs from local.RemoteRowHash, fields differ
        local[1].RemoteRowHash = "hash-base";
        remote[1].RemoteRowHash = "hash-remote-changed";

        // Recompute hashes for field comparison consistency on remote snapshots
        remote[0].RemoteRowHash = NcrRowHasher.ComputeHash(remote[0]);
        // Keep local.RemoteRowHash as the "last known remote" for conflict detection
        local[0].RemoteRowHash = remote[0].RemoteRowHash; // same => LocalModified not Conflict

        remote[1].RemoteRowHash = NcrRowHasher.ComputeHash(remote[1]);
        local[1].RemoteRowHash = "hash-base"; // differs from current remote => Conflict

        remote[2].RemoteRowHash = NcrRowHasher.ComputeHash(remote[2]);
        remote[3].RemoteRowHash = NcrRowHasher.ComputeHash(remote[3]);
        local[3].RemoteRowHash = remote[3].RemoteRowHash;

        var report = NcrCacheDiffCalculator.ComputeDiff(local, remote, profileName: "Test Profile");

        Assert.True(report.RemoteCompared);
        Assert.Equal(1, report.ConflictCount);
        Assert.True(report.PushCount >= 2); // 100 modified + 103 new (+ maybe conflict counted separately)
        Assert.Equal(1, report.PullCount);
        Assert.Equal(1, report.InSyncCount);

        Assert.Contains(report.Items, x => x.ItemNo == "SFAT-NCR-100" && x.Kind == CacheDiffKind.LocalModified);
        Assert.Contains(report.Items, x => x.ItemNo == "SFAT-NCR-101" && x.Kind == CacheDiffKind.Conflict);
        Assert.Contains(report.Items, x => x.ItemNo == "SFAT-NCR-102" && x.Kind == CacheDiffKind.RemoteAdded);
        Assert.Contains(report.Items, x => x.ItemNo == "SFAT-NCR-103" && x.Kind == CacheDiffKind.LocalAdded);
        Assert.DoesNotContain(report.Items, x => x.ItemNo == "SFAT-NCR-104");
    }

    [Fact]
    public void ComputeDiff_OfflineMode_OnlyListsDirtyLocalItems()
    {
        var local = new List<NcrItem>
        {
            MakeItem("SFAT-NCR-100", "Dirty", "Not Ready", isDirty: true, isNew: false, remoteHash: "x"),
            MakeItem("SFAT-NCR-101", "Clean", "Witnessed", isDirty: false, isNew: false, remoteHash: "y")
        };

        var report = NcrCacheDiffCalculator.ComputeDiff(local, remoteItems: null, profileName: "Offline", warningMessage: "offline");

        Assert.False(report.RemoteCompared);
        Assert.Equal("offline", report.WarningMessage);
        var only = Assert.Single(report.Items);
        Assert.Equal("SFAT-NCR-100", only.ItemNo);
        Assert.True(only.NeedsPush);
    }

    [Fact]
    public void BuildFieldDiffs_MarksChangedFieldsAndNormalizesSigned()
    {
        var local = MakeItem("SFAT-NCR-100", "A", "Not Ready", false, false, "h");
        local.Signed = "KM_x000D_\nJH";
        var remote = MakeItem("SFAT-NCR-100", "B", "Witnessed", false, false, "h");
        remote.Signed = "KM\nJH";

        var diffs = NcrCacheDiffCalculator.BuildFieldDiffs(local, remote, markAllAsChanged: false);
        Assert.Contains(diffs, d => d.FieldName == "NC / CR Details" && d.IsChanged);
        Assert.Contains(diffs, d => d.FieldName == "Witnessed Status" && d.IsChanged);
        Assert.Contains(diffs, d => d.FieldName == "Signed" && !d.IsChanged);
    }

    private static NcrItem MakeItem(
        string itemNo,
        string details,
        string status,
        bool isDirty,
        bool isNew,
        string remoteHash) => new()
    {
        ItemNo = itemNo,
        Details = details,
        WitnessedStatus = status,
        Section = "Filtration",
        Category = "PLC / SCADA",
        Type = "NC",
        Priority = "Medium",
        Responsible = "SGA",
        ToBeActionedBy = "SGA",
        IsDirty = isDirty,
        IsNew = isNew,
        RemoteRowHash = remoteHash
    };
}
