# Kerbal Guidance Systems (KGS)

Instrumentation, telemetry and (in later milestones) guidance computers
for Kerbal Space Program 1.12.x. Instruments are real parts with power
draw, antennas carry data home over CommNet with honest bandwidth
limits, guidance computers record everything into finite onboard memory
- and a live web dashboard streams it all to any browser on your
network.

## Installation

1. Copy the `GameData/KerbalGuidanceSystems` folder into your KSP
   install's `GameData` folder.
2. Launch KSP. In flight, click the KGS toolbar button and
   **Open Dashboard** - or browse to <http://localhost:7925>.

No dependencies. Works in sandbox and career.

Note: parts currently use rescaled stock models as placeholders -
nothing is copied into the mod, the models load from your own KSP
install at runtime. Original models are planned for a later release.

## The parts

| part | what it does |
|---|---|
| Radar Altimeters (3 tiers) | altitude above terrain, 10/1/0.1 m accuracy |
| Guidance Computers (3 tiers x 5 sizes) | data logging into 8 MB / 128 MB / 2 GB of onboard memory |
| (stock instruments) | thermometer, barometer, accelerometer and gravimeter gain KGS power toggles and telemetry |

Everything consumes ElectricCharge. Instruments have a selectable
sample rate (1-50 Hz): slower instruments cost less bandwidth, less
memory and less transmission time.

## Telemetry and bandwidth

Antennas have a power toggle and real data budgets. Telemetry frames
compete with science transmissions for antenna capacity: weak antennas
or many instruments mean slower dashboard updates, and a running
science transmission takes its guaranteed half of the link. No CommNet
connection means no telemetry at all - the dashboard honestly shows
the blackout.

## Data logging

A guidance computer with a mission name and logging enabled records
everything the vessel's instruments measure, at full rate, into finite
onboard memory. When memory fills, recording stops. Data comes home
two ways:

- **Recovery** - all stored data is released into
  `saves/<save>/logs/<mission>/offline/` when the vessel is recovered
- **Playback transmission** - streams stored data home through the
  science bandwidth share, freeing memory as it goes. Partial
  transmission still counts

Only frames actually transmitted to the dashboard are logged in
`logs/<mission>/online/` - sparse when bandwidth-starved, empty in
blackouts. CSV files are plain `met,value` rows, one file per
instrument per session.

## The dashboard

Fully configurable: drag/resize widgets, multiple tabs (independent
windows can pin different tabs via `#tab=` URL hashes), time-series
charts with selectable windows, analog dials, XY relation plots,
per-widget unit conversion. Layouts are per-browser and follow
instrument *types*, so the same dashboard works across vessels.

## Settings

The toolbar window controls server enable/port/localhost-vs-LAN and
the dashboard update rate cap (0.1-50 Hz), persisted in
`GameData/KerbalGuidanceSystems/PluginData/settings.cfg`. To reach the
dashboard from another device, enable LAN access there and browse to
`http://<game-machine-ip>:7925`.

## Roadmap

Planned for future versions, roughly in order:

- **More sensors** - IMU (attitude, angular rates, acceleration in
  body frame), surface-scanning radar, atomic clock, and GPS-style
  positioning with accuracy depending on your satellite network
- **Programmable guidance computers** - the logging computers gain
  actual compute power and run user programs: a small assembly-like
  language first (KGA), then a C-like high-level language (KGC),
  compiled by a standalone toolchain and uploaded to the part
- **Proper art and balance** - original part models and textures
  replacing the rescaled stock placeholders, plus a cost/mass/tech
  tree balance pass
- **Richer dashboard** - program upload from the browser, multiple
  simultaneous vessels, more widget types

Feature requests and bug reports are welcome on the issue tracker.

## License

MIT - see LICENSE.
