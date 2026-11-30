using System.Collections.Specialized;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Pims.App.ViewModels;

namespace Pims.App.Controls;

/// <summary>Excel-like checkbox flyout with search; applies on each toggle.</summary>
public sealed partial class FilterCheckBoxFlyout : UserControl
{
    public static readonly DependencyProperty FacetProperty =
        DependencyProperty.Register(
            nameof(Facet),
            typeof(MultiSelectFilterFacet),
            typeof(FilterCheckBoxFlyout),
            new PropertyMetadata(null, OnFacetChanged));

    private string _searchText = string.Empty;

    public FilterCheckBoxFlyout()
    {
        InitializeComponent();
    }

    public MultiSelectFilterFacet? Facet
    {
        get => (MultiSelectFilterFacet?)GetValue(FacetProperty);
        set => SetValue(FacetProperty, value);
    }

    private static void OnFacetChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var control = (FilterCheckBoxFlyout)d;
        if (e.OldValue is MultiSelectFilterFacet oldFacet)
        {
            oldFacet.PropertyChanged -= control.Facet_PropertyChanged;
            oldFacet.Options.CollectionChanged -= control.Options_CollectionChanged;
        }

        if (e.NewValue is MultiSelectFilterFacet newFacet)
        {
            newFacet.PropertyChanged += control.Facet_PropertyChanged;
            newFacet.Options.CollectionChanged += control.Options_CollectionChanged;
            control.SummaryText.Text = newFacet.Summary;
            control.RefreshVisibleOptions();
        }
        else
        {
            control.OptionsList.ItemsSource = null;
        }
    }

    private void Facet_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MultiSelectFilterFacet.Summary) && Facet is not null)
        {
            SummaryText.Text = Facet.Summary;
        }
    }

    private void Options_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) =>
        RefreshVisibleOptions();

    private void Flyout_Opening(object sender, object e)
    {
        SearchBox.Text = string.Empty;
        _searchText = string.Empty;
        RefreshVisibleOptions();
        SearchBox.Focus(FocusState.Programmatic);
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        _searchText = SearchBox.Text?.Trim() ?? string.Empty;
        RefreshVisibleOptions();
    }

    private void RefreshVisibleOptions()
    {
        if (Facet is null)
        {
            OptionsList.ItemsSource = null;
            return;
        }

        if (string.IsNullOrEmpty(_searchText))
        {
            OptionsList.ItemsSource = Facet.Options;
            return;
        }

        OptionsList.ItemsSource = Facet.Options
            .Where(o => o.Value.Contains(_searchText, StringComparison.OrdinalIgnoreCase))
            .ToList();
    }

    private IEnumerable<FilterOptionItem> VisibleOptions() =>
        OptionsList.ItemsSource as IEnumerable<FilterOptionItem> ?? Enumerable.Empty<FilterOptionItem>();

    private void SelectAll_Click(object sender, RoutedEventArgs e)
    {
        if (Facet is null)
        {
            return;
        }

        if (string.IsNullOrEmpty(_searchText))
        {
            Facet.SelectAll();
            return;
        }

        // Excel-like: only toggle currently visible (search-filtered) options.
        foreach (var option in VisibleOptions())
        {
            option.IsSelected = true;
        }
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        if (Facet is null)
        {
            return;
        }

        if (string.IsNullOrEmpty(_searchText))
        {
            Facet.ClearDraftOrCommitted();
            return;
        }

        foreach (var option in VisibleOptions())
        {
            option.IsSelected = false;
        }
    }
}
