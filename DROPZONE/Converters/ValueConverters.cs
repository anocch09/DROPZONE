using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using DROPZONE.Models;

namespace DROPZONE.Converters;

public sealed class BoolToVisibilityConverter : IValueConverter
{
    public bool Invert { get; set; }

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var flag = value is bool b && b;
        if (Invert || string.Equals(parameter as string, "Invert", StringComparison.OrdinalIgnoreCase))
        {
            flag = !flag;
        }

        return flag ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => value is Visibility v && v == Visibility.Visible;
}

public sealed class NullToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var hasValue = value is not null && (value is not string s || !string.IsNullOrWhiteSpace(s));
        var invert = string.Equals(parameter as string, "Invert", StringComparison.OrdinalIgnoreCase);
        if (invert)
        {
            hasValue = !hasValue;
        }

        return hasValue ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => Binding.DoNothing;
}

public sealed class ByteSizeConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not long bytes)
        {
            return "0 B";
        }

        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double val = Math.Max(0, bytes);
        var idx = 0;
        while (val >= 1024 && idx < units.Length - 1)
        {
            val /= 1024.0;
            idx++;
        }

        return idx == 0 ? $"{bytes} B" : $"{val:0.#} {units[idx]}";
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => Binding.DoNothing;
}

public sealed class DevicePaletteToBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var key = value as string ?? "Green";
        var role = parameter as string ?? "Foreground";

        return (key, role) switch
        {
            ("Green", "Background") => CreateBrush("#1E3323"),
            ("Green", "Border") => CreateBrush("#3B6344"),
            ("Green", _) => CreateBrush("#8CF5A1"),

            ("Purple", "Background") => CreateBrush("#282339"),
            ("Purple", "Border") => CreateBrush("#4E4570"),
            ("Purple", _) => CreateBrush("#A69AF0"),

            ("Coral", "Background") => CreateBrush("#342326"),
            ("Coral", "Border") => CreateBrush("#634045"),
            ("Coral", _) => CreateBrush("#E5999F"),

            ("Blue", "Background") => CreateBrush("#1F2B35"),
            ("Blue", "Border") => CreateBrush("#3A5266"),
            ("Blue", _) => CreateBrush("#7EB6DB"),

            ("Amber", "Background") => CreateBrush("#312D1E"),
            ("Amber", "Border") => CreateBrush("#5E5637"),
            ("Amber", _) => CreateBrush("#DAC774"),

            _ => CreateBrush("#8CF5A1")
        };
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => Binding.DoNothing;

    private static SolidColorBrush CreateBrush(string hex)
    {
        var brush = (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
        brush.Freeze();
        return brush;
    }
}

public sealed class TransferStatusToBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var status = value is TransferStatus ts ? ts : TransferStatus.Completed;
        var hex = status switch
        {
            TransferStatus.Completed => "#83E99A",
            TransferStatus.Transferring => "#8CF5A1",
            TransferStatus.PendingApproval => "#DAC774",
            TransferStatus.Rejected or TransferStatus.Cancelled => "#A0A6A3",
            TransferStatus.Failed => "#E57A7A",
            _ => "#A0A6A3"
        };

        var brush = (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
        brush.Freeze();
        return brush;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => Binding.DoNothing;
}

public sealed class RelativeTimeConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not DateTime utc)
        {
            return string.Empty;
        }

        var local = utc.Kind == DateTimeKind.Utc ? utc.ToLocalTime() : utc;
        var diff = DateTime.Now - local;
        if (diff.TotalMinutes < 1) return "Just now";
        if (diff.TotalHours < 1) return $"{(int)diff.TotalMinutes}m ago";
        if (diff.TotalDays < 1) return local.ToString("HH:mm");
        return local.ToString("MMM d");
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => Binding.DoNothing;
}
