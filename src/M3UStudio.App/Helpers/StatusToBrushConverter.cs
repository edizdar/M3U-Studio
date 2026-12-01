using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;
using M3UStudio.Core.Models;

namespace M3UStudio.App.Helpers;

public sealed class StatusToBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush OnlineBrush = CreateFrozenBrush(16, 185, 129);
    private static readonly SolidColorBrush OfflineBrush = CreateFrozenBrush(239, 68, 68);
    private static readonly SolidColorBrush WarningBrush = CreateFrozenBrush(245, 158, 11);
    private static readonly SolidColorBrush CheckingBrush = CreateFrozenBrush(59, 130, 246);
    private static readonly SolidColorBrush UnknownBrush = CreateFrozenBrush(148, 163, 184);

    private static SolidColorBrush CreateFrozenBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is LinkCheckStatus status)
        {
            return status switch
            {
                LinkCheckStatus.Online => OnlineBrush,
                LinkCheckStatus.Offline => OfflineBrush,
                LinkCheckStatus.Timeout => WarningBrush,
                LinkCheckStatus.Error => WarningBrush,
                LinkCheckStatus.Checking => CheckingBrush,
                _ => UnknownBrush
            };
        }
        return UnknownBrush;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => Binding.DoNothing;
}
