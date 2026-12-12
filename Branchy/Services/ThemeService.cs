using Avalonia;
using Avalonia.Styling;
using Branchy.Models;

namespace Branchy.Services;

public sealed class ThemeService : IThemeService
{
    private readonly ISettingsService _settings;

    public ThemeService(ISettingsService settings)
    {
        _settings = settings;
        ApplyTheme(settings.GetTheme());
    }

    public void ToggleTheme()
    {
        var theme = _settings.GetTheme() == AppTheme.Dark ? AppTheme.Light : AppTheme.Dark;
        _settings.SetTheme(theme);
        ApplyTheme(theme);
    }

    private static void ApplyTheme(AppTheme theme)
    {
        var application = Application.Current
            ?? throw new InvalidOperationException("ThemeService needs a running Avalonia application.");

        application.RequestedThemeVariant = theme switch
        {
            AppTheme.Light => ThemeVariant.Light,
            AppTheme.Dark => ThemeVariant.Dark,
            _ => throw new ArgumentOutOfRangeException(nameof(theme), theme, "Unknown theme.")
        };
    }
}
