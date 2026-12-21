# BDS Manager

**The Ultimate Windows Minecraft Bedrock Dedicated Server Management Utility.**

<img src="docs/screenshots/server.png" alt="BDS Manager: three servers running in Multi-Instance Mode" width="700">

**[Read the full guide](docs/guide.md)** for everything BDS Manager does, page by page.

## Features

- **Single or Multi-Instance modes** to run multiple servers at once.
- **Instance manager** to manage instances, with an easy-to-use switcher.
- Create and manage **multiple worlds** per instance.
- **Start, stop and restart** worlds with a simple-to-use UI.
- Each instance and world gets its own **server settings, permissions and game rules**.
- **Functional console** that shows server and player events, sends announcements, issues game rule and server commands with autofill, and sends coloured messages in game and to Discord channels when configured.
- **Automatic updates** for Minecraft Bedrock Dedicated Server.
- **Automatic updates for BDS Manager** from its published GitHub releases.
- Configurable **install times and scheduled restarts** of worlds per instance.
- Adjust **in-game rules** for each running world.
- **Real-time player permissions:** modify permissions, allowlists and memberships while the server runs.
- **Network configuration:** DHCP or static IP mapping, port configuration and firewall rules per instance.
- **Windows Firewall rule integration,** which can be switched off if you use third-party firewall software.
- **Advanced network configuration (experimental)** to assign different network adapters to different instances.
- **Automated or manual backups** of your worlds using backup strategies, customizable for each instance.
- **Discord webhook integration** to post server events to your public and private Discord channels, such as players joining and disconnecting, or a server starting, stopping or crashing.
- **Server metrics** that show which instances take up the most resources.
- **Detailed log management** to see when players log in and out, plus BDS Manager logs of the actions performed in the utility.
- **External BDS Manager logs** for the process itself, outside of the app.

## Installing

You need 64-bit Windows and the **.NET 10 Desktop Runtime**, which is free from Microsoft.

1. Download `BDS-Manager.exe` from the [latest release](https://github.com/Crazy-Clown/BDS-Manager/releases/latest) and put it in a folder of its own. It keeps its settings in a `Data` folder beside it, and the servers you create in an `Instances` folder.
2. Start it. If the runtime is missing, Windows says so: click **Download it now**, run the installer from Microsoft, and start BDS Manager again. You can also install it beforehand with [this direct link to Microsoft's installer](https://aka.ms/dotnet/10.0/windowsdesktop-runtime-win-x64.exe).
3. Click **CREATE INSTANCE**. The New Instance window downloads the server, sets up its network, firewall, players, first world and backups, and can start it straight away.

## Screenshots

Shown with made-up servers, players and addresses. More, with a description of each page, are in [the guide](docs/guide.md#the-pages).

| | |
| --- | --- |
| <img src="docs/screenshots/mode.png" alt="BDS Mode" width="400"> | <img src="docs/screenshots/console.png" alt="Console" width="400"> |
| **Single or Multi-Instance Mode** | **Console** |
| <img src="docs/screenshots/worlds.png" alt="Worlds" width="400"> | <img src="docs/screenshots/game-rules.png" alt="Game Rules" width="400"> |
| **Worlds** | **Game Rules** |
| <img src="docs/screenshots/permissions.png" alt="Permissions" width="400"> | <img src="docs/screenshots/public-access.png" alt="Network Settings" width="400"> |
| **Permissions** | **Network Settings** |
| <img src="docs/screenshots/backups.png" alt="Backups" width="400"> | <img src="docs/screenshots/logs.png" alt="Logs" width="400"> |
| **Backups** | **Logs** |

BDS Manager comes in English, German, French, Spanish, Arabic, Chinese (Simplified) and Chinese (Traditional), with six themes. The look is inspired by Ore UI, the style of Minecraft's own menus. Everything in it is drawn by BDS Manager itself, and no Minecraft artwork is included.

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

With `--self-contained` instead of `--self-contained false`, .NET is put inside the `.exe`: it then runs without the runtime, but is about 117 MB instead of about 4.5 MB.

The same command also publishes the web server of the Web Management UI (`src/BdsManager.Web`) into `publish\Data\webui`, where BDS Manager starts it from. It always runs on the shared ASP.NET Core Runtime, so it is only needed on PCs that use the Web Management UI.

Run `BDS-Manager.exe --minimized` to start it in the tray. Add `--start-server` to start the server as well; the Windows start-up switch uses both.

The source files are described in [docs/project-layout.md](docs/project-layout.md). The server versions come from the download links behind minecraft.net (see [the guide](docs/guide.md#where-the-update-information-comes-from)).

## Fonts and artwork

[Pixelify Sans](https://github.com/eifetx/Pixelify-Sans), [Jersey 10](https://github.com/scfried/soft-type-jersey) and [Monocraft](https://github.com/IdreesInc/Monocraft) are used under the SIL Open Font License 1.1; the licence texts are in `src/BdsManager/Fonts`. The icons and scenery are BDS Manager's own.

BDS Manager is not an official Minecraft product, and is not approved by or associated with Mojang or Microsoft.
