using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using Pims.App.Services;
using Pims.App.ViewModels;
using Pims.Core.Models;

namespace Pims.App.Views;

public sealed partial class DashboardPage : Page
{
    public DashboardViewModel ViewModel { get; }
    private readonly AppStateService _state;

    public DashboardPage()
    {
        ViewModel = App.Services.GetRequiredService<DashboardViewModel>();
        _state = App.Services.GetRequiredService<AppStateService>();
        InitializeComponent();
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        _state.DataChanged += State_DataChanged;
        await ViewModel.LoadAsync();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        _state.DataChanged -= State_DataChanged;
    }

    private async void State_DataChanged(object? sender, EventArgs e)
    {
        await ViewModel.LoadAsync();
    }

    private void MatrixCell_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not HyperlinkButton btn || btn.DataContext is not OwnerStatsRow row)
        {
            return;
        }

        var tag = btn.Tag as string ?? "All";
        if (tag == "All")
        {
            ViewModel.DrillDown(row.Owner);
            return;
        }

        var parts = tag.Split('|');
        var status = parts[0];
        var type = parts.Length > 1 ? parts[1] : null;
        ViewModel.DrillDown(row.Owner, status, type);
    }

    private void NotReadyCard_Tapped(object sender, TappedRoutedEventArgs e) =>
        ViewModel.DrillDown(owner: null, witnessedStatus: "Not Ready");

    private void ReadyCard_Tapped(object sender, TappedRoutedEventArgs e) =>
        ViewModel.DrillDown(owner: null, witnessedStatus: "Ready");

    private void SatCard_Tapped(object sender, TappedRoutedEventArgs e) =>
        ViewModel.DrillDown(owner: null, witnessedStatus: "TBC @ SAT");

    private void HighOpenCard_Tapped(object sender, TappedRoutedEventArgs e) =>
        _state.RequestNavigateToRegister(new NcrFilterCriteria
        {
            OnlyOpen = true,
            Priorities = NcrFilterCriteria.One("High")
        });
}
