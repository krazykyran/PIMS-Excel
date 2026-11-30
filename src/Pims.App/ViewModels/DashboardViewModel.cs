using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LiveChartsCore;
using LiveChartsCore.Kernel;
using LiveChartsCore.Kernel.Sketches;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.Painting;
using LiveChartsCore.SkiaSharpView.Painting.Effects;
using Pims.App.Services;
using Pims.Core.Interfaces;
using Pims.Core.Models;
using Pims.Core.Services;
using SkiaSharp;

namespace Pims.App.ViewModels;

public sealed partial class DashboardViewModel : ObservableObject
{
    private readonly ILocalCacheRepository _cache;
    private readonly AppStateService _state;
    private readonly AppSettingsStore _appSettings;
    private NcrDashboardStats? _lastStats;

    public DashboardViewModel(
        ILocalCacheRepository cache,
        AppStateService state,
        AppSettingsStore appSettings)
    {
        _cache = cache;
        _state = state;
        _appSettings = appSettings;
        _showBurnDownForecast = appSettings.Current.ShowBurnDownForecast;
    }

    [ObservableProperty] private int _totalItems;
    [ObservableProperty] private int _closedItems;
    [ObservableProperty] private string _closeOutPercentageText = "0.0%";
    [ObservableProperty] private int _notReadyTotal;
    [ObservableProperty] private string _notReadySplitText = "NC: 0 • CR: 0 • Note: 0";
    [ObservableProperty] private int _readyCount;
    [ObservableProperty] private int _tbcAtSatCount;
    [ObservableProperty] private int _highPriorityOpenCount;
    [ObservableProperty] private bool _hasData;

    public ObservableCollection<OwnerStatsRow> OwnerBreakdown { get; } = [];

    // LiveCharts2 properties
    [ObservableProperty] private ISeries[] _burnDownSeries = [];
    [ObservableProperty] private ICartesianAxis[] _burnDownXAxes = [];
    [ObservableProperty] private ICartesianAxis[] _burnDownYAxes = [new Axis { MinLimit = 0 }];
    [ObservableProperty] private string _burnDownForecastText = string.Empty;
    [ObservableProperty] private bool _showBurnDownForecast = true;

    [ObservableProperty] private ISeries[] _ownerOpenSeries = [];
    [ObservableProperty] private ICartesianAxis[] _ownerOpenXAxes = [];
    [ObservableProperty] private ICartesianAxis[] _ownerOpenYAxes = [new Axis { MinLimit = 0 }];

    [ObservableProperty] private ISeries[] _topSectionsSeries = [];
    [ObservableProperty] private ICartesianAxis[] _topSectionsYAxes = [];
    [ObservableProperty] private ICartesianAxis[] _topSectionsXAxes = [new Axis { MinLimit = 0 }];

    [ObservableProperty] private ISeries[] _statusPieSeries = [];

    private string[] _topSectionLabels = [];

    partial void OnShowBurnDownForecastChanged(bool value)
    {
        _appSettings.Current.ShowBurnDownForecast = value;
        _ = PersistForecastPreferenceAsync();

        if (_lastStats is not null)
        {
            BuildBurnDownChart(_lastStats);
        }
    }

    private async Task PersistForecastPreferenceAsync()
    {
        try
        {
            await _appSettings.SaveAsync();
        }
        catch
        {
            // Non-fatal if preference cannot be written.
        }
    }

    [RelayCommand]
    public async Task LoadAsync()
    {
        var items = await _cache.GetAllItemsAsync();
        HasData = items.Count > 0;

        var stats = NcrStatsCalculator.Calculate(items, topSectionLimit: 10);
        _lastStats = stats;

        TotalItems = stats.TotalItems;
        ClosedItems = stats.ClosedItems;
        CloseOutPercentageText = $"{stats.CloseOutPercentage:0.0}%";
        NotReadyTotal = stats.NotReadyTotal;
        NotReadySplitText = $"NC: {stats.NotReadyNc} • CR: {stats.NotReadyCr} • Note: {stats.NotReadyNote}";
        ReadyCount = stats.ReadyCount;
        TbcAtSatCount = stats.TbcAtSatCount;
        HighPriorityOpenCount = stats.HighPriorityOpenCount;

        OwnerBreakdown.Clear();
        foreach (var row in stats.OwnerBreakdown)
        {
            OwnerBreakdown.Add(row);
        }

        BuildCharts(stats);
    }

