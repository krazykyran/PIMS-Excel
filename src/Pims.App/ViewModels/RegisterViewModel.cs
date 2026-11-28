using System.Collections.ObjectModel;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Pims.App.Services;
using Pims.Core.Interfaces;
using Pims.Core.Models;
using Pims.Core.Services;

namespace Pims.App.ViewModels;

public sealed partial class SignatoryChipViewModel : ObservableObject
{
    public string Initials { get; init; } = string.Empty;

    [ObservableProperty]
    private bool _isSelected;
}

public sealed partial class RegisterViewModel : ObservableObject
{
    private readonly ILocalCacheRepository _cache;
    private readonly ISyncService _syncService;
    private readonly AppStateService _state;

    private NcrItem? _originalSnapshot;
    private bool _suppressFilterReload;
    private bool _suppressEditorSideEffects;
    private string? _sortColumn;
    private NcrSortDirection _sortDirection = NcrSortDirection.None;

    public RegisterViewModel(
        ILocalCacheRepository cache,
        ISyncService syncService,
        AppStateService state)
    {
        _cache = cache;
        _syncService = syncService;
        _state = state;
    }

    // Filtered grid items
    public ObservableCollection<NcrItem> Items { get; } = [];

    // Filter choices (first entry is "(All)")
    public ObservableCollection<string> FilterCategories { get; } = [];
    public ObservableCollection<string> FilterTypes { get; } = [];
    public ObservableCollection<string> FilterPriorities { get; } = [];
    public ObservableCollection<string> FilterOwners { get; } = [];
    public ObservableCollection<string> FilterStatuses { get; } = [];
    public ObservableCollection<string> FilterSections { get; } = [];

    // Constrained editor dropdown choices (strictly bound to DropDown / Settings)
    public ObservableCollection<string> EditorCategories { get; } = [];
    public ObservableCollection<string> EditorTypes { get; } = [];
    public ObservableCollection<string> EditorResponsibles { get; } = [];
    public ObservableCollection<string> EditorPriorities { get; } = [];
    public ObservableCollection<string> EditorActionOwners { get; } = [];
    public ObservableCollection<string> EditorStatuses { get; } = [];
    public ObservableCollection<string> KnownSections { get; } = [];

    // Wizard quick-template buttons & signatory chips
    public ObservableCollection<WizardTemplate> DetailsTemplates { get; } = [];
    public ObservableCollection<WizardTemplate> ChangesMadeTemplates { get; } = [];
    public ObservableCollection<SignatoryChipViewModel> SignatoryChips { get; } = [];
    public ObservableCollection<SignatoryPreset> SignatoryPresets { get; } = [];

