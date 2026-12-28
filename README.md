# Railroad Contracts

A Derail Valley mod (Unity Mod Manager): run the stock map as a railroad. Take contracts with its
industries, a bridge between the two interchanges, and city passenger service, and move their
traffic with stock jobs. Cars come and go only through the interchange yards of
[Interchange Yards](https://github.com/Specter242/DVInterchangeYards).

- **Download and read about it** on Nexus Mods: https://www.nexusmods.com/derailvalley/mods/1816
- **Requires** Interchange Yards 0.1.7 or later and Persistent Jobs (continued); Passenger Jobs for passenger
  contracts.
- **Updates:** Unity Mod Manager reads `repository.json` here and offers each new version.

## New in 0.6.0

Guests can use the Contracts kiosk in Multiplayer Rewrite. The host runs the contracts and purchases use the shared wallet. Everyone in a session needs 0.6.0.

Two players connected with all four updated mods and shared a lit steam locomotive for 30 seconds. Kiosk transactions and VR were not tested in that session.

## New in 0.5.2

On the Comms Tablet, Accept now lines up with the contract button you just tapped. Cancel is on the right.
The layout was checked with automated tests and a rendered preview. This update has not been tested in game.

## New in 0.5.1

With AI Engineer 0.21.0 installed, open Dispatch on the Comms Tablet to see which
accepted freight jobs have crews. Open a marked job to see the locomotive and
whether the job is active or queued. Crew details are local to the host.

## Building

Needs the .NET SDK and Derail Valley installed (the build references the game's and Unity Mod
Manager's assemblies in place; set `-p:DvInstallDir=...` if the game lives elsewhere than
Steam's default folder on Linux).

Install Multiplayer Rewrite for the build or set `DvMpApiDir` to the directory containing its `DvMp.Api.dll`. Players only need Multiplayer Rewrite for multiplayer sessions using it.

    scripts/package.sh

builds `dist/Contracts-<version>.zip` for Unity Mod Manager.

- `src/Contracts.Core`: the engine-free contract model (netstandard2.0).
- `src/Contracts.Mod`: the mod (net48): the kiosk's Contracts menu and shops, the career rules,
  the interchange service, jobs, licenses and passenger service.

MIT licensed (`LICENSE`). The changelog is `CHANGELOG.md`.
