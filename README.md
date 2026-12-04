# Playnite to Steam Shortcut (Playnite extension)

![Icon](PlayniteSteamShortcut/icon.png)

Adds Playnite games to Steam as non-Steam shortcuts and points the Playnite play action at the Steam URL, so you get **Steam Input** (controller remapping, gyro, overlay) in games added to Playnite — in one click.

## Why this plugin exists

Playnite does not provide Steam Input by itself. The manual route is long: add the game to Steam, create a desktop shortcut, copy the `steam://rungameid/...` URL, then edit the Playnite action by hand.

This plugin does all of it automatically. It was born mainly for this: **getting Steam Input working quickly in games added to Playnite**, without manual steps. It also keeps Steam and Playnite playtime aligned, adds artwork, and handles launcher games.

## Features

- **One-click Steam shortcut** from the Playnite play action (local executable or launcher URI).
- **Epic support**: matches the Epic manifests and uses `com.epicgames.launcher://...`, so entitlement/online checks keep working.
- **GOG and other launchers**: uses the launcher URL stored in the Playnite action.
- **Artwork**: Playnite cover, background and icon copied into Steam.
- **Playtime**: seeded on link, plus import, push and mix; a picker for manually added Steam shortcuts.
- **Clean removal**: removes the shortcut and restores the original Playnite action.

## Requirements

- Playnite 10.x
- Steam installed and signed in at least once

## Installation

Download the latest release from [GitHub Releases](https://github.com/FalcoNefasto/playnite-to-steam-shortcut/releases/latest) and open the `.pext` with Playnite (or drag it onto the window).

To build from source (Playnite closed):

```powershell
.\build.ps1 -Install
```

## Usage

**Main menu → Playnite to Steam Shortcut**
- **Shortcut** — create shortcuts for all installed games, sync URLs
- **Playtime** — import from Steam, push to Steam, mix, manual Steam shortcuts

**Right-click a game → Playnite to Steam Shortcut**
- **Shortcut** — create Steam shortcut, remove from Steam, restore original action
- **Playtime** — import from Steam, push to Steam, mix

Playtime actions:

- **Import** — Playnite takes Steam's total.
- **Push** — Steam takes Playnite's total (it warns before lowering an existing value).
- **Mix** — sums both totals and writes the same value to both. Run it once per game.
- **Manual Steam shortcuts** — choose a shortcut added to Steam outside this plugin and mix/import it with its Playnite game.

## Notes

- Steam stores playtime in whole minutes.
- Shortcuts that use a launcher URL may not be tracked by Steam; use Import/Push/Mix to keep the values aligned.
- Mix can double-count sessions tracked by both Steam and Playnite.
- If Steam is running, it is closed and reopened; it is never killed and the PC is never rebooted.
- Games without a local executable or a supported launcher URL are skipped.

## Development

Build the plugin and install it locally (Playnite closed):

```powershell
.\build.ps1 -Install
```

The extension source is in `PlayniteSteamShortcut/`; the `.pext` is produced in `dist/`.
