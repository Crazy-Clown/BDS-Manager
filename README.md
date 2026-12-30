# BDS Manager

**Run and manage Minecraft Bedrock Dedicated Servers on Windows, from one app or from your browser.**

<img src="docs/screenshots/server.png" alt="BDS Manager with three servers" width="800">

**[Download the latest release](https://github.com/Crazy-Clown/BDS-Manager/releases/latest)** · **[Read the guide](docs/guide.md)**

## Features

- **Several servers at once.** Each has its own worlds, settings, players, ports and backups. There is a simpler mode for a single server.
- **Runs as a Windows service**, if you want it. Your servers start with Windows and keep running with BDS Manager closed and nobody signed in. [More below](#running-as-a-windows-service).
- **Web Management UI.** Start, stop and watch your servers from a phone or another PC.
- **Automatic updates** for the Bedrock server and for BDS Manager. Your worlds and settings are kept.
- **Worlds.** Create, copy, import and export them, and switch between them.
- **Backups** by hand or on a schedule, also while people are playing.
- **Players and game rules.** Change permissions, the allowlist and game rules while the server runs.
- **Add-ons.** Import resource and behavior packs and set their order.
- **Live console** with suggestions, coloured messages and announcements.
- **Restarts** after a crash and every day at a set time, with a warning in the chat.
- **Network help.** Ports, Windows Firewall rules, and what to forward on your router.
- **Email notifications** through your own mail server. You choose the events and who gets them, including Web UI users.
- **Discord messages** when servers start, stop or crash, a backup fails or an update is out.
- **Metrics and logs.** Processor, memory and storage use, and who played when.

It comes in English, German, French, Spanish, Arabic and Chinese (Simplified and Traditional), with six themes.

## Installing

You need 64-bit Windows and the free [.NET 10 Desktop Runtime](https://aka.ms/dotnet/10.0/windowsdesktop-runtime-win-x64.exe) from Microsoft.

1. Download `BDS-Manager.exe` from the [latest release](https://github.com/Crazy-Clown/BDS-Manager/releases/latest) and put it in a folder of its own. Its settings and servers are kept in that folder too.
2. Start it. If Windows shows **Windows protected your PC**, click **More info**, then **Run anyway**. Windows shows this for downloaded apps that aren't code-signed, and BDS Manager isn't.
3. Click **CREATE INSTANCE**. BDS Manager downloads the server and sets it up with you.

The Web Management UI also needs Microsoft's [ASP.NET Core Runtime 10](https://dotnet.microsoft.com/download/dotnet/10.0). You can skip it if you don't use the web pages.

## Running as a Windows service

Normally the servers run for as long as BDS Manager is open. As a service, they run whenever the PC is on, which suits a PC that is used as a server.

- **It does everything without the window:** backups, updates, daily restarts, Discord messages, emails and the Web Management UI. Open BDS Manager only when you want to look or change something.
- **Closing or updating BDS Manager leaves the servers running.**
- **When Windows shuts down or restarts**, the worlds are saved and the servers stopped safely. Those that were running start again with Windows if you turn on Auto start.
- **It doesn't run as an administrator.** The service has a Windows account of its own, which can use BDS Manager's folders and little else.

It is off by default. To turn it on, open the **Server** page, go to **Restart and Recovery Settings** and turn on **Run as a Windows service**. Windows asks for permission once, and servers that are running are restarted. You can turn it off again at any time; your worlds, settings and backups stay where they are.

[The guide](docs/guide.md#running-as-a-windows-service) has the details, including how to repair the service and how to move BDS Manager to another folder.

## Screenshots

All servers, players and addresses are made up. [The guide](docs/guide.md) has more.

| | |
| --- | --- |
| <img src="docs/screenshots/web-instances.png" alt="Web Management UI in a browser" width="400"><br>**Web Management UI** | <img src="docs/screenshots/worlds.png" alt="Worlds page" width="400"><br>**Worlds** |
| <img src="docs/screenshots/console.png" alt="Console page" width="400"><br>**Console** | <img src="docs/screenshots/permissions.png" alt="Permissions page" width="400"><br>**Permissions** |
| <img src="docs/screenshots/backups.png" alt="Backups page" width="400"><br>**Backups** | <img src="docs/screenshots/metrics.png" alt="Server Metrics page" width="400"><br>**Server Metrics** |

## Building

You need the .NET 10 SDK on Windows.

```powershell
dotnet build
dotnet test
dotnet run --project src/BdsManager
```

To make the single `.exe` that is released:

```powershell
dotnet publish src/BdsManager -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o publish
```

[Project layout](docs/project-layout.md) says what is where in the source.

## Credits

The fonts [Pixelify Sans](https://github.com/eifetx/Pixelify-Sans), [Jersey 10](https://github.com/scfried/soft-type-jersey) and [Monocraft](https://github.com/IdreesInc/Monocraft) are used under the SIL Open Font License 1.1 (licence texts in `src/BdsManager/Fonts`). The icons and scenery are BDS Manager's own; no Minecraft artwork is included.

Emails are sent with [MailKit](https://github.com/jstedfast/MailKit) and [MimeKit](https://github.com/jstedfast/MimeKit) (MIT License, copyright .NET Foundation and Contributors).

BDS Manager is not an official Minecraft product, and is not approved by or associated with Mojang or Microsoft.
