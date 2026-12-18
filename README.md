# BDS Manager

A Windows tray app for running Minecraft Bedrock Dedicated Servers (BDS), one or several at the same time. It keeps them up to date without losing your worlds or settings, and manages worlds, add-ons, backups, players and the firewall.

<img src="docs/screenshots/server.png" alt="BDS Manager: Server" width="700">

**[Read the full guide](docs/guide.md)** for everything BDS Manager does, page by page.

## Features

- **Several servers at once.** Each server is an *instance* with its own folder, worlds, settings, players, ports and backups. A wizard downloads and sets up new ones, the official release or the Preview. ([Instances](docs/guide.md#instances))
- **Safe updates.** It checks minecraft.net for new server versions and installs them when you ask, or by itself once nobody is online. Your settings, worlds and allowlist are kept, and every replaced file is backed up first. ([What it does](docs/guide.md#what-it-does))
- **Worlds.** Create, load, start, edit, import, export and delete worlds, each in a window that shows every step. ([Worlds](docs/guide.md#worlds), [New worlds](docs/guide.md#new-worlds))
- **Backups.** Back up worlds by hand or on a schedule, even while the server runs, with incremental backups and named strategies, including one that makes no backups. ([Backups](docs/guide.md#backups))
- **Players.** Allowlist, operators, members and visitors, even before they first join, and kicking. ([Permissions](docs/guide.md#permissions-allowlist-players-and-kicking))
- **Game rules and add-ons.** Change game rules while the server runs, and import, order and switch resource and behavior packs. ([Game rules](docs/guide.md#game-rules), [Add-ons](docs/guide.md#add-ons))
- **Internet access.** Public IP, ports, a network adapter per instance and Windows Firewall rules, with the steps for your router. ([Network Settings](docs/guide.md#network-settings))
- **Keeps running.** Starts with Windows, starts servers again after a crash, restarts on a schedule, and posts to Discord. ([Keeping the server running](docs/guide.md#keeping-the-server-running), [Discord](docs/guide.md#discord-webhook-integration))
- **Logs.** Player history, searchable log files, server metrics, and a log of BDS Manager itself. ([Logs](docs/guide.md#logs-player-history-and-log-files))
- **In English, German, French and Spanish,** switched with the globe at the top right. ([Language](docs/guide.md#language))
- **Updates itself** from the GitHub releases, after asking.

## Installing

You need 64-bit Windows and the **.NET 10 Desktop Runtime**, which is free from Microsoft.

1. Download `BDS-Manager.exe` from the [latest release](https://github.com/Crazy-Clown/BDS-Manager/releases/latest) and put it in a folder of its own. It keeps its settings in a `Data` folder beside it, and the servers you create in an `Instances` folder.
2. Start it. If the runtime is missing, Windows says so: click **Download it now**, run the installer from Microsoft, and start BDS Manager again. You can also install it beforehand with [this direct link to Microsoft's installer](https://aka.ms/dotnet/10.0/windowsdesktop-runtime-win-x64.exe).
3. Click **CREATE INSTANCE**. The New Instance window downloads the server, sets up its network, firewall, players, first world and backups, and can start it straight away.

**Coming from BDS-Updater** (the name before version 2.0)? Quit it, put `BDS-Manager.exe` in the same folder and start it: your settings, server and backups carry on. See the [guide](docs/guide.md#upgrading-from-bds-updater) for details.

## Screenshots

Shown with a made-up server, players and addresses. More, with a description of each page, are in [the guide](docs/guide.md#the-pages).

| | |
| --- | --- |
| <img src="docs/screenshots/worlds.png" alt="Worlds" width="400"> | <img src="docs/screenshots/backups.png" alt="Backups" width="400"> |
| **Worlds** | **Backups** |
| <img src="docs/screenshots/permissions.png" alt="Permissions" width="400"> | <img src="docs/screenshots/public-access.png" alt="Network Settings" width="400"> |
| **Permissions** | **Network Settings** |
| <img src="docs/screenshots/new-instance.png" alt="New Instance" width="400"> | <img src="docs/screenshots/logs.png" alt="Logs" width="400"> |
| **New Instance** | **Logs** |

The look is inspired by Ore UI, the style of Minecraft's own menus. Everything in it is drawn by BDS Manager itself, and no Minecraft artwork is included.

## Building

You need the .NET 10 SDK on Windows.

```powershell
dotnet build
dotnet test
dotnet run --project src/BdsManager
```

To produce the single small `.exe` that is released (it needs the .NET 10 Desktop Runtime on the PC it runs on):

```powershell
dotnet publish src/BdsManager -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o publish
```

With `--self-contained` instead of `--self-contained false`, .NET is put inside the `.exe`: it then runs without the runtime, but is about 117 MB instead of under 2 MB.

Run `BDS-Manager.exe --minimized` to start it in the tray. Add `--start-server` to start the server as well; the Windows start-up switch uses both.

The source files are described in [docs/project-layout.md](docs/project-layout.md). The server versions come from the download links behind minecraft.net (see [the guide](docs/guide.md#where-the-update-information-comes-from)).

## Fonts and artwork

[Pixelify Sans](https://github.com/eifetx/Pixelify-Sans), [Jersey 10](https://github.com/scfried/soft-type-jersey) and [Monocraft](https://github.com/IdreesInc/Monocraft) are used under the SIL Open Font License 1.1; the licence texts are in `src/BdsManager/Fonts`. The icons and scenery are BDS Manager's own.

BDS Manager is not an official Minecraft product, and is not approved by or associated with Mojang or Microsoft.
