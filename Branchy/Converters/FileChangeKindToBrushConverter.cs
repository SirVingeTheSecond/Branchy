using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Branchy.Models;

namespace Branchy.Converters;

public class FileChangeKindToBrushConverter : IValueConverter
{
    public static readonly FileChangeKindToBrushConverter Instance = new();

    private static readonly IBrush Modified = new ImmutableSolidColorBrush(Color.Parse("#8A5209"));
    private static readonly IBrush Added = new ImmutableSolidColorBrush(Color.Parse("#2E7D32"));
    private static readonly IBrush Deleted = new ImmutableSolidColorBrush(Color.Parse("#C00000"));
    private static readonly IBrush Neutral = new ImmutableSolidColorBrush(Color.Parse("#5B5B5B"));

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        FileChangeKind.Modified => Modified,
        FileChangeKind.Added => Added,
        FileChangeKind.Deleted => Deleted,
        FileChangeKind.Renamed or FileChangeKind.Untracked => Neutral,
        _ => throw new ArgumentOutOfRangeException(nameof(value), value, "Expected a file change kind.")
    };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException("The badge color cannot be converted back to a kind of change.");
}