    // Search & filter state
    [ObservableProperty] private string _searchQuery = string.Empty;
    [ObservableProperty] private string _selectedFilterCategory = "(All)";
    [ObservableProperty] private string _selectedFilterType = "(All)";
    [ObservableProperty] private string _selectedFilterPriority = "(All)";
    [ObservableProperty] private string _selectedFilterOwner = "(All)";
    [ObservableProperty] private string _selectedFilterStatus = "(All)";
    [ObservableProperty] private string _selectedFilterSection = "(All)";
    [ObservableProperty] private bool _onlyOpenFilter;
    [ObservableProperty] private bool _onlyDirtyFilter;
    [ObservableProperty] private string _resultSummary = "0 items";
    [ObservableProperty] private bool _isInspectorOpen = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRegisterListVisible))]
    private bool _isFullEditorOpen;

    public bool IsRegisterListVisible => !IsFullEditorOpen;

    // Selected row & editor fields
    [ObservableProperty] private NcrItem? _selectedItem;
    [ObservableProperty] private bool _hasSelection;
    [ObservableProperty] private bool _hasUnsavedEditorEdits;

    [ObservableProperty] private string _editItemNo = string.Empty;
    [ObservableProperty] private DateTimeOffset? _editDate;
    [ObservableProperty] private string _editCategory = string.Empty;
    [ObservableProperty] private string _editType = string.Empty;
    [ObservableProperty] private string _editResponsible = string.Empty;
    [ObservableProperty] private string _editPriority = string.Empty;
    [ObservableProperty] private string _editSection = string.Empty;
    [ObservableProperty] private string _editDetails = string.Empty;
    [ObservableProperty] private string _editChangesMade = string.Empty;
    [ObservableProperty] private string _editToBeActionedBy = string.Empty;
    [ObservableProperty] private string _editWitnessedStatus = string.Empty;
    [ObservableProperty] private DateTimeOffset? _editCompletedDate;
    [ObservableProperty] private string _editSigned = string.Empty;
    [ObservableProperty] private string _editRowMetaText = string.Empty;

    partial void OnSelectedItemChanged(NcrItem? value)
    {
        LoadIntoEditor(value);
    }

    partial void OnEditWitnessedStatusChanged(string value)
    {
        if (_suppressEditorSideEffects) return;

        HasUnsavedEditorEdits = true;
        if (_state.Preferences.AutoFillCompletedDateOnWitnessed &&
            !EditCompletedDate.HasValue &&
            value is "Witnessed" or "Witnessed / Doc Only")
        {
            EditCompletedDate = new DateTimeOffset(DateTime.Today);
        }
    }

    partial void OnEditDateChanged(DateTimeOffset? value) => MarkEditorTouched();
    partial void OnEditCategoryChanged(string value) => MarkEditorTouched();
    partial void OnEditTypeChanged(string value) => MarkEditorTouched();
    partial void OnEditResponsibleChanged(string value) => MarkEditorTouched();
    partial void OnEditPriorityChanged(string value) => MarkEditorTouched();
    partial void OnEditSectionChanged(string value) => MarkEditorTouched();
    partial void OnEditDetailsChanged(string value) => MarkEditorTouched();
    partial void OnEditChangesMadeChanged(string value) => MarkEditorTouched();
    partial void OnEditToBeActionedByChanged(string value) => MarkEditorTouched();
    partial void OnEditCompletedDateChanged(DateTimeOffset? value) => MarkEditorTouched();
    partial void OnEditSignedChanged(string value)
    {
        MarkEditorTouched();
        RefreshSignatoryChipsSelection();
    }

    private void MarkEditorTouched()
    {
        if (!_suppressEditorSideEffects && HasSelection)
        {
            HasUnsavedEditorEdits = true;
        }
    }

    public async Task InitializeAsync(NcrFilterCriteria? initialFilter = null)
    {
        await ReloadLookupsAndTemplatesAsync();

        if (initialFilter is not null)
        {
            ApplyExternalFilter(initialFilter);
            // Drill-down / external filter replaces prior session sort unless already set by caller.
        }
        else if (_state.RegisterSessionState is { } session)
        {
            ApplyExternalFilter(session.Filter);
            _sortColumn = session.SortDirection == NcrSortDirection.None ? null : session.SortColumn;
            _sortDirection = session.SortDirection;
        }

        await ApplyFiltersAsync();

        if (initialFilter is null &&
            _state.RegisterSessionState?.SelectedItemNo is { Length: > 0 } itemNo)
        {
            SelectedItem = Items.FirstOrDefault(x =>
                string.Equals(x.ItemNo, itemNo, StringComparison.OrdinalIgnoreCase));
        }
    }

    public string? CurrentSortColumn => _sortColumn;

    public NcrSortDirection CurrentSortDirection => _sortDirection;

    public void ApplyExternalFilter(NcrFilterCriteria filter)
    {
        _suppressFilterReload = true;
        try
        {
            SearchQuery = filter.SearchQuery ?? string.Empty;
            SelectedFilterCategory = string.IsNullOrWhiteSpace(filter.Category) ? "(All)" : filter.Category;
            SelectedFilterType = string.IsNullOrWhiteSpace(filter.Type) ? "(All)" : filter.Type;
            SelectedFilterPriority = string.IsNullOrWhiteSpace(filter.Priority) ? "(All)" : filter.Priority;
            SelectedFilterOwner = string.IsNullOrWhiteSpace(filter.ToBeActionedBy) ? "(All)" : filter.ToBeActionedBy;
            SelectedFilterStatus = string.IsNullOrWhiteSpace(filter.WitnessedStatus) ? "(All)" : filter.WitnessedStatus;
            if (!string.IsNullOrWhiteSpace(filter.Section))
            {
                // Dashboard may pass "(Unspecified)" for blank sections — keep it selectable in the filter list.
                if (!FilterSections.Contains(filter.Section))
                {
                    FilterSections.Add(filter.Section);
                }

                SelectedFilterSection = filter.Section;
            }
            else
            {
                SelectedFilterSection = "(All)";
            }

            OnlyOpenFilter = filter.OnlyOpen;
            OnlyDirtyFilter = filter.OnlyDirty;
        }
        finally
        {
            _suppressFilterReload = false;
        }
    }

    public async Task ReloadLookupsAndTemplatesAsync()
    {
        var prevCat = SelectedFilterCategory;
        var prevType = SelectedFilterType;
        var prevPri = SelectedFilterPriority;
        var prevOwner = SelectedFilterOwner;
        var prevStatus = SelectedFilterStatus;
        var prevSec = SelectedFilterSection;
        var prevEditSec = EditSection;

        _suppressFilterReload = true;
        _suppressEditorSideEffects = true;
        try
        {
            var allLookups = await _cache.GetLookupOptionsAsync();
            var enabled = allLookups.Where(x => x.IsEnabled).ToList();

            PopulateChoiceLists(EditorCategories, FilterCategories, enabled.Where(x => x.Field == LookupField.Category).Select(x => x.Value));
            PopulateChoiceLists(EditorTypes, FilterTypes, enabled.Where(x => x.Field == LookupField.Type).Select(x => x.Value));
            PopulateEditorOnly(EditorResponsibles, enabled.Where(x => x.Field == LookupField.Responsible).Select(x => x.Value));
            PopulateChoiceLists(EditorPriorities, FilterPriorities, enabled.Where(x => x.Field == LookupField.Priority).Select(x => x.Value));
            PopulateChoiceLists(EditorActionOwners, FilterOwners, enabled.Where(x => x.Field == LookupField.ToBeActionedBy).Select(x => x.Value));
            PopulateChoiceLists(EditorStatuses, FilterStatuses, enabled.Where(x => x.Field == LookupField.WitnessedStatus).Select(x => x.Value));

            var sections = await _cache.GetDistinctSectionsAsync();
            PopulateChoiceLists(KnownSections, FilterSections, sections);

            SelectedFilterCategory = FilterCategories.Contains(prevCat) ? prevCat : "(All)";
            SelectedFilterType = FilterTypes.Contains(prevType) ? prevType : "(All)";
            SelectedFilterPriority = FilterPriorities.Contains(prevPri) ? prevPri : "(All)";
            SelectedFilterOwner = FilterOwners.Contains(prevOwner) ? prevOwner : "(All)";
            SelectedFilterStatus = FilterStatuses.Contains(prevStatus) ? prevStatus : "(All)";
            if (!string.IsNullOrWhiteSpace(prevSec) &&
                prevSec != "(All)" &&
                !FilterSections.Contains(prevSec))
            {
                FilterSections.Add(prevSec);
            }

            SelectedFilterSection = FilterSections.Contains(prevSec) ? prevSec : "(All)";
            EnsureSectionChoice(prevEditSec);
            EditSection = prevEditSec;

            // Wizard templates
            var templates = await _cache.GetWizardTemplatesAsync();
            DetailsTemplates.Clear();
            ChangesMadeTemplates.Clear();
            foreach (var t in templates)
            {
                if (t.TargetField == WizardTargetField.Details) DetailsTemplates.Add(t);
                else ChangesMadeTemplates.Add(t);
            }

            // Signatory chips & presets
            SignatoryChips.Clear();
            foreach (var sig in enabled.Where(x => x.Field == LookupField.Signatory).Select(x => x.Value))
            {
                SignatoryChips.Add(new SignatoryChipViewModel { Initials = sig });
            }
            RefreshSignatoryChipsSelection();

            SignatoryPresets.Clear();
            foreach (var preset in await _cache.GetSignatoryPresetsAsync())
            {
                SignatoryPresets.Add(preset);
            }
        }
        finally
        {
            _suppressFilterReload = false;
            _suppressEditorSideEffects = false;
        }
    }

    [RelayCommand]
    public async Task ApplyFiltersAsync()
    {
        if (_suppressFilterReload) return;

        var criteria = new NcrFilterCriteria
        {
            SearchQuery = SearchQuery,
            Category = NormalizeFilter(SelectedFilterCategory),
            Type = NormalizeFilter(SelectedFilterType),
            Priority = NormalizeFilter(SelectedFilterPriority),
            ToBeActionedBy = NormalizeFilter(SelectedFilterOwner),
            WitnessedStatus = NormalizeFilter(SelectedFilterStatus),
            Section = NormalizeFilter(SelectedFilterSection),
            OnlyOpen = OnlyOpenFilter,
            OnlyDirty = OnlyDirtyFilter
        };

        var currentItemNo = SelectedItem?.ItemNo;
        var results = await _cache.SearchAndFilterAsync(criteria);
        var sorted = NcrItemSorter.Sort(results, _sortColumn, _sortDirection);

        Items.Clear();
        foreach (var item in sorted)
        {
            Items.Add(item);
        }

        var openCount = sorted.Count(x => x.IsOpen);
        ResultSummary = $"{sorted.Count} items ({openCount} open)";

        if (!string.IsNullOrEmpty(currentItemNo))
        {
            SelectedItem = Items.FirstOrDefault(x => x.ItemNo == currentItemNo);
        }

        if (SelectedItem is null && Items.Count > 0)
        {
            SelectedItem = Items[0];
        }

        PersistSessionState();
    }

    public void SetSort(string? columnKey, NcrSortDirection direction)
    {
        _sortColumn = direction == NcrSortDirection.None ? null : columnKey;
        _sortDirection = direction;

        var currentItemNo = SelectedItem?.ItemNo;
        var sorted = NcrItemSorter.Sort(Items, _sortColumn, _sortDirection);

        Items.Clear();
        foreach (var item in sorted)
        {
            Items.Add(item);
        }

        if (!string.IsNullOrEmpty(currentItemNo))
        {
            SelectedItem = Items.FirstOrDefault(x => x.ItemNo == currentItemNo);
        }

        PersistSessionState();
    }

    private void PersistSessionState()
    {
        _state.RegisterSessionState = new RegisterViewSessionState
        {
            Filter = new NcrFilterCriteria
            {
                SearchQuery = SearchQuery,
                Category = NormalizeFilter(SelectedFilterCategory),
                Type = NormalizeFilter(SelectedFilterType),
                Priority = NormalizeFilter(SelectedFilterPriority),
                ToBeActionedBy = NormalizeFilter(SelectedFilterOwner),
                WitnessedStatus = NormalizeFilter(SelectedFilterStatus),
                Section = NormalizeFilter(SelectedFilterSection),
                OnlyOpen = OnlyOpenFilter,
                OnlyDirty = OnlyDirtyFilter
            },
            SortColumn = _sortColumn,
            SortDirection = _sortDirection,
            SelectedItemNo = SelectedItem?.ItemNo
        };
    }

    [RelayCommand]
    public async Task ClearFiltersAsync()
    {
        _suppressFilterReload = true;
        try
        {
            SearchQuery = string.Empty;
            SelectedFilterCategory = "(All)";
            SelectedFilterType = "(All)";
            SelectedFilterPriority = "(All)";
            SelectedFilterOwner = "(All)";
            SelectedFilterStatus = "(All)";
            SelectedFilterSection = "(All)";
            OnlyOpenFilter = false;
            OnlyDirtyFilter = false;
        }
        finally
        {
            _suppressFilterReload = false;
        }

        await ApplyFiltersAsync();
    }

    [RelayCommand]
    public async Task ApplyQuickPresetAsync(string preset)
    {
        _suppressFilterReload = true;
        try
        {
            SelectedFilterStatus = "(All)";
            SelectedFilterPriority = "(All)";
            OnlyOpenFilter = false;
            OnlyDirtyFilter = false;

            switch (preset)
            {
                case "Open":
                    OnlyOpenFilter = true;
                    break;
                case "Ready":
                    SelectedFilterStatus = "Ready";
                    break;
                case "High":
                    OnlyOpenFilter = true;
                    SelectedFilterPriority = "High";
                    break;
                case "Dirty":
                    OnlyDirtyFilter = true;
                    break;
            }
        }
        finally
        {
            _suppressFilterReload = false;
        }

        await ApplyFiltersAsync();
    }

    [RelayCommand]
    public async Task CreateNewNcrAsync()
    {
        var all = await _cache.GetAllItemsAsync();
        var nextNo = ItemNumberGenerator.NextItemNo(
            all.Select(x => x.ItemNo),
            _state.Preferences.ItemNoPrefix);

        var newItem = new NcrItem
        {
            ItemNo = nextNo,
            Date = DateOnly.FromDateTime(DateTime.Today),
            Category = EditorCategories.FirstOrDefault() ?? "PLC / SCADA",
            Type = EditorTypes.FirstOrDefault() ?? "NC",
            Responsible = EditorResponsibles.FirstOrDefault() ?? "SGA",
            Priority = "Medium",
            Section = string.Empty,
            ToBeActionedBy = EditorActionOwners.FirstOrDefault() ?? "SGA",
            WitnessedStatus = "Not Ready",
            IsNew = true,
            IsDirty = true
        };

        var saved = await _cache.SaveItemLocallyAsync(newItem, markDirty: true);
        await _state.RefreshHeaderStateAsync();
        _state.NotifyDataChanged();

        await ClearFiltersAsync();
        SelectedItem = Items.FirstOrDefault(x => x.ItemNo == saved.ItemNo) ?? saved;
        IsInspectorOpen = true;
        IsFullEditorOpen = true;
        _state.ShowStatus($"Created new item {saved.ItemNo} in local cache (ready for edits & sync).");
    }

    [RelayCommand]
    public void ApplyWizardTemplate(WizardTemplate? template)
    {
        if (template is null || !HasSelection) return;

        var draft = BuildDraftFromEditor();
        var initials = _state.Preferences.UserInitials;
        var dateFormat = _state.Preferences.DateFormat;

        if (template.TargetField == WizardTargetField.Details)
        {
            EditDetails = TemplateExpander.Apply(EditDetails, template, draft, initials, dateFormat);
        }
        else
        {
            EditChangesMade = TemplateExpander.Apply(EditChangesMade, template, draft, initials, dateFormat);
        }

        if (!string.IsNullOrWhiteSpace(template.AutoSetWitnessedStatus))
        {
            EditWitnessedStatus = template.AutoSetWitnessedStatus;
        }

        if (template.AutoSetCompletedDateToday)
        {
            EditCompletedDate = new DateTimeOffset(DateTime.Today);
        }

        HasUnsavedEditorEdits = true;
    }

    [RelayCommand]
    public void ToggleSignatory(SignatoryChipViewModel? chip)
    {
        if (chip is null || !HasSelection) return;
        EditSigned = SignedInitialsParser.Toggle(EditSigned, chip.Initials);
    }

    [RelayCommand]
    public void ApplySignatoryPreset(SignatoryPreset? preset)
    {
        if (preset is null || !HasSelection) return;
        var initials = SignedInitialsParser.Parse(preset.Initials);
        EditSigned = SignedInitialsParser.AddGroup(EditSigned, initials);
    }

    [RelayCommand]
    public void AddMyInitials()
    {
        if (!HasSelection || string.IsNullOrWhiteSpace(_state.Preferences.UserInitials)) return;
        EditSigned = SignedInitialsParser.AddGroup(EditSigned, [_state.Preferences.UserInitials]);
    }

    [RelayCommand]
    public void ClearCompletedDate()
    {
        EditCompletedDate = null;
    }

    [RelayCommand]
    public async Task SaveLocalAsync()
    {
        if (!HasSelection) return;

        var updated = BuildDraftFromEditor();
        var saved = await _cache.SaveItemLocallyAsync(updated, markDirty: true);
        _originalSnapshot = saved.Clone();
        HasUnsavedEditorEdits = false;

        await _state.RefreshHeaderStateAsync();
        await ReloadLookupsAndTemplatesAsync();
        await ApplyFiltersAsync();
        _state.NotifyDataChanged();
        _state.ShowStatus($"Saved {saved.ItemNo}.");
    }

    [RelayCommand]
    public async Task SaveAndSyncAsync()
    {
        await SaveLocalAsync();

        var profile = await _cache.GetActiveConnectionProfileAsync();
        if (profile is null)
        {
            _state.ShowStatus("Saved locally. Configure a connection profile to sync remotely.", isError: false);
            return;
        }

        _state.IsBusy = true;
        try
        {
            var result = await _syncService.PushAsync(profile);
            await _state.RefreshHeaderStateAsync();
            await ApplyFiltersAsync();
            _state.NotifyDataChanged();
            _state.ShowStatus(result.Message, isError: !result.Succeeded);
        }
        finally
        {
            _state.IsBusy = false;
        }
    }

    [RelayCommand]
    public void RevertEditor()
    {
        LoadIntoEditor(_originalSnapshot);
        HasUnsavedEditorEdits = false;
    }

    [RelayCommand]
    public void OpenFullEditor()
    {
        if (HasSelection)
        {
            IsFullEditorOpen = true;
        }
    }

    [RelayCommand]
    public void CloseFullEditor()
    {
        IsFullEditorOpen = false;
    }

    [RelayCommand]
    public void SelectPreviousItem()
    {
        if (SelectedItem is null || Items.Count == 0) return;
        var idx = Items.IndexOf(SelectedItem);
        if (idx > 0)
        {
            SelectedItem = Items[idx - 1];
        }
    }

    [RelayCommand]
    public void SelectNextItem()
    {
        if (SelectedItem is null || Items.Count == 0) return;
        var idx = Items.IndexOf(SelectedItem);
        if (idx >= 0 && idx < Items.Count - 1)
        {
            SelectedItem = Items[idx + 1];
        }
    }

    public string ExportFilteredCsv()
    {
        var sb = new StringBuilder();
        sb.AppendLine("Item No.,Date,Category,Type,Responsible,Priority,Section,NC / CR Details,Changes Made,To be Actioned By,Witnessed Status,Completed Date,Signed");

        static string Csv(string? s)
        {
            var v = (s ?? string.Empty).Replace("\"", "\"\"");
            return $"\"{v}\"";
        }

        foreach (var item in Items)
        {
            sb.AppendLine(string.Join(',',
                Csv(item.ItemNo),
                Csv(item.Date?.ToString("dd/MM/yyyy")),
                Csv(item.Category),
                Csv(item.Type),
                Csv(item.Responsible),
                Csv(item.Priority),
                Csv(item.Section),
                Csv(item.Details),
                Csv(item.ChangesMade),
                Csv(item.ToBeActionedBy),
                Csv(item.WitnessedStatus),
                Csv(item.CompletedDate?.ToString("dd/MM/yyyy")),
                Csv(item.Signed)));
        }

        return sb.ToString();
    }

    private void LoadIntoEditor(NcrItem? item)
    {
        _suppressEditorSideEffects = true;
        try
        {
            _originalSnapshot = item?.Clone();
            HasSelection = item is not null;

            if (item is null)
            {
                EditItemNo = string.Empty;
                EditDate = null;
                EditCategory = string.Empty;
                EditType = string.Empty;
                EditResponsible = string.Empty;
                EditPriority = string.Empty;
                EditSection = string.Empty;
                EditDetails = string.Empty;
                EditChangesMade = string.Empty;
                EditToBeActionedBy = string.Empty;
                EditWitnessedStatus = string.Empty;
                EditCompletedDate = null;
                EditSigned = string.Empty;
                EditRowMetaText = string.Empty;
                HasUnsavedEditorEdits = false;
                RefreshSignatoryChipsSelection();
                return;
            }

            EditItemNo = item.ItemNo;
            EditDate = item.Date.HasValue ? new DateTimeOffset(item.Date.Value.ToDateTime(TimeOnly.MinValue)) : null;
            EditCategory = item.Category;
            EditType = item.Type;
            EditResponsible = item.Responsible;
            EditPriority = item.Priority;
            // Editable ComboBox Text often fails to paint on first load unless the value is also a SelectedItem.
            EnsureSectionChoice(item.Section);
            EditSection = item.Section ?? string.Empty;
            EditDetails = item.Details;
            EditChangesMade = item.ChangesMade;
            EditToBeActionedBy = item.ToBeActionedBy;
            EditWitnessedStatus = item.WitnessedStatus;
            EditCompletedDate = item.CompletedDate.HasValue ? new DateTimeOffset(item.CompletedDate.Value.ToDateTime(TimeOnly.MinValue)) : null;
            EditSigned = SignedInitialsParser.Normalize(item.Signed);

            var rowStr = item.ExcelRowNumber.HasValue ? $"SCADA Row {item.ExcelRowNumber}" : "New local item";
            var dirtyStr = item.IsDirty || item.IsNew ? " • Pending Sync" : " • Synced";
            EditRowMetaText = $"{rowStr}{dirtyStr}";
            HasUnsavedEditorEdits = false;
            RefreshSignatoryChipsSelection();
            ScheduleEditableSectionRefresh(EditSection);
        }
        finally
        {
            _suppressEditorSideEffects = false;
        }
    }

    private void EnsureSectionChoice(string? section)
    {
        if (string.IsNullOrWhiteSpace(section))
        {
            return;
        }

        if (!KnownSections.Any(s => string.Equals(s, section, StringComparison.OrdinalIgnoreCase)))
        {
            KnownSections.Add(section.Trim());
        }
    }

    private void ScheduleEditableSectionRefresh(string section)
    {
        // WinUI editable ComboBox can ignore the initial Text binding until nudged after layout.
        if (string.IsNullOrEmpty(section))
        {
            return;
        }

        var dispatcher = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
        dispatcher?.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (!string.Equals(EditSection, section, StringComparison.Ordinal))
            {
                return;
            }

            _suppressEditorSideEffects = true;
            try
            {
                EnsureSectionChoice(section);
                EditSection = string.Empty;
                EditSection = section;
            }
            finally
            {
                _suppressEditorSideEffects = false;
            }
        });
    }

    private NcrItem BuildDraftFromEditor()
    {
        var baseItem = _originalSnapshot?.Clone() ?? new NcrItem();
        baseItem.ItemNo = EditItemNo.Trim();
        baseItem.Date = EditDate.HasValue ? DateOnly.FromDateTime(EditDate.Value.DateTime) : null;
        baseItem.Category = EditCategory ?? string.Empty;
        baseItem.Type = EditType ?? string.Empty;
        baseItem.Responsible = EditResponsible ?? string.Empty;
        baseItem.Priority = EditPriority ?? string.Empty;
        baseItem.Section = (EditSection ?? string.Empty).Trim();
        baseItem.Details = (EditDetails ?? string.Empty).Trim();
        baseItem.ChangesMade = (EditChangesMade ?? string.Empty).Trim();
        baseItem.ToBeActionedBy = EditToBeActionedBy ?? string.Empty;
        baseItem.WitnessedStatus = EditWitnessedStatus ?? string.Empty;
        baseItem.CompletedDate = EditCompletedDate.HasValue ? DateOnly.FromDateTime(EditCompletedDate.Value.DateTime) : null;
        baseItem.Signed = SignedInitialsParser.Normalize(EditSigned);
        return baseItem;
    }

    private void RefreshSignatoryChipsSelection()
    {
        var active = new HashSet<string>(SignedInitialsParser.Parse(EditSigned), StringComparer.OrdinalIgnoreCase);
        foreach (var chip in SignatoryChips)
        {
            chip.IsSelected = active.Contains(chip.Initials);
        }
    }

    private static void PopulateChoiceLists(ObservableCollection<string> editorList, ObservableCollection<string> filterList, IEnumerable<string> values)
    {
        var distinct = values.Where(v => !string.IsNullOrWhiteSpace(v)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        editorList.Clear();
        filterList.Clear();
        filterList.Add("(All)");
        foreach (var v in distinct)
        {
            editorList.Add(v);
            filterList.Add(v);
        }
    }

    private static void PopulateEditorOnly(ObservableCollection<string> editorList, IEnumerable<string> values)
    {
        editorList.Clear();
        foreach (var v in values.Where(v => !string.IsNullOrWhiteSpace(v)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            editorList.Add(v);
        }
    }

    private static string? NormalizeFilter(string? value) =>
        string.IsNullOrWhiteSpace(value) || value == "(All)" ? null : value;
}
