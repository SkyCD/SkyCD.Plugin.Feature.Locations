using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using SkyCD.UI.Styles;

[assembly: AvaloniaTestApplication(typeof(SkyCD.Plugin.Feature.Locations.Ui.Tests.TestAppBuilder))]

namespace SkyCD.Plugin.Feature.Locations.Ui.Tests;

public static class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<TestApplication>().UseHeadless(new AvaloniaHeadlessPlatformOptions());

    // Mirrors src/SkyCD.App/App.axaml so templated controls realize their item containers and
    // DynamicResource lookups see the same SimpleTheme, design tokens and style dictionaries.
    private sealed class TestApplication : Application
    {
        public override void Initialize() => Styles.Add(new SkyCdTheme());
    }
}
