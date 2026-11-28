using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Pims.App.ViewModels;
using Pims.Core.Models;

namespace Pims.App.Views;

public sealed partial class CachePage : Page
{
    public CacheViewModel ViewModel { get; }

    public CachePage()
    {
        ViewModel = App.Services.GetRequiredService<CacheViewModel>();
        InitializeComponent();
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        await ViewModel.LoadAsync();
    }

    private void DiffList_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is CacheDiffItem item)
        {
            ViewModel.SelectedDiff = item;
        }
    }

    private async void PushItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: CacheDiffItem item })
        {
            ViewModel.SelectedDiff = item;
            await ViewModel.PushItemCoreAsync(item);
        }
    }

    private async void PullItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: CacheDiffItem item })
        {
            ViewModel.SelectedDiff = item;
            await ViewModel.PullItemCoreAsync(item);
        }
    }

    private async void DiscardItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: CacheDiffItem item })
        {
            ViewModel.SelectedDiff = item;
            await ViewModel.DiscardItemCoreAsync(item);
        }
    }

    private void FilterChip_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string tag } &&
            Enum.TryParse<CacheDiffFilter>(tag, out var filter))
        {
            ViewModel.SelectedFilter = filter;
        }
    }

    private void DiffSearch_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason == AutoSuggestionBoxTextChangeReason.UserInput)
        {
            ViewModel.SearchQuery = sender.Text;
        }
    }
}
