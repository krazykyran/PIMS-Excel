using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Pims.App.Services;
using Pims.Core.Interfaces;
using Pims.Core.Models;

namespace Pims.App.ViewModels;

public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly ILocalCacheRepository _cache;
    private readonly IRemoteDataProviderFactory _providerFactory;
    private readonly AppStateService _state;
    private readonly AppSettingsStore _appSettings;

    public SettingsViewModel(
        ILocalCacheRepository cache,
        IRemoteDataProviderFactory providerFactory,
        AppStateService state,
        AppSettingsStore appSettings)
    {
        _cache = cache;
        _providerFactory = providerFactory;
        _state = state;
        _appSettings = appSettings;
    }

    // User preferences
    [ObservableProperty] private string _userInitials = string.Empty;
    [ObservableProperty] private string _displayName = string.Empty;
    [ObservableProperty] private string _dateFormat = "dd/MM/yyyy";
    [ObservableProperty] private string _itemNoPrefix = "SFAT-NCR-";
    [ObservableProperty] private string _startupPage = "Register";
    [ObservableProperty] private string _selectedTheme = "Default";
    [ObservableProperty] private bool _strictDropdownEnforcement = true;
    [ObservableProperty] private bool _autoFillCompletedDateOnWitnessed = true;
    [ObservableProperty] private bool _isPreferencesDirty;
    private bool _suppressPreferencesDirty;
    private PreferencesBaseline _preferencesBaseline = new(
        string.Empty, string.Empty, "dd/MM/yyyy", "SFAT-NCR-", "Register", "Default", true, true);

    private sealed record PreferencesBaseline(
        string UserInitials,
        string DisplayName,
        string DateFormat,
        string ItemNoPrefix,
        string StartupPage,
        string Theme,
        bool StrictDropdownEnforcement,
        bool AutoFillCompletedDateOnWitnessed);

    public IReadOnlyList<string> StartupPages { get; } = ["Dashboard", "Register", "Connections"];
    public IReadOnlyList<string> ThemeOptions { get; } = ["Default", "Light", "Dark"];

    // Lookup options management (draft until Save Choices)
    public IReadOnlyList<LookupField> LookupFields { get; } = Enum.GetValues<LookupField>();
    [ObservableProperty] private LookupField _selectedLookupField = LookupField.WitnessedStatus;
    [ObservableProperty] private string _newLookupValue = string.Empty;
    [ObservableProperty] private LookupOption? _selectedLookupOption;
    [ObservableProperty] private bool _isLookupDirty;
    public ObservableCollection<LookupOption> CurrentLookupOptions { get; } = [];
    private readonly List<LookupOptionBaseline> _lookupBaseline = [];
    private readonly HashSet<int> _pendingLookupDeletes = [];

    private sealed record LookupOptionBaseline(int Id, string Value, int DisplayOrder);

    // Signatory presets management (draft until Save Presets)
    public ObservableCollection<SignatoryPreset> SignatoryPresets { get; } = [];
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedSignatoryPreset))]
    private SignatoryPreset? _selectedSignatoryPreset;

    [ObservableProperty] private string _editPresetName = string.Empty;
    [ObservableProperty] private string _editPresetInitials = string.Empty;
    [ObservableProperty] private bool _isSignatoryDirty;
    private readonly List<SignatoryPresetBaseline> _signatoryBaseline = [];
    private readonly HashSet<int> _pendingSignatoryDeletes = [];
    private bool _suppressSignatoryDirty;

    private sealed record SignatoryPresetBaseline(int Id, string Name, string Initials, int DisplayOrder);

    public bool HasSelectedSignatoryPreset => SelectedSignatoryPreset is not null;

    // Wizard template manager (draft until Save Templates)
    public ObservableCollection<WizardTemplate> WizardTemplates { get; } = [];
    public ObservableCollection<string> WitnessedStatusChoices { get; } = [];
    public IReadOnlyList<WizardInsertMode> InsertModes { get; } = [WizardInsertMode.Replace, WizardInsertMode.Append, WizardInsertMode.Prepend];

    [ObservableProperty] private WizardTemplate? _selectedTemplate;
    [ObservableProperty] private string _editTemplateName = string.Empty;
    [ObservableProperty] private string _editTemplateDescription = string.Empty;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEditTargetDetails))]
    [NotifyPropertyChangedFor(nameof(IsEditTargetChangesMade))]
    private WizardTargetField _editTemplateTarget = WizardTargetField.ChangesMade;
    [ObservableProperty] private WizardInsertMode _editTemplateInsertMode = WizardInsertMode.Append;
    [ObservableProperty] private string _editTemplateText = string.Empty;
    [ObservableProperty] private string _editTemplateAutoStatus = string.Empty;
    [ObservableProperty] private bool _editTemplateAutoDate;
    [ObservableProperty] private bool _isWizardDirty;
    private readonly List<WizardTemplateBaseline> _wizardBaseline = [];
    private readonly HashSet<int> _pendingWizardDeletes = [];
    private bool _suppressWizardDirty;

    private sealed record WizardTemplateBaseline(
        int Id,
        string Name,
        string Description,
        WizardTargetField TargetField,
        WizardInsertMode InsertMode,
        string TemplateText,
        string? AutoSetWitnessedStatus,
        bool AutoSetCompletedDateToday,
        int DisplayOrder);

    public bool IsEditTargetDetails
    {
        get => EditTemplateTarget == WizardTargetField.Details;
        set
        {
            if (value)
            {
                EditTemplateTarget = WizardTargetField.Details;
            }
        }
    }

    public bool IsEditTargetChangesMade
    {
        get => EditTemplateTarget == WizardTargetField.ChangesMade;
        set
        {
            if (value)
            {
                EditTemplateTarget = WizardTargetField.ChangesMade;
            }
        }
    }

    partial void OnEditTemplateTargetChanged(WizardTargetField value)
    {
        if (SelectedTemplate is null || SelectedTemplate.TargetField == value)
        {
            return;
        }

        SelectedTemplate.TargetField = value;
        SelectedTemplate.DisplayOrder = WizardTemplates.Count(t =>
            t.TargetField == value && !ReferenceEquals(t, SelectedTemplate)) + 1;
        SortWizardTemplatesInPlace(SelectedTemplate);
        if (!_suppressWizardDirty)
        {
            RecalculateWizardDirty();
        }
    }

    partial void OnSelectedLookupFieldChanged(LookupField value)
    {
        if (IsLookupDirty)
        {
            _state.ShowStatus("Discarded unsaved choice-list edits for the previous field.");
        }

        PushCurrentLookupToRemoteCommand.NotifyCanExecuteChanged();
        PullCurrentLookupFromRemoteCommand.NotifyCanExecuteChanged();
        _ = LoadLookupFieldAsync(value);
    }

    partial void OnSelectedLookupOptionChanged(LookupOption? value)
    {
        NotifyLookupReorderCommands();
    }

    partial void OnIsLookupDirtyChanged(bool value)
    {
        SaveLookupChoicesCommand.NotifyCanExecuteChanged();
        RevertLookupChoicesCommand.NotifyCanExecuteChanged();
        PushCurrentLookupToRemoteCommand.NotifyCanExecuteChanged();
        PullCurrentLookupFromRemoteCommand.NotifyCanExecuteChanged();
    }

    partial void OnIsSignatoryDirtyChanged(bool value)
    {
        SaveSignatoryPresetsCommand.NotifyCanExecuteChanged();
        RevertSignatoryPresetsCommand.NotifyCanExecuteChanged();
    }

    partial void OnIsWizardDirtyChanged(bool value)
    {
        SaveWizardTemplatesCommand.NotifyCanExecuteChanged();
        RevertWizardTemplatesCommand.NotifyCanExecuteChanged();
    }

    partial void OnSelectedSignatoryPresetChanging(SignatoryPreset? value)
    {
        if (!_suppressSignatoryDirty)
        {
            FlushPresetEditorToSelected();
        }
    }

    partial void OnSelectedSignatoryPresetChanged(SignatoryPreset? value)
    {
        NotifyPresetReorderCommands();
        _suppressSignatoryDirty = true;
        try
        {
            if (value is null)
            {
                EditPresetName = string.Empty;
                EditPresetInitials = string.Empty;
                return;
            }

            EditPresetName = value.Name;
            EditPresetInitials = value.Initials;
        }
        finally
        {
            _suppressSignatoryDirty = false;
        }
    }

    partial void OnEditPresetNameChanged(string value)
    {
        if (_suppressSignatoryDirty)
        {
            return;
        }

        if (SelectedSignatoryPreset is not null)
        {
            SelectedSignatoryPreset.Name = value;
        }

        RecalculateSignatoryDirty();
    }

    partial void OnEditPresetInitialsChanged(string value)
    {
        if (_suppressSignatoryDirty)
        {
            return;
        }

        if (SelectedSignatoryPreset is not null)
        {
            SelectedSignatoryPreset.Initials = value;
        }

        RecalculateSignatoryDirty();
    }

    partial void OnSelectedTemplateChanging(WizardTemplate? value)
    {
        if (!_suppressWizardDirty)
        {
            FlushTemplateEditorToSelected();
        }
    }

    partial void OnSelectedTemplateChanged(WizardTemplate? value)
    {
        NotifyTemplateReorderCommands();
        _suppressWizardDirty = true;
        try
        {
            if (value is null)
            {
                return;
            }

            EditTemplateName = value.Name;
            EditTemplateDescription = value.Description;
            EditTemplateTarget = value.TargetField;
            EditTemplateInsertMode = value.InsertMode;
            EditTemplateText = value.TemplateText;
            EditTemplateAutoStatus = value.AutoSetWitnessedStatus ?? string.Empty;
            EnsureWitnessedStatusChoice(EditTemplateAutoStatus);
            EditTemplateAutoDate = value.AutoSetCompletedDateToday;
        }
        finally
        {
            _suppressWizardDirty = false;
        }
    }

    partial void OnEditTemplateNameChanged(string value)
    {
        if (_suppressWizardDirty || SelectedTemplate is null)
        {
            return;
        }

        SelectedTemplate.Name = value;
        RecalculateWizardDirty();
    }

    partial void OnEditTemplateDescriptionChanged(string value)
    {
        if (_suppressWizardDirty || SelectedTemplate is null)
        {
            return;
        }

        SelectedTemplate.Description = value;
        RecalculateWizardDirty();
    }

    partial void OnEditTemplateInsertModeChanged(WizardInsertMode value)
    {
        if (_suppressWizardDirty || SelectedTemplate is null)
        {
            return;
        }

        SelectedTemplate.InsertMode = value;
        RecalculateWizardDirty();
    }

    partial void OnEditTemplateTextChanged(string value)
    {
        if (_suppressWizardDirty || SelectedTemplate is null)
        {
            return;
        }

        SelectedTemplate.TemplateText = value;
        RecalculateWizardDirty();
    }

    partial void OnEditTemplateAutoStatusChanged(string value)
    {
        if (_suppressWizardDirty || SelectedTemplate is null)
        {
            return;
        }

        SelectedTemplate.AutoSetWitnessedStatus = string.IsNullOrWhiteSpace(value) ? null : value;
        RecalculateWizardDirty();
    }

    partial void OnEditTemplateAutoDateChanged(bool value)
    {
        if (_suppressWizardDirty || SelectedTemplate is null)
        {
            return;
        }

        SelectedTemplate.AutoSetCompletedDateToday = value;
        RecalculateWizardDirty();
    }

    partial void OnIsPreferencesDirtyChanged(bool value) =>
        SavePreferencesCommand.NotifyCanExecuteChanged();

    partial void OnUserInitialsChanged(string value) => RecalculatePreferencesDirty();
    partial void OnDisplayNameChanged(string value) => RecalculatePreferencesDirty();
    partial void OnDateFormatChanged(string value) => RecalculatePreferencesDirty();
    partial void OnItemNoPrefixChanged(string value) => RecalculatePreferencesDirty();
    partial void OnStartupPageChanged(string value) => RecalculatePreferencesDirty();
    partial void OnSelectedThemeChanged(string value) => RecalculatePreferencesDirty();
    partial void OnStrictDropdownEnforcementChanged(bool value) => RecalculatePreferencesDirty();
    partial void OnAutoFillCompletedDateOnWitnessedChanged(bool value) => RecalculatePreferencesDirty();

    [RelayCommand]
    public async Task LoadAsync()
    {
        LoadPreferencesFromStore();

        await LoadLookupFieldAsync(SelectedLookupField);
        await LoadWitnessedStatusChoicesAsync();
        await LoadPresetsAsync();
        await LoadTemplatesAsync();
    }

    private bool CanSavePreferences() => IsPreferencesDirty;

    [RelayCommand(CanExecute = nameof(CanSavePreferences))]
    public async Task SavePreferencesAsync()
    {
        if (string.IsNullOrWhiteSpace(UserInitials))
        {
            _state.ShowStatus("Enter User Initials before saving preferences.", isError: true);
            return;
        }

        await _appSettings.SavePreferencesAsync(
            UserInitials,
            DisplayName,
            DateFormat,
            ItemNoPrefix,
            StartupPage,
            SelectedTheme,
            StrictDropdownEnforcement,
            AutoFillCompletedDateOnWitnessed);

        CapturePreferencesBaseline();
        await _state.RefreshHeaderStateAsync();
        _state.NotifyThemeChanged(SelectedTheme);
        _state.ShowStatus("Saved application settings.");
    }

    [RelayCommand]
    public async Task ResetOperatorSetupAsync()
    {
        await _appSettings.ResetOperatorSetupAsync();
        _suppressPreferencesDirty = true;
        try
        {
            UserInitials = string.Empty;
            DisplayName = string.Empty;
        }
        finally
        {
            _suppressPreferencesDirty = false;
        }

        await _state.RefreshHeaderStateAsync();
        _state.ShowStatus("Operator setup reset — enter your name and initials.");

        if (global::Pims.App.App.MainWindowInstance is { } mainWindow)
        {
            await mainWindow.ShowWelcomeSetupAsync();
            LoadPreferencesFromStore();
        }
        else
        {
            CapturePreferencesBaseline();
            RecalculatePreferencesDirty();
        }
    }

    private void LoadPreferencesFromStore()
    {
        var prefs = _appSettings.Current;
        _suppressPreferencesDirty = true;
        try
        {
            UserInitials = prefs.UserInitials;
            DisplayName = prefs.DisplayName;
            DateFormat = prefs.DateFormat;
            ItemNoPrefix = prefs.ItemNoPrefix;
            StartupPage = prefs.StartupPage;
            SelectedTheme = prefs.Theme;
            StrictDropdownEnforcement = prefs.StrictDropdownEnforcement;
            AutoFillCompletedDateOnWitnessed = prefs.AutoFillCompletedDateOnWitnessed;
        }
        finally
        {
            _suppressPreferencesDirty = false;
        }

        CapturePreferencesBaseline();
    }

    private void CapturePreferencesBaseline()
    {
        _preferencesBaseline = new PreferencesBaseline(
            UserInitials,
            DisplayName,
            DateFormat,
            ItemNoPrefix,
            StartupPage,
            SelectedTheme,
            StrictDropdownEnforcement,
            AutoFillCompletedDateOnWitnessed);
        IsPreferencesDirty = false;
    }

    private void RecalculatePreferencesDirty()
    {
        if (_suppressPreferencesDirty)
        {
            return;
        }

        IsPreferencesDirty =
            !string.Equals(UserInitials, _preferencesBaseline.UserInitials, StringComparison.Ordinal) ||
            !string.Equals(DisplayName, _preferencesBaseline.DisplayName, StringComparison.Ordinal) ||
            !string.Equals(DateFormat, _preferencesBaseline.DateFormat, StringComparison.Ordinal) ||
            !string.Equals(ItemNoPrefix, _preferencesBaseline.ItemNoPrefix, StringComparison.Ordinal) ||
            !string.Equals(StartupPage, _preferencesBaseline.StartupPage, StringComparison.Ordinal) ||
            !string.Equals(SelectedTheme, _preferencesBaseline.Theme, StringComparison.Ordinal) ||
            StrictDropdownEnforcement != _preferencesBaseline.StrictDropdownEnforcement ||
            AutoFillCompletedDateOnWitnessed != _preferencesBaseline.AutoFillCompletedDateOnWitnessed;
    }

    [RelayCommand]
    public void AddLookupOption()
    {
        if (string.IsNullOrWhiteSpace(NewLookupValue))
        {
            return;
        }

        var value = NewLookupValue.Trim();
        if (CurrentLookupOptions.Any(o => string.Equals(o.Value, value, StringComparison.OrdinalIgnoreCase)))
        {
            _state.ShowStatus($"'{value}' already exists in {SelectedLookupField}.", isError: true);
            return;
        }

        var selectedIndex = SelectedLookupOption is null
            ? -1
            : CurrentLookupOptions.IndexOf(SelectedLookupOption);
        var insertIndex = selectedIndex >= 0 ? selectedIndex + 1 : CurrentLookupOptions.Count;

        var newOption = new LookupOption
        {
            Field = SelectedLookupField,
            Value = value,
            DisplayOrder = insertIndex + 1,
            IsFromRemote = false,
            IsEnabled = true
        };

        CurrentLookupOptions.Insert(insertIndex, newOption);
        RenumberLookupDisplayOrders();
        SelectedLookupOption = newOption;
        NewLookupValue = string.Empty;
        RecalculateLookupDirty();
        _state.ShowStatus($"Draft added '{value}' — click Save Choices to persist.");
    }

    [RelayCommand]
    public void DeleteLookupOption(LookupOption? option)
    {
        if (option is null)
        {
            return;
        }

        if (option.Id > 0)
        {
            _pendingLookupDeletes.Add(option.Id);
        }

        var index = CurrentLookupOptions.IndexOf(option);
        CurrentLookupOptions.Remove(option);
        RenumberLookupDisplayOrders();
        SelectedLookupOption = CurrentLookupOptions.ElementAtOrDefault(Math.Max(0, index - 1))
            ?? CurrentLookupOptions.FirstOrDefault();
        RecalculateLookupDirty();
    }

    /// <summary>
    /// Applies an in-list rename to the draft (not persisted until Save Choices).
    /// Returns false when the proposed value is rejected (caller should restore the text box).
    /// </summary>
    public bool ApplyLookupOptionEdit(LookupOption option, string proposedValue)
    {
        var trimmed = proposedValue?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            _state.ShowStatus("Choice value cannot be empty.", isError: true);
            RestoreLookupOptionValue(option);
            RecalculateLookupDirty();
            return false;
        }

        var duplicate = CurrentLookupOptions.Any(o =>
            !ReferenceEquals(o, option) &&
            string.Equals(o.Value.Trim(), trimmed, StringComparison.OrdinalIgnoreCase));
        if (duplicate)
        {
            _state.ShowStatus($"'{trimmed}' already exists in {SelectedLookupField}.", isError: true);
            RestoreLookupOptionValue(option);
            RecalculateLookupDirty();
            return false;
        }

        option.Value = trimmed;
        RecalculateLookupDirty();
        return true;
    }

    private void RestoreLookupOptionValue(LookupOption option)
    {
        if (option.Id <= 0)
        {
            return;
        }

        var baseline = _lookupBaseline.FirstOrDefault(b => b.Id == option.Id);
        if (baseline is not null)
        {
            option.Value = baseline.Value;
        }
    }

    [RelayCommand(CanExecute = nameof(CanMoveSelectedLookupUp))]
    public void MoveSelectedLookupUp() => MoveSelectedLookup(-1);

    [RelayCommand(CanExecute = nameof(CanMoveSelectedLookupDown))]
    public void MoveSelectedLookupDown() => MoveSelectedLookup(1);

    private bool CanMoveSelectedLookupUp() => CanMoveSelectedLookup(-1);

    private bool CanMoveSelectedLookupDown() => CanMoveSelectedLookup(1);

    private bool CanMoveSelectedLookup(int delta)
    {
        if (SelectedLookupOption is null)
        {
            return false;
        }

        var index = CurrentLookupOptions.IndexOf(SelectedLookupOption);
        var newIndex = index + delta;
        return index >= 0 && newIndex >= 0 && newIndex < CurrentLookupOptions.Count;
    }

    private void MoveSelectedLookup(int delta)
    {
        if (SelectedLookupOption is null)
        {
            return;
        }

        var index = CurrentLookupOptions.IndexOf(SelectedLookupOption);
        var newIndex = index + delta;
        if (index < 0 || newIndex < 0 || newIndex >= CurrentLookupOptions.Count)
        {
            return;
        }

        CurrentLookupOptions.Move(index, newIndex);
        RenumberLookupDisplayOrders();
        SelectedLookupOption = CurrentLookupOptions[newIndex];
        RecalculateLookupDirty();
        NotifyLookupReorderCommands();
    }

    private void NotifyLookupReorderCommands()
    {
        MoveSelectedLookupUpCommand.NotifyCanExecuteChanged();
        MoveSelectedLookupDownCommand.NotifyCanExecuteChanged();
    }

    private bool CanSaveOrRevertLookupChoices() => IsLookupDirty;

    [RelayCommand(CanExecute = nameof(CanSaveOrRevertLookupChoices))]
    public async Task SaveLookupChoicesAsync()
    {
        try
        {
            if (CurrentLookupOptions.Any(o => string.IsNullOrWhiteSpace(o.Value)))
            {
                _state.ShowStatus("Every choice must have a non-empty value before saving.", isError: true);
                return;
            }

            var duplicates = CurrentLookupOptions
                .GroupBy(o => o.Value.Trim(), StringComparer.OrdinalIgnoreCase)
                .Where(g => g.Count() > 1)
                .Select(g => g.Key)
                .ToList();
            if (duplicates.Count > 0)
            {
                _state.ShowStatus($"Duplicate choices: {string.Join(", ", duplicates)}.", isError: true);
                return;
            }

            foreach (var id in _pendingLookupDeletes.ToList())
            {
                await _cache.DeleteLookupOptionAsync(id);
            }

            RenumberLookupDisplayOrders();
            foreach (var option in CurrentLookupOptions)
            {
                option.Field = SelectedLookupField;
                option.Value = option.Value.Trim();
                await _cache.SaveLookupOptionAsync(option);
            }

            await LoadLookupFieldAsync(SelectedLookupField);
            if (SelectedLookupField == LookupField.WitnessedStatus)
            {
                await LoadWitnessedStatusChoicesAsync();
            }

            _state.NotifyDataChanged();
            _state.ShowStatus($"Saved {CurrentLookupOptions.Count} '{SelectedLookupField}' choices.");
        }
        catch (Exception ex)
        {
            _state.ShowStatus($"Failed to save choices: {ex.Message}", isError: true);
        }
    }

    [RelayCommand(CanExecute = nameof(CanSaveOrRevertLookupChoices))]
    public async Task RevertLookupChoicesAsync()
    {
        await LoadLookupFieldAsync(SelectedLookupField);
        _state.ShowStatus($"Reverted '{SelectedLookupField}' choices to last saved values.");
    }

    private bool CanPushOrPullLookup() =>
        !IsLookupDirty &&
        SelectedLookupField is not (LookupField.Signatory or LookupField.Section);

    [RelayCommand(CanExecute = nameof(CanPushOrPullLookup))]
    public async Task PushCurrentLookupToRemoteAsync()
    {
        var profile = await _cache.GetActiveConnectionProfileAsync();
        if (profile is null)
        {
            _state.ShowStatus("No active connection profile configured.", isError: true);
            return;
        }

        _state.IsBusy = true;
        try
        {
            var provider = _providerFactory.GetProvider(profile.ProviderType);
            var values = CurrentLookupOptions.Where(x => x.IsEnabled).Select(x => x.Value).ToList();
            await provider.WriteLookupsAsync(profile, SelectedLookupField, values);
            _state.ShowStatus($"Pushed {values.Count} '{SelectedLookupField}' choices to {profile.Name}.");
        }
        catch (Exception ex)
        {
            _state.ShowStatus($"Failed to push lookup list: {ex.Message}", isError: true);
        }
        finally
        {
            _state.IsBusy = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanPushOrPullLookup))]
    public async Task PullCurrentLookupFromRemoteAsync()
    {
        if (IsLookupDirty)
        {
            _state.ShowStatus("Save or revert choice-list edits before pulling.", isError: true);
            return;
        }

        var profile = await _cache.GetActiveConnectionProfileAsync();
        if (profile is null)
        {
            _state.ShowStatus("No active connection profile configured.", isError: true);
            return;
        }

        _state.IsBusy = true;
        try
        {
            var provider = _providerFactory.GetProvider(profile.ProviderType);
            var remote = await provider.ReadLookupsAsync(profile);
            if (!remote.TryGetValue(SelectedLookupField, out var values) || values.Count == 0)
            {
                _state.ShowStatus($"No remote choices found for '{SelectedLookupField}' on {profile.Name}.", isError: true);
                return;
            }

            await _cache.SyncRemoteLookupsAsync(
                new Dictionary<LookupField, IReadOnlyList<string>> { [SelectedLookupField] = values });

            await LoadLookupFieldAsync(SelectedLookupField);
            if (SelectedLookupField == LookupField.WitnessedStatus)
            {
                await LoadWitnessedStatusChoicesAsync();
            }

            _state.NotifyDataChanged();
            _state.ShowStatus($"Pulled {values.Count} '{SelectedLookupField}' choices from {profile.Name}.");
        }
        catch (Exception ex)
        {
            _state.ShowStatus($"Failed to pull lookup list: {ex.Message}", isError: true);
        }
        finally
        {
            _state.IsBusy = false;
        }
    }

    [RelayCommand]
    public void AddSignatoryPreset()
    {
        FlushPresetEditorToSelected();

        var selectedIndex = SelectedSignatoryPreset is null
            ? -1
            : SignatoryPresets.IndexOf(SelectedSignatoryPreset);
        var insertIndex = selectedIndex >= 0 ? selectedIndex + 1 : SignatoryPresets.Count;

        var preset = new SignatoryPreset
        {
            Name = "New Preset",
            Initials = string.Empty,
            DisplayOrder = insertIndex + 1
        };

        SignatoryPresets.Insert(insertIndex, preset);
        RenumberSignatoryDisplayOrders();
        SelectedSignatoryPreset = preset;
        RecalculateSignatoryDirty();
        _state.ShowStatus("Draft preset added — click Save Presets to persist.");
    }

    [RelayCommand]
    public void DeleteSignatoryPreset(SignatoryPreset? preset)
    {
        if (preset is null)
        {
            return;
        }

        if (preset.Id > 0)
        {
            _pendingSignatoryDeletes.Add(preset.Id);
        }

        var index = SignatoryPresets.IndexOf(preset);
        SignatoryPresets.Remove(preset);
        RenumberSignatoryDisplayOrders();
        SelectedSignatoryPreset = SignatoryPresets.ElementAtOrDefault(Math.Max(0, index - 1))
            ?? SignatoryPresets.FirstOrDefault();
        RecalculateSignatoryDirty();
    }

    [RelayCommand]
    public void DeleteSelectedSignatoryPreset() => DeleteSignatoryPreset(SelectedSignatoryPreset);

    [RelayCommand]
    public void DeleteSelectedLookupOption() => DeleteLookupOption(SelectedLookupOption);

    [RelayCommand(CanExecute = nameof(CanMoveSelectedPresetUp))]
    public void MoveSelectedPresetUp() => MoveSelectedPreset(-1);

    [RelayCommand(CanExecute = nameof(CanMoveSelectedPresetDown))]
    public void MoveSelectedPresetDown() => MoveSelectedPreset(1);

    private bool CanMoveSelectedPresetUp() => CanMoveSelectedPreset(-1);

    private bool CanMoveSelectedPresetDown() => CanMoveSelectedPreset(1);

    private bool CanMoveSelectedPreset(int delta)
    {
        if (SelectedSignatoryPreset is null)
        {
            return false;
        }

        var index = SignatoryPresets.IndexOf(SelectedSignatoryPreset);
        var newIndex = index + delta;
        return index >= 0 && newIndex >= 0 && newIndex < SignatoryPresets.Count;
    }

    private void MoveSelectedPreset(int delta)
    {
        if (SelectedSignatoryPreset is null)
        {
            return;
        }

        FlushPresetEditorToSelected();
        var index = SignatoryPresets.IndexOf(SelectedSignatoryPreset);
        var newIndex = index + delta;
        if (index < 0 || newIndex < 0 || newIndex >= SignatoryPresets.Count)
        {
            return;
        }

        SignatoryPresets.Move(index, newIndex);
        RenumberSignatoryDisplayOrders();
        SelectedSignatoryPreset = SignatoryPresets[newIndex];
        RecalculateSignatoryDirty();
        NotifyPresetReorderCommands();
    }

    private void NotifyPresetReorderCommands()
    {
        MoveSelectedPresetUpCommand.NotifyCanExecuteChanged();
        MoveSelectedPresetDownCommand.NotifyCanExecuteChanged();
    }

    private bool CanSaveOrRevertSignatory() => IsSignatoryDirty;

    [RelayCommand(CanExecute = nameof(CanSaveOrRevertSignatory))]
    public async Task SaveSignatoryPresetsAsync()
    {
        try
        {
            FlushPresetEditorToSelected();

            if (SignatoryPresets.Any(p => string.IsNullOrWhiteSpace(p.Name)))
            {
                _state.ShowStatus("Every preset must have a non-empty name before saving.", isError: true);
                return;
            }

            foreach (var id in _pendingSignatoryDeletes.ToList())
            {
                await _cache.DeleteSignatoryPresetAsync(id);
            }

            RenumberSignatoryDisplayOrders();
            foreach (var preset in SignatoryPresets)
            {
                preset.Name = preset.Name.Trim();
                preset.Initials = preset.Initials?.Trim() ?? string.Empty;
                await _cache.SaveSignatoryPresetAsync(preset);
            }

            var preferId = SelectedSignatoryPreset?.Id;
            await LoadPresetsAsync(preferId: preferId is > 0 ? preferId : null);
            _state.NotifyDataChanged();
            _state.ShowStatus($"Saved {SignatoryPresets.Count} signatory presets.");
        }
        catch (Exception ex)
        {
            _state.ShowStatus($"Failed to save presets: {ex.Message}", isError: true);
        }
    }

    [RelayCommand(CanExecute = nameof(CanSaveOrRevertSignatory))]
    public async Task RevertSignatoryPresetsAsync()
    {
        await LoadPresetsAsync();
        _state.ShowStatus("Reverted signatory presets to last saved values.");
    }

    [RelayCommand]
    public void CreateNewTemplate()
    {
        FlushTemplateEditorToSelected();

        var selectedIndex = SelectedTemplate is null ? -1 : WizardTemplates.IndexOf(SelectedTemplate);
        var insertIndex = selectedIndex >= 0 ? selectedIndex + 1 : WizardTemplates.Count;
        var after = selectedIndex >= 0 ? WizardTemplates[selectedIndex] : null;

        var t = new WizardTemplate
        {
            Name = "New Quick Template",
            Description = string.Empty,
            TargetField = after?.TargetField ?? WizardTargetField.ChangesMade,
            InsertMode = WizardInsertMode.Append,
            TemplateText = "{Date} {Initials}: [Enter update here]",
            DisplayOrder = after is null ? WizardTemplates.Count + 1 : after.DisplayOrder + 1,
            IsBuiltIn = false
        };
        WizardTemplates.Insert(insertIndex, t);
        SortWizardTemplatesInPlace(t);
        RecalculateWizardDirty();
        _state.ShowStatus("Draft template added — click Save Templates to persist.");
    }

    private bool CanSaveOrRevertWizard() => IsWizardDirty;

    [RelayCommand(CanExecute = nameof(CanSaveOrRevertWizard))]
    public async Task SaveWizardTemplatesAsync()
    {
        try
        {
            FlushTemplateEditorToSelected();

            if (WizardTemplates.Any(t => string.IsNullOrWhiteSpace(t.Name)))
            {
                _state.ShowStatus("Every template must have a Button Label before saving.", isError: true);
                return;
            }

            if (WizardTemplates.Any(t =>
                    t.InsertMode is not WizardInsertMode.Replace &&
                    string.IsNullOrWhiteSpace(t.TemplateText)))
            {
                _state.ShowStatus("Enter Prompt Template Text for Append/Prepend templates (or choose Replace).", isError: true);
                return;
            }

            foreach (var id in _pendingWizardDeletes.ToList())
            {
                await _cache.DeleteWizardTemplateAsync(id);
            }

            RenumberWizardDisplayOrders();
            foreach (var template in WizardTemplates)
            {
                template.Name = template.Name.Trim();
                template.Description = template.Description?.Trim() ?? string.Empty;
                template.TemplateText = template.TemplateText ?? string.Empty;
                await _cache.SaveWizardTemplateAsync(template);
            }

            var preferId = SelectedTemplate?.Id;
            await LoadTemplatesAsync(preferId: preferId is > 0 ? preferId : null);
            _state.NotifyDataChanged();
            _state.ShowStatus($"Saved {WizardTemplates.Count} wizard templates.");
        }
        catch (Exception ex)
        {
            _state.ShowStatus($"Failed to save wizard templates: {ex.Message}", isError: true);
        }
    }

    [RelayCommand(CanExecute = nameof(CanSaveOrRevertWizard))]
    public async Task RevertWizardTemplatesAsync()
    {
        await LoadTemplatesAsync();
        _state.ShowStatus("Reverted wizard templates to last saved values.");
    }

    [RelayCommand]
    public void DeleteSelectedTemplate()
    {
        if (SelectedTemplate is null)
        {
            return;
        }

        var removing = SelectedTemplate;
        if (removing.Id > 0)
        {
            _pendingWizardDeletes.Add(removing.Id);
        }

        WizardTemplates.Remove(removing);
        SortWizardTemplatesInPlace(WizardTemplates.FirstOrDefault());
        RecalculateWizardDirty();
        _state.ShowStatus($"Removed '{removing.Name}' from the draft.");
    }

    [RelayCommand(CanExecute = nameof(CanMoveSelectedTemplateUp))]
    public void MoveSelectedTemplateUp() => MoveSelectedTemplate(-1);

    [RelayCommand(CanExecute = nameof(CanMoveSelectedTemplateDown))]
    public void MoveSelectedTemplateDown() => MoveSelectedTemplate(1);

    private bool CanMoveSelectedTemplateUp() => CanMoveSelectedTemplate(-1);

    private bool CanMoveSelectedTemplateDown() => CanMoveSelectedTemplate(1);

    private bool CanMoveSelectedTemplate(int delta)
    {
        if (SelectedTemplate is null)
        {
            return false;
        }

        var peers = GetPeers(SelectedTemplate.TargetField);
        var index = peers.IndexOf(SelectedTemplate);
        var newIndex = index + delta;
        return index >= 0 && newIndex >= 0 && newIndex < peers.Count;
    }

    private void MoveSelectedTemplate(int delta)
    {
        if (SelectedTemplate is null)
        {
            return;
        }

        FlushTemplateEditorToSelected();
        var peers = GetPeers(SelectedTemplate.TargetField);
        var index = peers.IndexOf(SelectedTemplate);
        var newIndex = index + delta;
        if (index < 0 || newIndex < 0 || newIndex >= peers.Count)
        {
            return;
        }

        var from = WizardTemplates.IndexOf(SelectedTemplate);
        var to = WizardTemplates.IndexOf(peers[newIndex]);
        if (from < 0 || to < 0)
        {
            return;
        }

        WizardTemplates.Move(from, to);
        RenumberWizardDisplayOrders();
        ApplyTemplateGroupSeparators();
        SelectedTemplate = WizardTemplates[to];
        RecalculateWizardDirty();
        NotifyTemplateReorderCommands();
    }

    private List<WizardTemplate> GetPeers(WizardTargetField targetField) =>
        WizardTemplates
            .Where(t => t.TargetField == targetField)
            .ToList();

    private void NotifyTemplateReorderCommands()
    {
        MoveSelectedTemplateUpCommand.NotifyCanExecuteChanged();
        MoveSelectedTemplateDownCommand.NotifyCanExecuteChanged();
    }

    private async Task LoadLookupFieldAsync(LookupField field, int? preferId = null)
    {
        var selectedId = preferId ?? SelectedLookupOption?.Id;
        var items = await _cache.GetLookupOptionsAsync(field);
        CurrentLookupOptions.Clear();
        foreach (var item in items)
        {
            CurrentLookupOptions.Add(item);
        }

        CaptureLookupBaseline();

        SelectedLookupOption = selectedId is > 0
            ? CurrentLookupOptions.FirstOrDefault(o => o.Id == selectedId.Value)
            : CurrentLookupOptions.FirstOrDefault();

        NotifyLookupReorderCommands();
    }

    private void CaptureLookupBaseline()
    {
        _lookupBaseline.Clear();
        _pendingLookupDeletes.Clear();
        foreach (var option in CurrentLookupOptions)
        {
            _lookupBaseline.Add(new LookupOptionBaseline(option.Id, option.Value, option.DisplayOrder));
        }

        IsLookupDirty = false;
    }

    private void RenumberLookupDisplayOrders()
    {
        for (var i = 0; i < CurrentLookupOptions.Count; i++)
        {
            CurrentLookupOptions[i].DisplayOrder = i + 1;
        }
    }

    /// <summary>
    /// Live draft update while typing in a choice TextBox (enables Save before blur).
    /// </summary>
    public void PreviewLookupOptionEdit(LookupOption option, string draftText)
    {
        option.Value = draftText ?? string.Empty;
        RecalculateLookupDirty();
    }

    private void RecalculateLookupDirty()
    {
        if (_pendingLookupDeletes.Count > 0 || CurrentLookupOptions.Count != _lookupBaseline.Count)
        {
            IsLookupDirty = true;
            return;
        }

        for (var i = 0; i < CurrentLookupOptions.Count; i++)
        {
            var current = CurrentLookupOptions[i];
            var baseline = _lookupBaseline[i];
            if (current.Id != baseline.Id ||
                current.DisplayOrder != baseline.DisplayOrder ||
                !string.Equals(current.Value, baseline.Value, StringComparison.Ordinal))
            {
                IsLookupDirty = true;
                return;
            }
        }

        IsLookupDirty = false;
    }

    private async Task LoadWitnessedStatusChoicesAsync()
    {
        var current = EditTemplateAutoStatus;
        var items = await _cache.GetLookupOptionsAsync(LookupField.WitnessedStatus);
        WitnessedStatusChoices.Clear();
        // Empty entry = do not auto-set status when the template is applied.
        WitnessedStatusChoices.Add(string.Empty);
        foreach (var item in items.Where(x => x.IsEnabled))
        {
            WitnessedStatusChoices.Add(item.Value);
        }

        EnsureWitnessedStatusChoice(current);
        EditTemplateAutoStatus = current;
    }

    private void EnsureWitnessedStatusChoice(string? status)
    {
        if (string.IsNullOrWhiteSpace(status))
        {
            return;
        }

        if (!WitnessedStatusChoices.Contains(status))
        {
            WitnessedStatusChoices.Add(status);
        }
    }

    private async Task LoadPresetsAsync(int? preferId = null)
    {
        var selectedId = preferId ?? SelectedSignatoryPreset?.Id;
        var presets = await _cache.GetSignatoryPresetsAsync();
        SignatoryPresets.Clear();
        foreach (var p in presets)
        {
            SignatoryPresets.Add(p);
        }

        CaptureSignatoryBaseline();

        SelectedSignatoryPreset = selectedId is > 0
            ? SignatoryPresets.FirstOrDefault(p => p.Id == selectedId.Value)
            : SignatoryPresets.FirstOrDefault();

        NotifyPresetReorderCommands();
    }

    private async Task LoadTemplatesAsync(int? preferId = null)
    {
        var selectedId = preferId ?? SelectedTemplate?.Id;
        var templates = await _cache.GetWizardTemplatesAsync();
        WizardTemplates.Clear();
        foreach (var t in templates
                     .OrderBy(t => t.TargetField)
                     .ThenBy(t => t.DisplayOrder)
                     .ThenBy(t => t.Name, StringComparer.OrdinalIgnoreCase))
        {
            WizardTemplates.Add(t);
        }

        ApplyTemplateGroupSeparators();
        CaptureWizardBaseline();

        SelectedTemplate = (selectedId is > 0
                ? WizardTemplates.FirstOrDefault(t => t.Id == selectedId.Value)
                : null)
            ?? WizardTemplates.FirstOrDefault();

        NotifyTemplateReorderCommands();
    }

    private void SortWizardTemplatesInPlace(WizardTemplate? preferSelected = null)
    {
        preferSelected ??= SelectedTemplate;
        var ordered = WizardTemplates
            .OrderBy(t => t.TargetField)
            .ThenBy(t => t.DisplayOrder)
            .ThenBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        WizardTemplates.Clear();
        foreach (var t in ordered)
        {
            WizardTemplates.Add(t);
        }

        ApplyTemplateGroupSeparators();

        SelectedTemplate = preferSelected is not null && WizardTemplates.Contains(preferSelected)
            ? preferSelected
            : WizardTemplates.FirstOrDefault();

        NotifyTemplateReorderCommands();
    }

    private void ApplyTemplateGroupSeparators()
    {
        for (var i = 0; i < WizardTemplates.Count; i++)
        {
            WizardTemplates[i].ShowGroupSeparatorBefore =
                i > 0 && WizardTemplates[i].TargetField != WizardTemplates[i - 1].TargetField;
        }
    }

    private void FlushPresetEditorToSelected()
    {
        if (SelectedSignatoryPreset is null)
        {
            return;
        }

        SelectedSignatoryPreset.Name = EditPresetName ?? string.Empty;
        SelectedSignatoryPreset.Initials = EditPresetInitials ?? string.Empty;
    }

    private void CaptureSignatoryBaseline()
    {
        _signatoryBaseline.Clear();
        _pendingSignatoryDeletes.Clear();
        foreach (var preset in SignatoryPresets)
        {
            _signatoryBaseline.Add(new SignatoryPresetBaseline(
                preset.Id, preset.Name, preset.Initials, preset.DisplayOrder));
        }

        IsSignatoryDirty = false;
    }

    private void RenumberSignatoryDisplayOrders()
    {
        for (var i = 0; i < SignatoryPresets.Count; i++)
        {
            SignatoryPresets[i].DisplayOrder = i + 1;
        }
    }

    private void RecalculateSignatoryDirty()
    {
        if (_pendingSignatoryDeletes.Count > 0 || SignatoryPresets.Count != _signatoryBaseline.Count)
        {
            IsSignatoryDirty = true;
            return;
        }

        for (var i = 0; i < SignatoryPresets.Count; i++)
        {
            var current = SignatoryPresets[i];
            var baseline = _signatoryBaseline[i];
            if (current.Id != baseline.Id ||
                current.DisplayOrder != baseline.DisplayOrder ||
                !string.Equals(current.Name, baseline.Name, StringComparison.Ordinal) ||
                !string.Equals(current.Initials, baseline.Initials, StringComparison.Ordinal))
            {
                IsSignatoryDirty = true;
                return;
            }
        }

        IsSignatoryDirty = false;
    }

    private void FlushTemplateEditorToSelected()
    {
        if (SelectedTemplate is null)
        {
            return;
        }

        SelectedTemplate.Name = EditTemplateName ?? string.Empty;
        SelectedTemplate.Description = EditTemplateDescription ?? string.Empty;
        SelectedTemplate.TargetField = EditTemplateTarget;
        SelectedTemplate.InsertMode = EditTemplateInsertMode;
        SelectedTemplate.TemplateText = EditTemplateText ?? string.Empty;
        SelectedTemplate.AutoSetWitnessedStatus =
            string.IsNullOrWhiteSpace(EditTemplateAutoStatus) ? null : EditTemplateAutoStatus.Trim();
        SelectedTemplate.AutoSetCompletedDateToday = EditTemplateAutoDate;
    }

    private void CaptureWizardBaseline()
    {
        _wizardBaseline.Clear();
        _pendingWizardDeletes.Clear();
        foreach (var template in WizardTemplates)
        {
            _wizardBaseline.Add(new WizardTemplateBaseline(
                template.Id,
                template.Name,
                template.Description,
                template.TargetField,
                template.InsertMode,
                template.TemplateText,
                template.AutoSetWitnessedStatus,
                template.AutoSetCompletedDateToday,
                template.DisplayOrder));
        }

        IsWizardDirty = false;
    }

    private void RenumberWizardDisplayOrders()
    {
        foreach (var group in WizardTemplates.GroupBy(t => t.TargetField))
        {
            var order = 1;
            foreach (var template in group)
            {
                template.DisplayOrder = order++;
            }
        }
    }

    private void RecalculateWizardDirty()
    {
        if (_pendingWizardDeletes.Count > 0 || WizardTemplates.Count != _wizardBaseline.Count)
        {
            IsWizardDirty = true;
            return;
        }

        for (var i = 0; i < WizardTemplates.Count; i++)
        {
            var current = WizardTemplates[i];
            var baseline = _wizardBaseline[i];
            if (current.Id != baseline.Id ||
                current.DisplayOrder != baseline.DisplayOrder ||
                current.TargetField != baseline.TargetField ||
                current.InsertMode != baseline.InsertMode ||
                current.AutoSetCompletedDateToday != baseline.AutoSetCompletedDateToday ||
                !string.Equals(current.Name, baseline.Name, StringComparison.Ordinal) ||
                !string.Equals(current.Description, baseline.Description, StringComparison.Ordinal) ||
                !string.Equals(current.TemplateText, baseline.TemplateText, StringComparison.Ordinal) ||
                !string.Equals(current.AutoSetWitnessedStatus ?? string.Empty,
                    baseline.AutoSetWitnessedStatus ?? string.Empty, StringComparison.Ordinal))
            {
                IsWizardDirty = true;
                return;
            }
        }

        IsWizardDirty = false;
    }
}
