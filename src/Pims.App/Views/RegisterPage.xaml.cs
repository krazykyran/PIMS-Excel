using CommunityToolkit.WinUI.UI.Controls;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using Pims.App.Services;
using Pims.App.ViewModels;
using Pims.Core.Models;
using Pims.Core.Services;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace Pims.App.Views;

public sealed partial class RegisterPage : Page
{
    public RegisterViewModel ViewModel { get; }
    private readonly AppStateService _state;
    private CancellationTokenSource? _searchDebounceCts;
    private CancellationTokenSource? _itemNoListDebounceCts;

    // Horizontal drag-resize state for the bottom quick-edit pane
    private bool _isDraggingSplitter;
    private double _dragStartY;
    private double _dragStartHeight;

    public RegisterPage()
    {
        ViewModel = App.Services.GetRequiredService<RegisterViewModel>();
        _state = App.Services.GetRequiredService<AppStateService>();
        InitializeComponent();
        NavigationCacheMode = NavigationCacheMode.Enabled;
        ViewModel.EnsureSelectedItemVisible += ViewModel_EnsureSelectedItemVisible;
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        _state.DataChanged += State_DataChanged;

        var filter = e.Parameter as NcrFilterCriteria ?? _state.PendingRegisterFilter;
        _state.PendingRegisterFilter = null;
        await ViewModel.InitializeAsync(filter);
        RestoreSortColumnIndicators();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        _state.DataChanged -= State_DataChanged;
    }

