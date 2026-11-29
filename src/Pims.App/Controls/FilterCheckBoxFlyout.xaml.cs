using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Pims.App.ViewModels;

namespace Pims.App.Controls;

/// <summary>Excel-like checkbox flyout; applies on each toggle.</summary>
public sealed partial class FilterCheckBoxFlyout : UserControl
{
    public static readonly DependencyProperty FacetProperty =
        DependencyProperty.Register(
            nameof(Facet),
            typeof(MultiSelectFilterFacet),
            typeof(FilterCheckBoxFlyout),
            new PropertyMetadata(null, OnFacetChanged));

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
        }

        if (e.NewValue is MultiSelectFilterFacet newFacet)
        {
            newFacet.PropertyChanged += control.Facet_PropertyChanged;
            control.OptionsList.ItemsSource = newFacet.Options;
            control.SummaryText.Text = newFacet.Summary;
        }
    }

    private void Facet_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MultiSelectFilterFacet.Summary) && Facet is not null)
        {
            SummaryText.Text = Facet.Summary;
        }
    }

    private void SelectAll_Click(object sender, RoutedEventArgs e) => Facet?.SelectAll();

    private void Clear_Click(object sender, RoutedEventArgs e) => Facet?.ClearDraftOrCommitted();
}
