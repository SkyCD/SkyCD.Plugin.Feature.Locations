using System;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SkyCD.Plugin.Feature.Locations.Models;

/// <summary>A reference from an item to a catalog-level location definition.</summary>
[JsonConverter(typeof(LocationReferenceConverter))]
public sealed record LocationReference
{
    /// <summary>The catalog property key that stores an item location reference.</summary>
    public const string PropertyKey = "LocationId";

    /// <summary>The referenced location definition identifier.</summary>
    public string Id { get; init; } = string.Empty;

    /// <summary>Reads a stored location reference without throwing on malformed input.</summary>
    public static bool TryParse(object? stored, out LocationReference model)
    {
        model = new LocationReference();
        var id = stored switch
        {
            LocationReference reference => reference.Id,
            string text => text,
            JsonElement { ValueKind: JsonValueKind.String } element => element.GetString(),
            _ => null
        };
        if (!LocationSnapshotFactory.IsValidId(id))
        {
            return false;
        }

        model = new LocationReference { Id = id!.Trim() };
        return true;
    }
}

/// <summary>Serializes a location reference as its scalar identifier.</summary>
public sealed class LocationReferenceConverter : JsonConverter<LocationReference>
{
    /// <inheritdoc />
    public override LocationReference Read(ref Utf8JsonReader reader, Type typeToConvert,
        JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.String)
        {
            throw new JsonException("Expected a location identifier string.");
        }

        var id = reader.GetString();
        if (!LocationSnapshotFactory.IsValidId(id))
        {
            throw new JsonException("Expected a valid location identifier.");
        }

        return new LocationReference { Id = id!.Trim() };
    }

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, LocationReference value, JsonSerializerOptions options)
    {
        if (!LocationSnapshotFactory.IsValidId(value.Id))
        {
            throw new JsonException("Expected a valid location identifier.");
        }

        writer.WriteStringValue(value.Id);
    }
}