    private void ViewModel_EnsureSelectedItemVisible(object? sender, EventArgs e)
    {
        var item = ViewModel.SelectedItem;
        if (item is null || NcrDataGrid is null)
        {
            return;
        }

        // Wait until the rebuilt rows are realized before scrolling.
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (ViewModel.SelectedItem is null)
            {
                return;
            }

            NcrDataGrid.UpdateLayout();
            NcrDataGrid.ScrollIntoView(ViewModel.SelectedItem, null);
        });
    }

    private void RestoreSortColumnIndicators()
    {
        if (NcrDataGrid is null)
        {
            return;
        }

        var sortColumn = ViewModel.CurrentSortColumn;
        var direction = ViewModel.CurrentSortDirection;

        foreach (var col in NcrDataGrid.Columns)
        {
            var key = col.Tag as string ?? col.Header?.ToString();
            if (direction != NcrSortDirection.None &&
                !string.IsNullOrWhiteSpace(sortColumn) &&
                string.Equals(key, sortColumn, StringComparison.OrdinalIgnoreCase))
            {
                col.SortDirection = direction switch
                {
                    NcrSortDirection.Ascending => DataGridSortDirection.Ascending,
                    NcrSortDirection.Descending => DataGridSortDirection.Descending,
                    _ => null
                };
            }
            else
            {
                col.SortDirection = null;
            }
        }
    }

    private async void State_DataChanged(object? sender, EventArgs e)
    {
        await ViewModel.ReloadLookupsAndTemplatesAsync();
        await ViewModel.ApplyFiltersAsync();
    }

    private async void SearchBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason != AutoSuggestionBoxTextChangeReason.UserInput)
        {
            return;
        }

        _searchDebounceCts?.Cancel();
        _searchDebounceCts = new CancellationTokenSource();
        var token = _searchDebounceCts.Token;

        try
        {
            await Task.Delay(220, token);
            await ViewModel.ApplyFiltersAsync();
        }
        catch (TaskCanceledException)
        {
        }
    }

    private async void SearchBox_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        await ViewModel.ApplyFiltersAsync();
    }

    private async void ItemNoListBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (sender is TextBox box)
        {
            ViewModel.ItemNoListQuery = box.Text ?? string.Empty;
        }

        _itemNoListDebounceCts?.Cancel();
        _itemNoListDebounceCts = new CancellationTokenSource();
        var token = _itemNoListDebounceCts.Token;

        try
        {
            await Task.Delay(220, token);
            await ViewModel.ApplyFiltersAsync();
        }
        catch (TaskCanceledException)
        {
        }
    }

    private async void StarButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: NcrItem item })
        {
            return;
        }

        var itemNo = item.ItemNo;
        await ViewModel.ToggleStarAsync(item);

        // Keep focus on the toggled row (except when it left the Starred-only list).
        if (ViewModel.OnlyStarredFilter && !item.IsStarred)
        {
            return;
        }

        var match = ViewModel.Items.FirstOrDefault(x =>
            string.Equals(x.ItemNo, itemNo, StringComparison.OrdinalIgnoreCase));
        if (match is not null && !ReferenceEquals(ViewModel.SelectedItem, match))
        {
            ViewModel.SelectedItem = match;
        }
    }

    private async void QuickPreset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string preset)
        {
            await ViewModel.ApplyQuickPresetAsync(preset);
        }
    }

    private void NcrDataGrid_Sorting(object sender, DataGridColumnEventArgs e)
    {
        var columnKey = e.Column.Tag as string;
        if (string.IsNullOrWhiteSpace(columnKey))
        {
            return;
        }

        // Cycle 3 states: None -> Ascending -> Descending -> None
        DataGridSortDirection? nextVisualDirection = e.Column.SortDirection switch
        {
            null => DataGridSortDirection.Ascending,
            DataGridSortDirection.Ascending => DataGridSortDirection.Descending,
            _ => null
        };

        foreach (var col in NcrDataGrid.Columns)
        {
            col.SortDirection = ReferenceEquals(col, e.Column) ? nextVisualDirection : null;
        }

        var sortDirection = nextVisualDirection switch
        {
            DataGridSortDirection.Ascending => NcrSortDirection.Ascending,
            DataGridSortDirection.Descending => NcrSortDirection.Descending,
            _ => NcrSortDirection.None
        };

        ViewModel.SetSort(columnKey, sortDirection);
    }

    private void NcrDataGrid_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (ViewModel.HasSelection)
        {
            ViewModel.OpenFullEditor();
        }
    }

    private void BottomSplitter_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        _isDraggingSplitter = true;
        _dragStartY = e.GetCurrentPoint(this).Position.Y;
        _dragStartHeight = BottomInspectorBorder.ActualHeight;
        BottomSplitter.CapturePointer(e.Pointer);
        e.Handled = true;
    }

    private void BottomSplitter_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_isDraggingSplitter) return;

        var currentY = e.GetCurrentPoint(this).Position.Y;
        var delta = _dragStartY - currentY;
        var nextHeight = Math.Clamp(_dragStartHeight + delta, 150d, 520d);
        BottomInspectorBorder.Height = nextHeight;
        e.Handled = true;
    }

    private void BottomSplitter_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_isDraggingSplitter) return;
        _isDraggingSplitter = false;
        BottomSplitter.ReleasePointerCapture(e.Pointer);
        e.Handled = true;
    }

    private void WizardTemplate_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.DataContext is WizardTemplate template)
        {
            ViewModel.ApplyWizardTemplate(template);
        }
    }

    private void SignatoryChip_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.DataContext is SignatoryChipViewModel chip)
        {
            ViewModel.ToggleSignatory(chip);
        }
    }

    private void SignatoryPreset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.DataContext is SignatoryPreset preset)
        {
            ViewModel.ApplySignatoryPreset(preset);
        }
    }

    private async void ExportCsv_Click(object sender, RoutedEventArgs e)
    {
        var picker = new FileSavePicker
        {
            SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
            SuggestedFileName = $"SCADA_NCR_Export_{DateTime.Now:yyyyMMdd_HHmm}"
        };
        picker.FileTypeChoices.Add("CSV Spreadsheet", [".csv"]);

        var hwnd = WindowNative.GetWindowHandle(App.MainWindowInstance);
        InitializeWithWindow.Initialize(picker, hwnd);

        var file = await picker.PickSaveFileAsync();
        if (file is null) return;

        var csv = ViewModel.ExportFilteredCsv();
        await File.WriteAllTextAsync(file.Path, csv);
        _state.ShowStatus($"Exported {ViewModel.Items.Count} filtered items to '{file.Name}'.");
    }
}
