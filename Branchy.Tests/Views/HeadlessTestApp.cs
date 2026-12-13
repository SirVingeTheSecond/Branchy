using Avalonia;
using Avalonia.Headless;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Themes.Fluent;

namespace Branchy.Tests.Views;

/// <summary>
/// Gives the views the theme, the resources and the styles of Branchy's App.
/// Branchy's App is not used because it needs a desktop lifetime and creates the real services.
/// </summary>
public sealed class HeadlessTestApp : Application
{
    private static readonly Uri BaseUri = new("avares://Branchy.Tests/");

    /// <summary>
    /// The one session of all view tests.
    /// It is never disposed because disposing it does not return.
    /// </summary>
    public static HeadlessUnitTestSession Session { get; } = HeadlessUnitTestSession.StartNew(typeof(HeadlessTestApp));

    public override void Initialize()
    {
        Styles.Add(new FluentTheme());
        Resources.MergedDictionaries.Add(new ResourceInclude(BaseUri) { Source = new Uri("avares://Branchy/Themes/Resources.axaml") });
        Styles.Add(new StyleInclude(BaseUri) { Source = new Uri("avares://Branchy/Themes/Styles.axaml") });
    }
}
