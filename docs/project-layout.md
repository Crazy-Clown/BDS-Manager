# Project layout

Where to find things in the source. Most files start with a comment that says what they do. Back to the [README](../README.md).

| Folder | What is in it |
| --- | --- |
| `src/BdsManager` | The Windows app (Windows Forms) |
| `src/BdsManager/Languages` | The texts, one `.json` file per language |
| `src/BdsManager/Fonts` | The fonts and their licences |
| `src/BdsManager.Web` | The web server of the Web Management UI (ASP.NET Core); its pages, scripts and styles are in `Assets` |
| `src/BdsManager.Service` | The Windows service |
| `tests/BdsManager.Tests` | The tests |

## The Windows app

`MainForm` is the main window. It is split into one file per page or subject, such as `MainForm.Worlds.cs`. The work itself is mostly in classes of their own.

| Subject | Files in `src/BdsManager` |
| --- | --- |
| Window, menu and modes | `MainForm.cs`, `MainForm.Shell.cs`, `MainForm.Mode.cs`, `MainForm.Theme.cs` |
| The look | `Ore*.cs` (colours, buttons, lists, messages, themes) |
| Languages | `Lang.cs`, `LangForms.cs` |
| Settings | `AppSettings.cs`, `SettingsStore.cs` |
| Instances | `Instances.cs`, `InstanceRun.cs`, `InstancePorts.cs`, `NewInstanceWindow.cs`, `DeleteInstanceWindow.cs`, `MainForm.Instances.cs`, `MainForm.InstanceMonitor.cs` |
| Running a server | `ServerController.cs`, `CrashRestarts.cs`, `RestartSchedule.cs`, `MainForm.KeepRunning.cs` |
| Server updates | `UpdateChecker.cs`, `Downloader.cs`, `ServerInstaller.cs`, `MainForm.AutoInstall.cs` |
| Email notifications | `EmailSender.cs`, `EmailQueue.cs`, `SendTriggersWindow.cs`, `SmtpSetupWindow.cs`, `TestEmailDialog.cs`, `MainForm.Email.cs` |
| Updates of BDS Manager | `AppUpdate.cs`, `MainForm.AppUpdate.cs`, `MainForm.AppAutoInstall.cs` |
| Server settings | `ServerProperties.cs`, `ServerOptions.cs`, `SettingsReset.cs`, `SettingsBackups.cs`, `WorldSettings.cs` |
| Console | `ConsoleInput.cs`, `ConsoleBox.cs`, `ConsoleBanner.cs`, `ConsoleBannerDialog.cs`, `MainForm.ConsoleBox.cs`, `MainForm.ConsoleBanner.cs` |
| Worlds | `LevelDat.cs`, `NewWorldWindow.cs`, `WorldImport.cs`, `WorldExport.cs`, `WorldCopies.cs`, `MainForm.Worlds.cs` |
| Game rules | `GameRules.cs`, `MainForm.GameRules.cs` |
| Players | `PlayerLists.cs`, `PlayerActivity.cs`, `PlayerHistory.cs`, `PlayersPanel.cs`, `MainForm.Players.cs` |
| Add-ons | `AddonPacks.cs`, `MainForm.Addons.cs` |
| Network and firewall | `NetworkInfo.cs`, `NetworkAdapters.cs`, `FirewallRules.cs`, `FirewallProtection.cs`, `MainForm.Internet.cs`, `MainForm.Network.cs`, `MainForm.Router.cs` |
| Backups | `WorldBackup.cs`, `BackupWorker.cs`, `BackupStrategies.cs`, `BackupTransfer.cs`, `MainForm.Backups.cs` |
| Metrics | `Metrics.cs`, `MetricsPanel.cs`, `MainForm.Performance.cs` |
| Logs | `ActivityLog.cs`, `AppLog.cs`, `LogFiles.cs`, `MainForm.Logs.cs` |
| Discord | `DiscordWebhook.cs`, `DiscordSender.cs`, `MainForm.Discord.cs` |

## The Windows service

With **Run as a Windows service** on, the service starts the Bedrock servers and keeps them running. It does nothing else by itself: one BDS Manager at a time looks after the servers through a named pipe. That is the window if it is open, and otherwise a BDS Manager without a window (`--headless`) that the service starts. One takes over from the other without stopping a server.

| Part | Files |
| --- | --- |
| The service | `src/BdsManager.Service`: `WindowsService.cs` (what Windows asks of it), `ServiceHost.cs` (the connection, and who looks after the servers), `HostedServer.cs` (one server) |
| What the two say to each other | `src/BdsManager/ServiceProtocol.cs` |
| BDS Manager's side | `ServiceLink.cs`, `ServiceStart.cs`, `ServerState.cs`, `MainForm.Service.cs` |
| Turning it on and off | `ServiceSetup.cs`, `ServiceSwitch.cs`, `FolderLock.cs`, `KeptSecret.cs` |

To try it without installing a service, run `BDS-Manager-Service.exe --console --app <path of BDS-Manager.exe> --user <your SID>`.

## The Web Management UI

BDS Manager starts the web server as a separate process. The two talk over its standard input and output, and the web server only passes on what the pages show and ask for.

| Part | Files |
| --- | --- |
| Starting and watching the web server | `src/BdsManager/WebUiHost.cs`, `MainForm.WebManagement.cs` |
| The channel between the two | `src/BdsManager/WebBridge.cs`, `MainForm.WebBridge.cs`, `src/BdsManager.Web/Bridge.cs` |
| What the pages show | `src/BdsManager/MainForm.WebServerPage.cs`, `MainForm.WebWorlds.cs`, `MainForm.WebPlayers.cs` |
| Accounts and signing in | `src/BdsManager/WebUsers.cs`, `MainForm.WebUsers.cs`, `src/BdsManager.Web/SignIn.cs` |
| Certificates | `src/BdsManager/WebHttps.cs`, `Cloudflare.cs`, `MainForm.WebHttps.cs`, `src/BdsManager.Web/ServerCertificate.cs` |
| The pages and their API | `src/BdsManager.Web/Pages.cs`, `Api.cs`, `Assets` |
