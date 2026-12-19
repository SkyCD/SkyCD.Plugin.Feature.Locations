using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SkyCD.Plugin.Feature.Locations.Models;

/// <summary>Catalog-scoped location definitions stored as a catalog property array.</summary>
[JsonConverter(typeof(LocationDefinitionsConverter))]
public sealed class LocationDefinitions : List<LocationDefinition>
{
    /// <summary>The catalog property key that stores location definitions.</summary>
    public const string PropertyKey = "locationDefinitions";

    /// <summary>Creates an empty definition list.</summary>
    public LocationDefinitions()
    {
    }

    internal LocationDefinitions(IEnumerable<LocationDefinition> definitions) : base(definitions)
    {
    }

    /// <summary>Reads a stored definition array without throwing on malformed input.</summary>
    public static bool TryParse(object? stored, out LocationDefinitions model)
    {
        model = new LocationDefinitions();
        if (stored is LocationDefinitions existing)
        {
            model = new LocationDefinitions(existing);
            return true;
        }

        if (!TryEnumerate(stored, out var items))
        {
            return false;
        }

        var parsed = new LocationDefinitions();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in items)
        {
            if (!LocationDefinition.TryRead(item, out var definition) ||
                !ids.Add(definition.Id) || !names.Add(definition.Name))
            {
                return false;
            }

            parsed.Add(definition);
        }

        model = parsed;
        return true;
    }

    private static bool TryEnumerate(object? stored, out IEnumerable items)
    {
        switch (stored)
        {
            case JsonElement { ValueKind: JsonValueKind.Array } element:
                items = element.EnumerateArray().ToArray();
                return true;
            case string or null or byte[] or IDictionary or IDictionary<string, object?>:
                items = Array.Empty<object?>();
                return false;
            case IEnumerable enumerable:
                items = enumerable;
                return true;
            default:
                items = Array.Empty<object?>();
                return false;
        }
    }
}

/// <summary>Serializes location definitions as a JSON array and rejects malformed arrays.</summary>
public sealed class LocationDefinitionsConverter : JsonConverter<LocationDefinitions>
{
    /// <inheritdoc />
    public override bool HandleNull => true;

    /// <inheritdoc />
    public override LocationDefinitions Read(ref Utf8JsonReader reader, Type typeToConvert,
        JsonSerializerOptions options)
    {
        using var document = JsonDocument.ParseValue(ref reader);
        if (!LocationDefinitions.TryParse(document.RootElement, out var model))
        {
            throw new JsonException("Expected a valid location definition array.");
        }

        return model;
    }

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, LocationDefinitions value, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        foreach (var definition in value)
        {
            JsonSerializer.Serialize(writer, definition, options);
        }

        writer.WriteEndArray();
    }
}
