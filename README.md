[![License](https://img.shields.io/github/license/SkyCD/SkyCD.Plugin.Feature.Locations?style=flat-square)](LICENSE)
[![Latest release](https://img.shields.io/github/v/release/SkyCD/SkyCD.Plugin.Feature.Locations?style=flat-square)](https://github.com/SkyCD/SkyCD.Plugin.Feature.Locations/releases)
[![Build status](https://img.shields.io/github/actions/workflow/status/SkyCD/SkyCD.Plugin.Feature.Locations/plugin-tests.yml?branch=main&style=flat-square)](https://github.com/SkyCD/SkyCD.Plugin.Feature.Locations/actions/workflows/plugin-tests.yml?branch=main)
[![Downloads](https://img.shields.io/github/downloads/SkyCD/SkyCD.Plugin.Feature.Locations/total?style=flat-square)](https://github.com/SkyCD/SkyCD.Plugin.Feature.Locations/releases)
[![SkyCD v3.0+](https://img.shields.io/badge/SkyCD-v3.0%2B-blue?style=flat-square)](https://github.com/SkyCD/SkyCD/releases)

# Locations

Locations keeps a list of your favorite places (an office, a warehouse, a photo studio) and lets you attach one to any catalog entry. Once an entry carries a location, the catalog shows it in a **Location** column and the **Location** search field finds every entry stored at that place.

![SkyCD Options dialog with the Location presets page open](.github/images/locations-options.png)

## Installation

### From the SkyCD marketplace (recommended)

1. Open SkyCD and go to **Options → Plugins**.
2. Search for "Locations" in the marketplace and choose **Install**.
3. SkyCD activates the plugin; restart is not required.

### Manual installation

1. Download the latest `SkyCD.Plugin.Feature.Locations.<version>.nupkg` from the [releases page](https://github.com/SkyCD/SkyCD.Plugin.Feature.Locations/releases).
2. A `.nupkg` file is a ZIP archive: extract it and copy the contents of `lib/` into a new folder under your SkyCD plugin folder (set under **Options → Plugins → Plugin folder**).
3. In **Options → Plugins**, rescan the plugin folder if SkyCD does not pick the plugin up.

## Usage

1. Open **Options → Location presets** and press **+**.
2. Name the preset (for example *Main Office*). Optionally fill in address, city, country, floor and unit (the address lookup completes city and country for you) and drop a pin on the built-in world map if you want exact coordinates. Save.
3. Add files to a catalog with **File → Add to catalog**; the dialog's *Physical location* picker now lists *Main Office*. Choose it and finish the add.
4. In the catalog, the **Location** column shows *Main Office* next to the entry, and **Advanced search → Location** returns every entry stored at that place.

## Configuration

The plugin adds one page, **Options → Location presets** (screenshot above).

- The list shows every saved preset with edit (pencil) and delete (trash) actions; deleting asks for confirmation first.
- The location editor requires a **Location name**. **Address** can be looked up online and fills city and country; **Floor** and **Unit** label a sub-area; the map panel pins exact latitude and longitude and stays usable offline once coordinates exist.
- Presets live in the plugin's own SkyCD database, so they survive catalog changes and are offered in every catalog.

## License

[Apache-2.0](LICENSE). Bundled dependencies retain their own licenses:

- [BruTile](third-party-licenses/BruTile) (Apache-2.0)
- [CommunityToolkit.Mvvm](third-party-licenses/CommunityToolkit.Mvvm) (MIT)
- [Mapsui](third-party-licenses/Mapsui) (MIT)
- [Natural Earth](third-party-licenses/natural-earth-vector) (public domain)
- [NetTopologySuite](third-party-licenses/NetTopologySuite) (BSD-3-Clause)
- [NetTopologySuite.Features](third-party-licenses/NetTopologySuite.Features) (BSD-3-Clause)
- [NetTopologySuite.IO.GeoJSON](third-party-licenses/NetTopologySuite.IO.GeoJSON) (BSD-3-Clause)
- [RichTextKit](third-party-licenses/RichTextKit) (Apache-2.0)
- [SkiaSharp.HarfBuzz](third-party-licenses/SkiaSharp.HarfBuzz) (MIT)
- [Twemoji](third-party-licenses/twemoji) (CC BY 4.0)

The original SkyCD BSD-3-Clause redistribution notice (Copyright (c) 2004, MekDrop) is
first-party attribution rather than a bundled dependency, so it ships as
[LEGACY-NOTICES.txt](LEGACY-NOTICES.txt) instead of living under `third-party-licenses/`.

## Contributing

- Report bugs and request features through [GitHub Issues](https://github.com/SkyCD/SkyCD.Plugin.Feature.Locations/issues).
- To fix a bug or add a feature, fork the repository and open a pull request against `main`.
- Development setup: the current .NET SDK; check out [SkyCD](https://github.com/SkyCD/SkyCD) at `main` under `.host/SkyCD` (or point the MSBuild property `SkyCDHostRoot` at that checkout); restore requires access to the SkyCD GitHub Packages feed.
- Build and test: `dotnet build SkyCD.slnx -c Release` and `dotnet test SkyCD.slnx -c Release --no-build`.

See [third-party-licenses/](third-party-licenses/) for the bundled components and [map attribution](src/SkyCD.Plugin.Feature.Locations/Assets/world-land.md) for the bundled Natural Earth artwork.