using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Linq.Expressions;
using SkyCD.SDK.UI.Catalog.Columns;
using SkyCD.SDK.UI.Catalog.Columns.Exceptions;
using SkyCD.SDK.Database.Catalog.Items;

namespace SkyCD.Plugin.Feature.Locations.Models;

internal sealed class LocationColumn(LocationsPlugin plugin, string key, string title) : IDetailsColumn
{
    public string Key => key;
    public string Title => title;
    public int Order => 56;
    public bool IsVisibleInDetails => true;
    public IReadOnlyCollection<CatalogComparisonMethod> SupportedExpressions =>
    [
        CatalogComparisonMethod.Contains, CatalogComparisonMethod.Equals, CatalogComparisonMethod.NotEquals,
        CatalogComparisonMethod.StartsWith, CatalogComparisonMethod.EndsWith, CatalogComparisonMethod.GreaterThan,
        CatalogComparisonMethod.GreaterThanOrEqual, CatalogComparisonMethod.LessThan, CatalogComparisonMethod.LessThanOrEqual,
        CatalogComparisonMethod.IsMissing, CatalogComparisonMethod.IsPresent
    ];
    public string? GetValue(CatalogItem item) => plugin.EffectiveLocationName(item);

    public Expression<Func<CatalogItem, bool>> BuildFilter(CatalogComparisonMethod comparisonMethod, string searchTerm)
    {
        if (!SupportedExpressions.Contains(comparisonMethod))
        {
            throw new UnsupportedCatalogComparisonException(comparisonMethod);
        }

        return item => CompareValue(GetValue(item), comparisonMethod, searchTerm);
    }

    private static bool CompareValue(string? value, CatalogComparisonMethod comparison, string term)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return comparison == CatalogComparisonMethod.IsMissing;
        }

        return comparison switch
        {
            CatalogComparisonMethod.IsPresent => true,
            CatalogComparisonMethod.Contains => value.Contains(term, StringComparison.OrdinalIgnoreCase),
            CatalogComparisonMethod.Equals => string.Equals(value, term, StringComparison.OrdinalIgnoreCase),
            CatalogComparisonMethod.NotEquals => !string.Equals(value, term, StringComparison.OrdinalIgnoreCase),
            CatalogComparisonMethod.StartsWith => value.StartsWith(term, StringComparison.OrdinalIgnoreCase),
            CatalogComparisonMethod.EndsWith => value.EndsWith(term, StringComparison.OrdinalIgnoreCase),
            CatalogComparisonMethod.IsMissing => false,
            _ => CompareNumbers(value, comparison, term)
        };
    }

    private static bool CompareNumbers(string value, CatalogComparisonMethod comparison, string term)
    {
        if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var left) ||
            !double.TryParse(term, NumberStyles.Float, CultureInfo.InvariantCulture, out var right))
        {
            return false;
        }

        return comparison switch
        {
            CatalogComparisonMethod.GreaterThan => left > right,
            CatalogComparisonMethod.GreaterThanOrEqual => left >= right,
            CatalogComparisonMethod.LessThan => left < right,
            CatalogComparisonMethod.LessThanOrEqual => left <= right,
            _ => false
        };
    }
}
