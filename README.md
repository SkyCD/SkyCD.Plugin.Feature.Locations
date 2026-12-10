# SkyCD Locations

Manage reusable storage locations from **Options → Location presets**. You can apply
a preset when adding entries to a catalog. The plugin also adds a location column and
a location search field for entries in the active catalog.

Install **Locations** from **Options → Plugins → Browse** in SkyCD.

## Development

Use .NET 10. Check out [SkyCD](https://github.com/SkyCD/SkyCD) at
`main` under `.host/SkyCD`, or point
the MSBuild property `SkyCDHostRoot` at that checkout. Restore requires access to the
SkyCD GitHub Packages feed.

Build and test with `dotnet build SkyCD.slnx -c Release` and
`dotnet test SkyCD.slnx -c Release --no-build`.

Licensed under Apache 2.0. See [NOTICE](NOTICE) for the original SkyCD redistribution
notice and [map attribution](src/SkyCD.Plugin.Feature.Locations/Assets/world-land.md)
for the bundled Natural Earth artwork.
