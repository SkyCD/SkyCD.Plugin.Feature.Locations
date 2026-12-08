using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Xunit;

namespace SkyCD.Plugin.Feature.Locations.Tests;

/// <summary>
/// Guards that the plugin's contributed Locations page follows the shared Options list pattern: a
/// right-aligned glyph action row for Add, a bordered table with a bold header row, divided rows and
/// per-row Edit and Delete actions.
/// </summary>
public sealed class LocationsViewLayoutTests
{
    private static readonly XNamespace Avalonia = "https://github.com/avaloniaui";

    [Fact]
    public void LocationsView_ActionRow_KeepsGlyphAddOnly()
    {
        var document = XDocument.Parse(ReadView());

        var actions = Assert.Single(document.Descendants(Avalonia + "StackPanel"),
            panel => (string?)panel.Attribute("HorizontalAlignment") == "Right" &&
                     panel.Elements(Avalonia + "Button").Any(button =>
                         (string?)button.Attribute("Command") == "{Binding AddLocationCommand}"));
        Assert.Equal("Right", (string?)actions.Attribute("HorizontalAlignment"));

        var add = Assert.Single(actions.Elements(Avalonia + "Button"));
        Assert.Equal("+", (string?)add.Attribute("Content"));
        Assert.Equal("icon-action", (string?)add.Attribute("Classes"));
        Assert.Equal("28", (string?)add.Attribute("Height"));
        Assert.Equal("{DynamicResource SkyFontSubtitle}", (string?)add.Attribute("FontSize"));
        Assert.Contains("LocationsKeys.AddLocationTooltip", (string?)add.Attribute("ToolTip.Tip"), StringComparison.Ordinal);
        Assert.Equal((string?)add.Attribute("ToolTip.Tip"), (string?)add.Attribute("AutomationProperties.Name"));
    }

    [Fact]
    public void LocationsView_UsesPerRowActionsAndNeverMerges()
    {
        var document = XDocument.Parse(ReadView());

        Assert.DoesNotContain(document.Descendants(Avalonia + "Button"),
            button => ((string?)button.Attribute("Command"))?.Contains("Merge", StringComparison.Ordinal) == true);

        var rowButtons = Assert.Single(document.Descendants(Avalonia + "DataTemplate"))
            .Descendants(Avalonia + "Button").ToArray();
        Assert.Equal(2, rowButtons.Length);

        foreach (var command in new[] { "EditLocationCommand", "DeleteLocationCommand" })
        {
            var button = Assert.Single(rowButtons,
                element => ((string?)element.Attribute("Command"))?.EndsWith($".{command}}}", StringComparison.Ordinal) == true);
            Assert.Equal("{Binding}", (string?)button.Attribute("CommandParameter"));
            Assert.Equal("grid-editor", (string?)button.Attribute("Classes"));
            Assert.NotNull((string?)button.Attribute("ToolTip.Tip"));
            Assert.Equal((string?)button.Attribute("ToolTip.Tip"), (string?)button.Attribute("AutomationProperties.Name"));
        }
    }

    [Fact]
    public void LocationsView_UsesSharedGridCellsForNamesUsageAndActions()
    {
        var document = XDocument.Parse(ReadView());
        XNamespace grids = "clr-namespace:SkyCD.UI.Controls.Grids;assembly=SkyCD.UI";
        var table = Assert.Single(document.Descendants(grids + "SkyGrid"));
        Assert.Equal("{Binding Locations}", (string?)table.Attribute("ItemsSource"));

        var headers = Assert.Single(table.Elements(grids + "SkyGrid.Header"))
            .Descendants(Avalonia + "TextBlock")
            .Select(text => (string?)text.Attribute("Text"));
        Assert.Contains(headers, text => text?.Contains("LocationsKeys.NameColumn", StringComparison.Ordinal) == true);
        Assert.Contains(headers, text => text?.Contains("LocationsKeys.UsageColumn", StringComparison.Ordinal) == true);
        Assert.Contains(headers, text => text?.Contains("i18n:UiKeys.Actions", StringComparison.Ordinal) == true);

        var cells = Assert.Single(table.Descendants(Avalonia + "DataTemplate"))
            .Descendants(Avalonia + "Border").ToArray();
        Assert.Equal(3, cells.Length);
        Assert.Equal("grid-cell", (string?)cells[0].Attribute("Classes"));
        Assert.Single(cells[0].Elements(Avalonia + "TextBlock"),
            text => (string?)text.Attribute("Text") == "{Binding Name}");
        Assert.Equal("grid-cell", (string?)cells[1].Attribute("Classes"));
        Assert.Single(cells[1].Elements(Avalonia + "TextBlock"),
            text => (string?)text.Attribute("Text") == "{Binding UsageText}");
        Assert.Equal("grid-cell last editor", (string?)cells[2].Attribute("Classes"));
        Assert.Contains(table.Descendants(Avalonia + "ColumnDefinition"),
            column => (string?)column.Attribute("Width") == "{DynamicResource SkyGridActionsColumnWidth}");
    }

    [Fact]
    public void LocationsView_KeepsLiteralTypographyAndSpacingOutOfTheMarkup()
    {
        var markup = ReadView();

        Assert.DoesNotMatch(new Regex("(FontSize|Spacing|RowSpacing|ColumnSpacing)=\"[0-9.]+\""), markup);
        Assert.DoesNotMatch(new Regex("(Margin|Padding)=\"[0-9.]+\""), markup);
    }

    private static string ReadView() =>
        File.ReadAllText(Path.Combine(FindRepoRoot(), "src", "SkyCD.Plugin.Feature.Locations", "Views", "LocationsView.axaml"));

    private static string FindRepoRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            if (File.Exists(Path.Combine(current.FullName, "SkyCD.slnx")))
            {
                return current.FullName;
            }

            current = current.Parent;
        }

        throw new DirectoryNotFoundException("Repository root with SkyCD.slnx was not found.");
    }
}
