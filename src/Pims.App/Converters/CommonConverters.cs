using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media;
using Pims.Core.Models;
using Windows.UI;

namespace Pims.App.Converters;

public sealed class BoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) =>
        value is true ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        value is Visibility.Visible;
}

public sealed class InverseBoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) =>
        value is true ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        value is Visibility.Collapsed;
}

public sealed class NullToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) =>
        value is not null && (value is not string s || !string.IsNullOrWhiteSpace(s))
            ? Visibility.Visible
            : Visibility.Collapsed;

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException();
}

public sealed class DateOnlyToStringConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) =>
        value is DateOnly d ? d.ToString("dd/MM/yyyy") : string.Empty;

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException();
}

public sealed class PriorityToBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush HighBrush = new(Color.FromArgb(255, 209, 52, 56));
    private static readonly SolidColorBrush MediumBrush = new(Color.FromArgb(255, 216, 130, 14));
    private static readonly SolidColorBrush LowBrush = new(Color.FromArgb(255, 16, 124, 16));
    private static readonly SolidColorBrush DefaultBrush = new(Color.FromArgb(255, 110, 110, 110));

    public object Convert(object value, Type targetType, object parameter, string language) =>
        (value as string)?.Trim().ToUpperInvariant() switch
        {
            "HIGH" => HighBrush,
            "MEDIUM" => MediumBrush,
            "LOW" => LowBrush,
            _ => DefaultBrush
        };

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException();
}

public sealed class StatusToBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush ClosedBrush = new(Color.FromArgb(255, 16, 124, 16));
    private static readonly SolidColorBrush ReadyBrush = new(Color.FromArgb(255, 0, 120, 212));
    private static readonly SolidColorBrush OpenBrush = new(Color.FromArgb(255, 209, 52, 56));
    private static readonly SolidColorBrush SatBrush = new(Color.FromArgb(255, 135, 100, 184));
    private static readonly SolidColorBrush NeutralBrush = new(Color.FromArgb(255, 110, 110, 110));

    public object Convert(object value, Type targetType, object parameter, string language) =>
        (value as string)?.Trim().ToUpperInvariant() switch
        {
            "WITNESSED" or "WITNESSED / DOC ONLY" or "DOC ONLY" => ClosedBrush,
            "READY" => ReadyBrush,
            "NOT READY" or "RFIP" => OpenBrush,
            "TBC @ SAT" => SatBrush,
            _ => NeutralBrush
        };

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException();
}

public sealed class ProviderTypeToLabelConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) =>
        value is RemoteProviderType pt
            ? pt switch
            {
                RemoteProviderType.LocalExcel => "Local / OneDrive Excel",
                RemoteProviderType.SharePointExcel => "SharePoint (via Desktop Excel)",
                RemoteProviderType.SqlServer => "Local / Cloud SQL Server",
                _ => pt.ToString()
            }
            : value?.ToString() ?? string.Empty;

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException();
}

public sealed class CacheDiffKindToBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush PushBrush = new(Color.FromArgb(255, 200, 100, 10));     // #C8640A
    private static readonly SolidColorBrush PullBrush = new(Color.FromArgb(255, 15, 123, 95));      // #0F7B5F
    private static readonly SolidColorBrush ConflictBrush = new(Color.FromArgb(255, 196, 43, 28));  // #C42B1C
    private static readonly SolidColorBrush NeutralBrush = new(Color.FromArgb(255, 100, 116, 139));

    public object Convert(object value, Type targetType, object parameter, string language) =>
        value is CacheDiffKind kind
            ? kind switch
            {
                CacheDiffKind.LocalAdded or CacheDiffKind.LocalModified => PushBrush,
                CacheDiffKind.RemoteAdded or CacheDiffKind.RemoteModified => PullBrush,
                CacheDiffKind.Conflict => ConflictBrush,
                _ => NeutralBrush
            }
            : NeutralBrush;

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException();
}

public sealed class ChangedToLocalDiffBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush ChangedBrush = new(Color.FromArgb(52, 234, 150, 20));
    private static readonly SolidColorBrush UnchangedBrush = new(Color.FromArgb(14, 100, 116, 139));

    public object Convert(object value, Type targetType, object parameter, string language) =>
        value is true ? ChangedBrush : UnchangedBrush;

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException();
}

public sealed class ChangedToRemoteDiffBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush ChangedBrush = new(Color.FromArgb(46, 16, 155, 115));
    private static readonly SolidColorBrush UnchangedBrush = new(Color.FromArgb(14, 100, 116, 139));

    public object Convert(object value, Type targetType, object parameter, string language) =>
        value is true ? ChangedBrush : UnchangedBrush;

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException();
}
