using SkyCD.SDK.Services;
using SkyCD.TestSupport;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using SkyCD.Plugin.Feature.Locations.Models;
using SkyCD.SDK.Localization;
using Xunit;
using YamlDotNet.Serialization;

namespace SkyCD.Plugin.Feature.Locations.Tests;

public sealed class LocalizationCatalogTests
{
    [Fact]
    public void SupportedCulturesAreEnglishAndLithuanian()
    {
        Assert.Equivalent(new[] { "en", "lt" }, RegisteredCatalog().GetSupportedCultures());
    }

    [Fact]
    public void CatalogServesOnlyTheRequestedLanguage()
    {
        var catalogs = RegisteredCatalog();

        Assert.Contains("New location", catalogs.GetCatalog("en"));
        Assert.DoesNotContain("Nauja vieta", catalogs.GetCatalog("en"));
        Assert.Contains("Nauja vieta", catalogs.GetCatalog("lt"));
    }

    [Fact]
    public void UnknownCultureReturnsNullSoTheHostFallsBackToEnglish()
    {
        Assert.Null(RegisteredCatalog().GetCatalog("fr"));
    }

    [Fact]
    public void BlankCultureIsRejected()
    {
        Assert.Throws<ArgumentException>(() => RegisteredCatalog().GetCatalog(" "));
    }

    [Fact]
    public void CatalogsParseToIdenticalFlatKeySets()
    {
        var catalogs = RegisteredCatalog();
        var english = Parse(catalogs.GetCatalog("en")!);
        var lithuanian = Parse(catalogs.GetCatalog("lt")!);

        Assert.Equivalent(english.Keys, lithuanian.Keys);
        Assert.All(english.Values, value => Assert.NotNull(value));
    }

    [Fact]
    public void EnglishCatalogCoversEveryKey()
    {
        var english = Parse(RegisteredCatalog().GetCatalog("en")!);
        Assert.Equal("plugins.feature.locations", LocationsKeys.Namespace);
        var fields = typeof(LocationsKeys).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field.IsLiteral)
            .Select(field => (string)field.GetRawConstantValue()!);

        Assert.NotEmpty(fields);
        foreach (var key in fields)
        {
            Assert.DoesNotContain(LocationsKeys.Namespace, key);
            Assert.True(english.ContainsKey(key), $"Missing key: {key}");
        }
    }

    internal static EmbeddedTranslationCatalog RegisteredCatalog()
    {
        var registry = new RecordingRegistry();
        _ = new LocationsPlugin(UnusedHttpClient.Instance, new TestLocationDatabase(), translations: registry);
        return Assert.IsType<EmbeddedTranslationCatalog>(registry.Registered);
    }

    private sealed class RecordingRegistry : ITranslationService
    {
        public EmbeddedTranslationCatalog? Registered { get; private set; }

        public void RegisterCatalog(EmbeddedTranslationCatalog catalog) => Registered = catalog;

        public System.Collections.Generic.IReadOnlyList<SkyCD.SDK.Capabilities.AutoTranslation.ConfiguredAutomaticTranslator>
            ConfiguredAutomaticTranslators => [];

        public System.Threading.Tasks.Task<string> DoAutomaticTranslatationAsync(string serviceId, string text,
            string? langFrom, string langTo, System.Threading.CancellationToken cancellationToken = default)
            => throw new System.NotSupportedException();
    }

    private static Dictionary<string, string?> Parse(string yaml)
    {
        var parsed = new DeserializerBuilder().WithDuplicateKeyChecking().Build()
            .Deserialize<Dictionary<string, object?>>(yaml);
        var flat = new Dictionary<string, string?>(StringComparer.Ordinal);
        Flatten(parsed, null, flat);
        return flat;
    }

    private static void Flatten(IDictionary<string, object?> node, string? prefix, Dictionary<string, string?> flat)
    {
        foreach (var pair in node)
        {
            var key = prefix is null ? pair.Key : prefix + "." + pair.Key;
            if (pair.Value is IDictionary<object, object> children)
            {
                var nested = new Dictionary<string, object?>(StringComparer.Ordinal);
                foreach (var child in children)
                {
                    nested.Add((string)child.Key, child.Value);
                }

                Flatten(nested, key, flat);
            }
            else
            {
                flat[key] = pair.Value?.ToString();
            }
        }
    }
}
