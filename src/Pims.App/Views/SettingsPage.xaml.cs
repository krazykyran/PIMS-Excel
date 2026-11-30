using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Pims.App.ViewModels;
using Pims.Core.Models;

namespace Pims.App.Views;

public sealed partial class SettingsPage : Page
{
    public SettingsViewModel ViewModel { get; }

    public SettingsPage()
    {
        ViewModel = App.Services.GetRequiredService<SettingsViewModel>();
        InitializeComponent();
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        await ViewModel.LoadAsync();
    }

    private void LookupValueBox_GotFocus(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: LookupOption option })
        {
            ViewModel.SelectedLookupOption = option;
        }
    }

    private void LookupValueBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (sender is TextBox box && box.DataContext is LookupOption option)
        {
            ViewModel.PreviewLookupOptionEdit(option, box.Text);
        }
    }

    private void LookupValueBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (sender is not TextBox box || box.DataContext is not LookupOption option)
        {
            return;
        }

        if (!ViewModel.ApplyLookupOptionEdit(option, box.Text))
        {
            box.Text = option.Value;
        }
    }
}
