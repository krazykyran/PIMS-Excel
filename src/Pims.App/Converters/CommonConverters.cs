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

internal static class ThemeBrushLookup
{
    public static Brush Get(string key, Color fallback)
    {
        if (Application.Current?.Resources.TryGetValue(key, out var value) == true &&
            value is Brush brush)
        {
            return brush;
        }

        return new SolidColorBrush(fallback);
    }
}

public sealed class PriorityToBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) =>
        (value as string)?.Trim().ToUpperInvariant() switch
        {
            "HIGH" => ThemeBrushLookup.Get("PriorityHighBrush", Color.FromArgb(255, 209, 52, 56)),
            "MEDIUM" => ThemeBrushLookup.Get("PriorityMediumBrush", Color.FromArgb(255, 216, 130, 14)),
            "LOW" => ThemeBrushLookup.Get("PriorityLowBrush", Color.FromArgb(255, 16, 124, 16)),
            _ => ThemeBrushLookup.Get("PriorityDefaultBrush", Color.FromArgb(255, 110, 110, 110))
        };

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException();
}

public sealed class StatusToBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) =>
        (value as string)?.Trim().ToUpperInvariant() switch
        {
            "WITNESSED" or "WITNESSED / DOC ONLY" or "DOC ONLY" =>
                ThemeBrushLookup.Get("StatusClosedBrush", Color.FromArgb(255, 16, 124, 16)),
            "READY" => ThemeBrushLookup.Get("StatusReadyBrush", Color.FromArgb(255, 0, 120, 212)),
            "NOT READY" or "RFIP" =>
                ThemeBrushLookup.Get("StatusOpenBrush", Color.FromArgb(255, 209, 52, 56)),
            "WAITING" => ThemeBrushLookup.Get("StatusWaitingBrush", Color.FromArgb(255, 216, 130, 14)),
            "TBC @ SAT" => ThemeBrushLookup.Get("StatusSatBrush", Color.FromArgb(255, 135, 100, 184)),
            _ => ThemeBrushLookup.Get("StatusNeutralBrush", Color.FromArgb(255, 110, 110, 110))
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
    public object Convert(object value, Type targetType, object parameter, string language) =>
        value is CacheDiffKind kind
            ? kind switch
            {
                CacheDiffKind.LocalAdded or CacheDiffKind.LocalModified =>
                    ThemeBrushLookup.Get("DiffPushBrush", Color.FromArgb(255, 200, 100, 10)),
                CacheDiffKind.RemoteAdded or CacheDiffKind.RemoteModified =>
                    ThemeBrushLookup.Get("DiffPullBrush", Color.FromArgb(255, 15, 123, 95)),
                CacheDiffKind.Conflict =>
                    ThemeBrushLookup.Get("DiffConflictBrush", Color.FromArgb(255, 196, 43, 28)),
                _ => ThemeBrushLookup.Get("DiffNeutralBrush", Color.FromArgb(255, 100, 116, 139))
            }
            : ThemeBrushLookup.Get("DiffNeutralBrush", Color.FromArgb(255, 100, 116, 139));

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException();
}

public sealed class ChangedToLocalDiffBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) =>
        value is true
            ? ThemeBrushLookup.Get("DiffLocalChangedBgBrush", Color.FromArgb(52, 234, 150, 20))
            : ThemeBrushLookup.Get("DiffUnchangedBgBrush", Color.FromArgb(14, 100, 116, 139));

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException();
}

public sealed class ChangedToRemoteDiffBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) =>
        value is true
            ? ThemeBrushLookup.Get("DiffRemoteChangedBgBrush", Color.FromArgb(46, 16, 155, 115))
            : ThemeBrushLookup.Get("DiffUnchangedBgBrush", Color.FromArgb(14, 100, 116, 139));

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException();
}
