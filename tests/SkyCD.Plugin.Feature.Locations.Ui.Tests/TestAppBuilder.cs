using System;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Themes.Simple;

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
        public override void Initialize()
        {
            var tokens = new Uri("avares://SkyCD.Plugin.Feature.Locations.Ui.Tests/Styles/DesignTokens.axaml");
            Resources.MergedDictionaries.Add(new ResourceInclude(tokens) { Source = tokens });
            Styles.Add(new SimpleTheme());
            foreach (var style in new[]
                     {
                         "GlobalStyles",
                         "ButtonStyles",
                     })
            {
                var uri = new Uri($"avares://SkyCD.Plugin.Feature.Locations.Ui.Tests/Styles/{style}.axaml");
                Styles.Add(new StyleInclude(uri) { Source = uri });
            }
        }
    }
}
