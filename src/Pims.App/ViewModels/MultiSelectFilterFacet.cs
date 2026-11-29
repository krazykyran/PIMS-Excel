using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Pims.App.ViewModels;

public sealed partial class FilterOptionItem : ObservableObject
{
    public string Value { get; init; } = string.Empty;

    [ObservableProperty]
    private bool _isSelected;

    public override string ToString() => Value;
}

/// <summary>
/// Multi-select state for one Register filter facet.
/// Empty selection means "All" (no filter). Changes apply immediately.
/// </summary>
public sealed partial class MultiSelectFilterFacet : ObservableObject
{
    private readonly HashSet<string> _selected = new(StringComparer.OrdinalIgnoreCase);
    private bool _suppressOptionEvents;

    public ObservableCollection<FilterOptionItem> Options { get; } = [];

    [ObservableProperty]
    private string _summary = "All";

    public event EventHandler? Applied;

    public IReadOnlyList<string> GetSelected() =>
        _selected.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();

    public void ResetChoices(IEnumerable<string> values, IEnumerable<string>? selected = null)
    {
        var distinct = values
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .Select(v => v.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(v => v, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (selected is not null)
        {
            _selected.Clear();
            foreach (var s in selected.Where(v => !string.IsNullOrWhiteSpace(v)))
            {
                _selected.Add(s.Trim());
            }
        }

        _selected.RemoveWhere(c =>
            !distinct.Contains(c, StringComparer.OrdinalIgnoreCase) &&
            !string.Equals(c, "(Unspecified)", StringComparison.OrdinalIgnoreCase));

        _suppressOptionEvents = true;
        try
        {
            Options.Clear();
            foreach (var value in distinct)
            {
                var item = new FilterOptionItem
                {
                    Value = value,
                    IsSelected = _selected.Contains(value)
                };
                item.PropertyChanged += Option_PropertyChanged;
                Options.Add(item);
            }
        }
        finally
        {
            _suppressOptionEvents = false;
        }

        RefreshSummary();
    }

    public void EnsureChoice(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        var trimmed = value.Trim();
        if (Options.Any(o => string.Equals(o.Value, trimmed, StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        var item = new FilterOptionItem { Value = trimmed, IsSelected = _selected.Contains(trimmed) };
        item.PropertyChanged += Option_PropertyChanged;
        Options.Add(item);
    }

    public void SetCommitted(IEnumerable<string>? values)
    {
        _selected.Clear();
        if (values is not null)
        {
            foreach (var v in values.Where(x => !string.IsNullOrWhiteSpace(x)))
            {
                _selected.Add(v.Trim());
            }
        }

        _suppressOptionEvents = true;
        try
        {
            foreach (var option in Options)
            {
                option.IsSelected = _selected.Contains(option.Value);
            }
        }
        finally
        {
            _suppressOptionEvents = false;
        }

        RefreshSummary();
    }

    public void ClearCommitted(bool raiseApplied = true)
    {
        _selected.Clear();
        _suppressOptionEvents = true;
        try
        {
            foreach (var option in Options)
            {
                option.IsSelected = false;
            }
        }
        finally
        {
            _suppressOptionEvents = false;
        }

        RefreshSummary();
        if (raiseApplied)
        {
            Applied?.Invoke(this, EventArgs.Empty);
        }
    }

    public void SelectAll(bool raiseApplied = true)
    {
        _selected.Clear();
        foreach (var option in Options)
        {
            _selected.Add(option.Value);
        }

        _suppressOptionEvents = true;
        try
        {
            foreach (var option in Options)
            {
                option.IsSelected = true;
            }
        }
        finally
        {
            _suppressOptionEvents = false;
        }

        RefreshSummary();
        if (raiseApplied)
        {
            Applied?.Invoke(this, EventArgs.Empty);
        }
    }

    public void ClearDraftOrCommitted(bool raiseApplied = true) =>
        ClearCommitted(raiseApplied);

    private void Option_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (_suppressOptionEvents || e.PropertyName != nameof(FilterOptionItem.IsSelected) || sender is not FilterOptionItem item)
        {
            return;
        }

        if (item.IsSelected)
        {
            _selected.Add(item.Value);
        }
        else
        {
            _selected.Remove(item.Value);
        }

        RefreshSummary();
        Applied?.Invoke(this, EventArgs.Empty);
    }

    private void RefreshSummary()
    {
        Summary = _selected.Count switch
        {
            0 => "All",
            1 => _selected.First(),
            <= 3 => string.Join(", ", _selected.OrderBy(x => x, StringComparer.OrdinalIgnoreCase)),
            _ => $"{_selected.Count} selected"
        };
    }
}
