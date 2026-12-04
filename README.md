# Earth Unscripted

**Real places. Your adventure.**

Take the long way home. Earth Unscripted turns real-world roads and terrain into
a place to explore: pick a car, choose a destination, tune the radio and drive.
Scenery builds around you as you travel, with changing weather, daylight and
traffic along the way.

![Earth Unscripted](Brand/splash.png)

## Play the beta

**Current release: [Beta 35 (0.24.1-beta.35)](https://github.com/wiffair/earth-unscripted/releases/tag/v0.24.1-beta.35).**

This beta reorganises the menus, brings all controller setup under Settings →
Controllers and adds full-screen Developer Tools in the current game. Developer
Tools keeps its enabled setting across restarts and returns there after test runs.
Named drivers can clone knowledge, freeze or resume learning, and exchange driver
packs. Circuit lists are alphabetic with stable selection.

Some complex roads remain unavailable; the loading screen and exported map report
identify them. See [release status](Docs/RELEASE_STATUS.md) for verified scope and open incidents.

Download the complete game from the [latest beta release](https://earthunscripted.com/download):

- **Mac:** [Apple silicon download](https://earthunscripted.com/downloads/beta/macOS-arm64)
- **Windows:** [64-bit download](https://earthunscripted.com/downloads/beta/Windows-x64)

Extract the ZIP, open Earth Unscripted and choose **Standard** or **HD** graphics.
Both share your cars, progress and saved locations.

See [Getting started](Docs/PLAYING.md) for setup, graphics choices and download
requirements. Updates are available in Settings, including background radio-pack
downloads that keep the current song playing.

## Car packs

The [car catalogue](https://earthunscripted.com/cars) includes Hekla Formula Offroad,
VW Splittie and the new [Formula 3 · 2025 V6](https://earthunscripted.com/cars/formula-3).
Use Beta34 or later for F3 support. The download is free; the F3 costs 185,000
in-game credits to buy after import. Hekla and Splittie remain at their current
2.0.0 pack bytes, with game-side improvements supplied by the current beta.
See the [car-pack release](https://github.com/wiffair/earth-unscripted/releases/tag/vehicle-packs-20261201)
for exact versions, checksums, licences and qualification limits.

## Make the journey yours

Follow a route on the map or see where the next turning takes you. Save places
you want to revisit, change cars and paint, or bring in a vehicle pack. Fictional
radio stations provide music and company on the road. Controllers are supported,
including menu navigation and adjustable driving feedback.

The beta also includes simulated rail traffic, streamed scenery and configurable
caches for areas you have visited. Coverage and detail depend on the available
map and elevation data. See [release status](Docs/RELEASE_STATUS.md) for testing
notes and [the roadmap](Docs/ROADMAP.md) for future development.

## Build and contribute

The source includes the Unity game, geography worker, native integrations and
Mac/Windows launchers. Large scenery and radio files have their own versioned
release downloads.

- [Website and updates](Website/README.md)
- [Build from source](Docs/BUILDING.md)
- [Data providers and optional accounts](Docs/DATA_SERVICES.md)
- [How the project fits together](Docs/ARCHITECTURE.md)
- [Contributing](CONTRIBUTING.md) and [all documentation](Docs/README.md)

Keep gameplay shared between Standard and HD, version changes to save and pack formats, and favour
fixes that work across locations. Bug reports are most useful with the beta
version, graphics mode, platform and a location where the problem can be repeated.
Export a map report in the game and review it at [Report a map issue](https://earthunscripted.com/report-map). The website shows the report before opening GitHub; you choose whether to submit it.

## Licences

Original code and technical documentation use **MIT**. Original project artwork
and the supplied radio music use **CC BY-SA 4.0**. Third-party assets, geographic
data and Unity components retain their own terms; see [licence scope](LICENSE_SCOPE.md)
and [credits](Provenance/README.md).