    public void DrillDown(string? owner, string? witnessedStatus = null, string? type = null, bool onlyOpen = false)
    {
        var filter = new NcrFilterCriteria
        {
            ToBeActionedBy = string.Equals(owner, "Total", StringComparison.OrdinalIgnoreCase)
                ? null
                : NcrFilterCriteria.One(owner),
            WitnessedStatuses = NcrFilterCriteria.One(witnessedStatus),
            Types = NcrFilterCriteria.One(type),
            OnlyOpen = onlyOpen
        };
        _state.RequestNavigateToRegister(filter);
    }

    public void DrillDownOpenSection(string sectionName)
    {
        if (string.IsNullOrWhiteSpace(sectionName))
        {
            return;
        }

        _state.RequestNavigateToRegister(new NcrFilterCriteria
        {
            Sections = NcrFilterCriteria.One(sectionName.Trim()),
            OnlyOpen = true
        });
    }

    private void BuildCharts(NcrDashboardStats stats)
    {
        BuildBurnDownChart(stats);

        // 2. Open (Not Ready) Items by Owner stacked by Type (NC / CR / Note)
        var owners = stats.OwnerBreakdown.Where(r => !r.IsTotalRow && r.Total > 0).ToList();
        OwnerOpenSeries =
        [
            new StackedColumnSeries<int>
            {
                Name = "NC",
                Values = owners.Select(o => o.NotReadyNc).ToArray(),
                Fill = new SolidColorPaint(new SKColor(209, 52, 56))
            },
            new StackedColumnSeries<int>
            {
                Name = "CR",
                Values = owners.Select(o => o.NotReadyCr).ToArray(),
                Fill = new SolidColorPaint(new SKColor(216, 130, 14))
            },
            new StackedColumnSeries<int>
            {
                Name = "Note",
                Values = owners.Select(o => o.NotReadyNote).ToArray(),
                Fill = new SolidColorPaint(new SKColor(0, 120, 212))
            }
        ];
        OwnerOpenXAxes = [new Axis { Labels = owners.Select(o => o.Owner).ToArray(), TextSize = 12 }];

        // 3. Top 10 Open Plant Sections (Horizontal Bar Chart) — click a bar to filter Register
        var sections = stats.TopOpenSections.Reverse().ToList();
        _topSectionLabels = sections.Select(s => s.Name).ToArray();
        var topSectionsSeries = new RowSeries<int>
        {
            Name = "Open Items",
            Values = sections.Select(s => s.Count).ToArray(),
            Fill = new SolidColorPaint(new SKColor(0, 120, 212))
        };
        topSectionsSeries.ChartPointPointerDown += OnTopSectionPointDown;
        TopSectionsSeries = [topSectionsSeries];
        // Force every plant-section label (LiveCharts otherwise skips alternate labels when dense).
        TopSectionsYAxes =
        [
            new Axis
            {
                Labels = _topSectionLabels,
                TextSize = 11,
                MinStep = 1,
                ForceStepToMin = true
            }
        ];

        // 4. Witnessed Status Donut Chart
        var statusPalette = new Dictionary<string, SKColor>(StringComparer.OrdinalIgnoreCase)
        {
            ["Witnessed"] = new SKColor(16, 124, 16),
            ["Witnessed / Doc Only"] = new SKColor(56, 161, 105),
            ["Doc Only"] = new SKColor(104, 211, 145),
            ["Not Ready"] = new SKColor(209, 52, 56),
            ["Ready"] = new SKColor(0, 120, 212),
            ["Waiting"] = new SKColor(255, 185, 0),
            ["TBC @ SAT"] = new SKColor(135, 100, 184),
            ["N/A"] = new SKColor(140, 140, 140),
            ["RFIP"] = new SKColor(216, 130, 14)
        };

        StatusPieSeries = stats.StatusDistribution
            .Select(s => (ISeries)new PieSeries<int>
            {
                Name = $"{s.Name} ({s.Count})",
                Values = [s.Count],
                InnerRadius = 45,
                Fill = new SolidColorPaint(statusPalette.GetValueOrDefault(s.Name, new SKColor(100, 116, 139)))
            })
            .ToArray();
    }

