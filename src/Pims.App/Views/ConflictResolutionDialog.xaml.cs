using Microsoft.UI.Xaml.Controls;
using Pims.Core.Models;

namespace Pims.App.Views;

public sealed class ConflictRowItem
{
    public string ItemNo { get; init; } = string.Empty;
    public string DifferingFieldsText { get; init; } = string.Empty;
    public string LocalSummary { get; init; } = string.Empty;
    public string RemoteSummary { get; init; } = string.Empty;
    public IReadOnlyList<string> Choices { get; } = ["Keep Local", "Take Remote"];
    public string SelectedChoice { get; set; } = "Keep Local";
}

public sealed partial class ConflictResolutionDialog : ContentDialog
{
    private readonly List<ConflictRowItem> _rows;

    public ConflictResolutionDialog(IReadOnlyList<SyncConflict> conflicts)
    {
        InitializeComponent();

        _rows = conflicts.Select(c => new ConflictRowItem
        {
            ItemNo = c.ItemNo,
            DifferingFieldsText = $"Changed fields: {string.Join(", ", c.DifferingFields)}",
            LocalSummary = $"Status: {c.LocalItem.WitnessedStatus}\nAction By: {c.LocalItem.ToBeActionedBy}\nChanges: {Truncate(c.LocalItem.ChangesMade)}",
            RemoteSummary = $"Status: {c.RemoteItem.WitnessedStatus}\nAction By: {c.RemoteItem.ToBeActionedBy}\nChanges: {Truncate(c.RemoteItem.ChangesMade)}"
        }).ToList();

        ConflictsRepeater.ItemsSource = _rows;
    }

    public IReadOnlyDictionary<string, ConflictResolutionChoice> Resolutions =>
        _rows.ToDictionary(
            r => r.ItemNo,
            r => r.SelectedChoice == "Take Remote"
                ? ConflictResolutionChoice.TakeRemote
                : ConflictResolutionChoice.KeepLocal);

    private static string Truncate(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "(empty)";
        return value.Length <= 140 ? value : value[..140] + "...";
    }
}
