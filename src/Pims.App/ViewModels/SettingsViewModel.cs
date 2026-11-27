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

    public SettingsViewModel(
        ILocalCacheRepository cache,
        IRemoteDataProviderFactory providerFactory,
        AppStateService state)
    {
        _cache = cache;
        _providerFactory = providerFactory;
        _state = state;
    }

    // User preferences
    [ObservableProperty] private string _userInitials = "KM";
    [ObservableProperty] private string _displayName = string.Empty;
    [ObservableProperty] private string _dateFormat = "dd/MM/yyyy";
    [ObservableProperty] private string _itemNoPrefix = "SFAT-NCR-";
    [ObservableProperty] private string _startupPage = "Register";
    [ObservableProperty] private string _selectedTheme = "Default";
    [ObservableProperty] private bool _strictDropdownEnforcement = true;
    [ObservableProperty] private bool _autoFillCompletedDateOnWitnessed = true;

    public IReadOnlyList<string> StartupPages { get; } = ["Dashboard", "Register", "Connections"];
    public IReadOnlyList<string> ThemeOptions { get; } = ["Default", "Light", "Dark"];

    // Lookup options management
    public IReadOnlyList<LookupField> LookupFields { get; } = Enum.GetValues<LookupField>();
    [ObservableProperty] private LookupField _selectedLookupField = LookupField.WitnessedStatus;
    [ObservableProperty] private string _newLookupValue = string.Empty;
    public ObservableCollection<LookupOption> CurrentLookupOptions { get; } = [];

    // Signatory presets management
    public ObservableCollection<SignatoryPreset> SignatoryPresets { get; } = [];
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedSignatoryPreset))]
    [NotifyPropertyChangedFor(nameof(SignatoryPresetSaveLabel))]
    private SignatoryPreset? _selectedSignatoryPreset;

    [ObservableProperty] private string _editPresetName = string.Empty;
    [ObservableProperty] private string _editPresetInitials = string.Empty;

    public bool HasSelectedSignatoryPreset => SelectedSignatoryPreset is not null;

    public string SignatoryPresetSaveLabel =>
        SelectedSignatoryPreset is { Id: > 0 } ? "Save Preset" : "Add Preset";

    // Wizard template manager
    public ObservableCollection<WizardTemplate> WizardTemplates { get; } = [];
    public IReadOnlyList<WizardTargetField> TargetFields { get; } = [WizardTargetField.Details, WizardTargetField.ChangesMade];
    public IReadOnlyList<WizardInsertMode> InsertModes { get; } = [WizardInsertMode.Replace, WizardInsertMode.Append, WizardInsertMode.Prepend];

    [ObservableProperty] private WizardTemplate? _selectedTemplate;
    [ObservableProperty] private string _editTemplateName = string.Empty;
    [ObservableProperty] private string _editTemplateDescription = string.Empty;
    [ObservableProperty] private WizardTargetField _editTemplateTarget = WizardTargetField.ChangesMade;
    [ObservableProperty] private WizardInsertMode _editTemplateInsertMode = WizardInsertMode.Append;
    [ObservableProperty] private string _editTemplateText = string.Empty;
    [ObservableProperty] private string _editTemplateAutoStatus = string.Empty;
    [ObservableProperty] private bool _editTemplateAutoDate;

    partial void OnSelectedLookupFieldChanged(LookupField value)
    {
        _ = LoadLookupFieldAsync(value);
    }

    partial void OnSelectedSignatoryPresetChanged(SignatoryPreset? value)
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

    partial void OnSelectedTemplateChanged(WizardTemplate? value)
    {
        if (value is null) return;

        EditTemplateName = value.Name;
        EditTemplateDescription = value.Description;
        EditTemplateTarget = value.TargetField;
        EditTemplateInsertMode = value.InsertMode;
        EditTemplateText = value.TemplateText;
        EditTemplateAutoStatus = value.AutoSetWitnessedStatus ?? string.Empty;
        EditTemplateAutoDate = value.AutoSetCompletedDateToday;
    }

    [RelayCommand]
    public async Task LoadAsync()
    {
        var prefs = await _cache.GetUserPreferencesAsync();
        UserInitials = prefs.UserInitials;
        DisplayName = prefs.DisplayName;
        DateFormat = prefs.DateFormat;
        ItemNoPrefix = prefs.ItemNoPrefix;
        StartupPage = prefs.StartupPage;
        SelectedTheme = prefs.Theme;
        StrictDropdownEnforcement = prefs.StrictDropdownEnforcement;
        AutoFillCompletedDateOnWitnessed = prefs.AutoFillCompletedDateOnWitnessed;

        await LoadLookupFieldAsync(SelectedLookupField);
        await LoadPresetsAsync();
        await LoadTemplatesAsync();
    }

    [RelayCommand]
    public async Task SavePreferencesAsync()
    {
        var prefs = new UserPreferences
        {
            Id = 1,
            UserInitials = string.IsNullOrWhiteSpace(UserInitials) ? "KM" : UserInitials.Trim().ToUpperInvariant(),
            DisplayName = DisplayName.Trim(),
            DateFormat = string.IsNullOrWhiteSpace(DateFormat) ? "dd/MM/yyyy" : DateFormat.Trim(),
            ItemNoPrefix = string.IsNullOrWhiteSpace(ItemNoPrefix) ? "SFAT-NCR-" : ItemNoPrefix.Trim(),
            StartupPage = StartupPage,
            Theme = SelectedTheme,
            StrictDropdownEnforcement = StrictDropdownEnforcement,
            AutoFillCompletedDateOnWitnessed = AutoFillCompletedDateOnWitnessed
        };

        await _cache.SaveUserPreferencesAsync(prefs);
        await _state.RefreshHeaderStateAsync();
        _state.NotifyThemeChanged(SelectedTheme);
        _state.ShowStatus("Saved user preferences.");
    }

    [RelayCommand]
    public async Task AddLookupOptionAsync()
    {
        if (string.IsNullOrWhiteSpace(NewLookupValue)) return;

        await _cache.SaveLookupOptionAsync(new LookupOption
        {
            Field = SelectedLookupField,
            Value = NewLookupValue.Trim(),
            DisplayOrder = CurrentLookupOptions.Count + 1,
            IsFromRemote = false,
            IsEnabled = true
        });

        NewLookupValue = string.Empty;
        await LoadLookupFieldAsync(SelectedLookupField);
        _state.NotifyDataChanged();
        _state.ShowStatus($"Added choice to {SelectedLookupField}.");
    }

    [RelayCommand]
    public async Task DeleteLookupOptionAsync(LookupOption? option)
    {
        if (option is null) return;
        await _cache.DeleteLookupOptionAsync(option.Id);
        await LoadLookupFieldAsync(SelectedLookupField);
        _state.NotifyDataChanged();
    }

    [RelayCommand]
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

    [RelayCommand]
    public void CreateNewSignatoryPreset()
    {
        SelectedSignatoryPreset = null;
        EditPresetName = string.Empty;
        EditPresetInitials = string.Empty;
        _state.ShowStatus("Enter a preset name and initials, then click Add Preset.");
    }

    [RelayCommand]
    public async Task SaveSignatoryPresetAsync()
    {
        if (string.IsNullOrWhiteSpace(EditPresetName) || string.IsNullOrWhiteSpace(EditPresetInitials))
        {
            _state.ShowStatus("Enter both a preset name and comma-separated initials.", isError: true);
            return;
        }

        var preset = SelectedSignatoryPreset is { Id: > 0 }
            ? SelectedSignatoryPreset
            : new SignatoryPreset { DisplayOrder = SignatoryPresets.Count + 1 };

        preset.Name = EditPresetName.Trim();
        preset.Initials = EditPresetInitials.Trim();
        if (preset.DisplayOrder <= 0)
        {
            preset.DisplayOrder = SignatoryPresets.Count + 1;
        }

        await _cache.SaveSignatoryPresetAsync(preset);
        await LoadPresetsAsync(preferId: preset.Id);
        _state.NotifyDataChanged();
        _state.ShowStatus($"Saved signatory preset '{preset.Name}'.");
    }

    [RelayCommand]
    public async Task DeleteSignatoryPresetAsync(SignatoryPreset? preset)
    {
        if (preset is null) return;
        var name = preset.Name;
        await _cache.DeleteSignatoryPresetAsync(preset.Id);
        if (SelectedSignatoryPreset?.Id == preset.Id)
        {
            SelectedSignatoryPreset = null;
        }

        await LoadPresetsAsync();
        _state.NotifyDataChanged();
        _state.ShowStatus($"Deleted signatory preset '{name}'.");
    }

    [RelayCommand]
    public void CreateNewTemplate()
    {
        var t = new WizardTemplate
        {
            Name = "New Quick Template",
            Description = string.Empty,
            TargetField = WizardTargetField.ChangesMade,
            InsertMode = WizardInsertMode.Append,
            TemplateText = "{Date} {Initials}: [Enter update here]",
            DisplayOrder = WizardTemplates.Count + 1,
            IsBuiltIn = false
        };
        WizardTemplates.Add(t);
        SelectedTemplate = t;
        _state.ShowStatus("Draft template created — edit the fields on the right, then click Save Template.");
    }

    [RelayCommand]
    public async Task SaveSelectedTemplateAsync()
    {
        try
        {
            if (string.IsNullOrWhiteSpace(EditTemplateName))
            {
                _state.ShowStatus("Enter a Button Label before saving the wizard template.", isError: true);
                return;
            }

            // Blank template text is intentional for Replace mode (clears the target cell).
            // Append/Prepend still require content so the button does something useful.
            if (EditTemplateInsertMode is not WizardInsertMode.Replace &&
                string.IsNullOrWhiteSpace(EditTemplateText))
            {
                _state.ShowStatus("Enter Prompt Template Text before saving (or choose Replace to allow a blank/clear template).", isError: true);
                return;
            }

            var template = new WizardTemplate
            {
                Id = SelectedTemplate?.Id ?? 0,
                Name = EditTemplateName.Trim(),
                Description = EditTemplateDescription?.Trim() ?? string.Empty,
                TargetField = EditTemplateTarget,
                InsertMode = EditTemplateInsertMode,
                TemplateText = EditTemplateText ?? string.Empty,
                AutoSetWitnessedStatus = string.IsNullOrWhiteSpace(EditTemplateAutoStatus) ? null : EditTemplateAutoStatus.Trim(),
                AutoSetCompletedDateToday = EditTemplateAutoDate,
                DisplayOrder = SelectedTemplate?.DisplayOrder > 0
                    ? SelectedTemplate.DisplayOrder
                    : WizardTemplates.Count(x => x.Id != 0) + 1,
                IsBuiltIn = SelectedTemplate?.IsBuiltIn ?? false
            };

            await _cache.SaveWizardTemplateAsync(template);
            await LoadTemplatesAsync(preferId: template.Id);
            _state.NotifyDataChanged();
            _state.ShowStatus($"Saved wizard template '{template.Name}'.");
        }
        catch (Exception ex)
        {
            _state.ShowStatus($"Failed to save wizard template: {ex.Message}", isError: true);
        }
    }

    [RelayCommand]
    public async Task DeleteSelectedTemplateAsync()
    {
        if (SelectedTemplate is null)
        {
            return;
        }

        try
        {
            var name = SelectedTemplate.Name;

            // Unsaved draft: just remove from the in-memory list
            if (SelectedTemplate.Id == 0)
            {
                WizardTemplates.Remove(SelectedTemplate);
                SelectedTemplate = WizardTemplates.FirstOrDefault();
                _state.ShowStatus($"Removed draft template '{name}'.");
                return;
            }

            await _cache.DeleteWizardTemplateAsync(SelectedTemplate.Id);
            await LoadTemplatesAsync();
            _state.NotifyDataChanged();
            _state.ShowStatus($"Deleted wizard template '{name}'.");
        }
        catch (Exception ex)
        {
            _state.ShowStatus($"Failed to delete wizard template: {ex.Message}", isError: true);
        }
    }

    private async Task LoadLookupFieldAsync(LookupField field)
    {
        var items = await _cache.GetLookupOptionsAsync(field);
        CurrentLookupOptions.Clear();
        foreach (var item in items)
        {
            CurrentLookupOptions.Add(item);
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

        SelectedSignatoryPreset = selectedId is > 0
            ? SignatoryPresets.FirstOrDefault(p => p.Id == selectedId.Value)
            : null;
    }

    private async Task LoadTemplatesAsync(int? preferId = null)
    {
        var selectedId = preferId ?? SelectedTemplate?.Id;
        var templates = await _cache.GetWizardTemplatesAsync();
        WizardTemplates.Clear();
        foreach (var t in templates)
        {
            WizardTemplates.Add(t);
        }

        SelectedTemplate = (selectedId is > 0
                ? WizardTemplates.FirstOrDefault(t => t.Id == selectedId.Value)
                : null)
            ?? WizardTemplates.FirstOrDefault();
    }
}