    private void BuildBurnDownChart(NcrDashboardStats stats)
    {
        var showForecast = ShowBurnDownForecast;
        BurnDownForecastText = showForecast ? stats.Forecast.StatusMessage : string.Empty;

        if (stats.BurnDownSeries.Count == 0)
        {
            BurnDownSeries = [];
            BurnDownXAxes = [];
            return;
        }

        var history = stats.BurnDownSeries;
        var forecast = showForecast
            ? stats.Forecast.ForecastPoints
            : Array.Empty<BurnDownPoint>();
        var labels = history.Select(p => p.Date.ToString("dd MMM"))
            .Concat(forecast.Select(p => p.Date.ToString("dd MMM")))
            .ToArray();

        var histLen = history.Count;
        var totalLen = histLen + forecast.Count;

        int?[] PadHistory(Func<BurnDownPoint, int> selector) =>
            history.Select(p => (int?)selector(p))
                .Concat(Enumerable.Repeat((int?)null, forecast.Count))
                .ToArray();

        int?[] PadForecast(Func<BurnDownPoint, int> selector)
        {
            var values = new int?[totalLen];
            if (forecast.Count == 0)
            {
                return values;
            }

            // Bridge from last historical point so the dashed line connects.
            values[histLen - 1] = selector(history[^1]);
            for (var i = 0; i < forecast.Count; i++)
            {
                values[histLen + i] = selector(forecast[i]);
            }

            return values;
        }

        var series = new List<ISeries>
        {
            new LineSeries<int?>
            {
                Name = "Cumulative Raised",
                Values = PadHistory(p => p.CumulativeRaised),
                GeometrySize = 0,
                Fill = null,
                Stroke = new SolidColorPaint(new SKColor(0, 120, 212), 2.5f)
            },
            new LineSeries<int?>
            {
                Name = "Cumulative Closed",
                Values = PadHistory(p => p.CumulativeClosed),
                GeometrySize = 0,
                Fill = null,
                Stroke = new SolidColorPaint(new SKColor(16, 124, 16), 2.5f)
            },
            new LineSeries<int?>
            {
                Name = "Open Backlog",
                Values = PadHistory(p => p.RemainingOpen),
                GeometrySize = 0,
                Stroke = new SolidColorPaint(new SKColor(209, 52, 56), 2f),
                Fill = new SolidColorPaint(new SKColor(209, 52, 56, 40))
            }
        };

        if (forecast.Count > 0)
        {
            series.Add(new LineSeries<int?>
            {
                Name = "Forecast Closed",
                Values = PadForecast(p => p.CumulativeClosed),
                GeometrySize = 0,
                Fill = null,
                Stroke = new SolidColorPaint(new SKColor(16, 124, 16), 2f)
                {
                    PathEffect = new DashEffect([8f, 5f], 0)
                }
            });
            series.Add(new LineSeries<int?>
            {
                Name = "Forecast Open",
                Values = PadForecast(p => p.RemainingOpen),
                GeometrySize = 0,
                Fill = null,
                Stroke = new SolidColorPaint(new SKColor(209, 52, 56), 2f)
                {
                    PathEffect = new DashEffect([8f, 5f], 0)
                }
            });
        }

        BurnDownSeries = series.ToArray();
        BurnDownXAxes = [new Axis { Labels = labels, LabelsRotation = 35, TextSize = 11 }];
    }

    private void OnTopSectionPointDown(IChartView chart, ChartPoint point)
    {
        var index = point.Index;
        if (index < 0 || index >= _topSectionLabels.Length)
        {
            return;
        }

        DrillDownOpenSection(_topSectionLabels[index]);
    }
}
