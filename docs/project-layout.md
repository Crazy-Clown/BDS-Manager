# Project layout

What each source file of BDS Manager is for. Back to the [README](../README.md).

| Path | Purpose |
| --- | --- |
| `src/BdsManager/MainForm.cs` | Window, tray icon, and the download → stop → install → start flow |
| `src/BdsManager/MainForm.Instances.cs` | BDS Instance Manager: creating, opening and managing instances, and deleting them |
| `src/BdsManager/InstanceRun.cs`, `MainForm.Running.cs` | What BDS Manager keeps for each instance whose server can run, and doing something for one of them |
| `src/BdsManager/MainForm.InstanceMonitor.cs`, `InstanceCards.cs` | Instance Management, the menu of the tray icon, and the check of the ports at a start |
| `src/BdsManager/InstanceLabels.cs` | Colours and labels |
| `src/BdsManager/InstancePorts.cs`, `PortsWindow.cs` | The ports of an instance, clashes and free ones, and the window with them |
| `src/BdsManager/MainForm.Network.cs`, `NetworkFields.cs` | The network settings of each instance on the Network Settings page |
| `src/BdsManager/BackupStrategies.cs`, `BackupStrategiesDialog.cs`, `MainForm.Strategies.cs` | Backup strategies |
| `src/BdsManager/InstancesDialog.cs`, `NewInstanceDialog.cs` | Its windows: the lists of instances, and the one to duplicate an instance or make one for a Preview world |
| `src/BdsManager/DeleteInstanceWindow.cs`, `DeleteStatus.cs` | The Delete Instance window, and its summary |
| `src/BdsManager/InstanceLogs.cs` | Takes the lines of a deleted instance out of the log files, and archives them |
| `src/BdsManager/NewInstanceWindow.cs`, `SetupStep.cs`, `SetupProgress.cs`, `InstancePlan.cs` | The New Instance window: its steps, the progress bar, and what was chosen in them |
| `src/BdsManager/NewWorldWindow.cs`, `DeleteWorldWindow.cs`, `WizardWindow.cs`, `PlannedPlayersBox.cs`, `MainForm.NewWorld.cs` | The New World and Delete World windows, what they share, adding players, and doing what was chosen |
| `src/BdsManager/Instances.cs` | The list of instances: names, folders, and what can be one |
| `src/BdsManager/FolderTracker.cs` | Finds the folder of an instance again after it was moved |
| `src/BdsManager/SettingsStore.cs` | Saves the settings of BDS Manager and of each instance, and turns older settings into instances |
| `src/BdsManager/InstanceCopy.cs` | Copies the files of a server for Duplicate Instance |
| `src/BdsManager/InstanceBackups.cs` | The backups folder of each instance |
| `src/BdsManager/MainForm.Setup.cs` | Setting up a new server: download, install, quiet first run, then New World |
| `src/BdsManager/MainForm.ServerStatus.cs` | The executable path and server status, and the firewall check before each start |
| `src/BdsManager/MainForm.FirewallUse.cs`, `FirewallProtection.cs` | Which firewall protects the PC, whether BDS Manager uses the Windows Firewall, and what it shows for other firewalls |
| `src/BdsManager/AppUpdate.cs` | Finds, downloads, checks and installs new versions of BDS Manager itself |
| `src/BdsManager/MainForm.AppUpdate.cs` | The notice at the top and the Software updates rows on the About page |
| `src/BdsManager/UpdateChecker.cs` | Finds the latest Windows build on minecraft.net |
| `src/BdsManager/Downloader.cs` | Downloads and validates the zip |
| `src/BdsManager/ServerInstaller.cs` | Installs the update, keeping worlds and protected files and skipping unchanged files, with backup and rollback |
| `src/BdsManager/FileHashStore.cs` | Remembers the SHA-256, size and time of each installed file |
| `src/BdsManager/InstallProgressForm.cs` | The progress window shown while installing |
| `src/BdsManager/ServerController.cs` | Starts and stops `bedrock_server.exe` |
| `src/BdsManager/ConsoleCommandSender.cs` | Sends `stop` to a server running in its own console window |
| `src/BdsManager/ActivityLog.cs` | Writes the activity and server console to `Data\logs\content`, one file per day, and deletes old ones |
| `src/BdsManager/ServerWarningsForm.cs` | Finds WARN and ERROR lines in the server console and lists them in the Server warnings and errors window |
| `src/BdsManager/PropertiesMerge.cs` | What merging `server.properties` with a new version's file produced (the merge itself is in `ServerProperties.cs`) |
| `src/BdsManager/ProtectedFiles.cs` | The list of configuration files kept by default |
| `src/BdsManager/WorldBackup.cs` | Full and incremental ZIP backups of a world and the settings files (live via `save hold`/`save query`/`save resume`), backup chains, pruning, listing and restoring |
| `src/BdsManager/BackupWorker.cs` | Runs a backup in a separate `--backup-worker` process and reports its progress |
| `src/BdsManager/ActiveBackups.cs`, `MainForm.ActiveBackups.cs` | The window with the backups that are running, and the notice about them; the update notices of the instances |
| `src/BdsManager/ServerActions.cs` | The list that the Server Actions button opens |
| `src/BdsManager/InstanceBar.cs` | The bar that says which instance a page is about, and the mark on top of windows |
| `src/BdsManager/TitleStrip.cs` | The strip with a picture and the instances' colours on top of the other windows, and the pictures next to messages |
| `src/BdsManager/BackupProgressForm.cs` | The progress window for copying, importing and exporting |
| `src/BdsManager/MainForm.AutoInstall.cs` | Installing updates automatically once no players have been online for the chosen time, and the durations in the Bedrock Server Updater section |
| `src/BdsManager/MainForm.Logs.cs` | The Logs page, and its log files |
| `src/BdsManager/MainForm.PlayerHistory.cs` | The player history on the Logs page |
| `src/BdsManager/PlayerHistory.cs` | Keeps the visits of players to an instance |
| `src/BdsManager/MainForm.AdvancedSettings.cs` | "Advanced Server Configurations" on the Server page |
| `src/BdsManager/ServerOptionCard.cs` | One advanced setting, and the list of them |
| `src/BdsManager/ServerOptions.cs` | The known advanced settings, and finding others in `server.properties` |
| `src/BdsManager/MainForm.GameRules.cs` | The Game Rules page |
| `src/BdsManager/GameRuleCard.cs` | One game rule on the page, and the scrolling list of them |
| `src/BdsManager/GameRules.cs` | The known game rules, the search, and reading the server's answers |
| `src/BdsManager/LogFiles.cs` | Lists, reads and filters the daily log files, and finds visits in them |
| `src/BdsManager/MainForm.Sections.cs` | The sections of the Server page that fold in and out |
| `src/BdsManager/MainForm.Performance.cs` | The Server Metrics page |
| `src/BdsManager/Metrics.cs` | Measures the server, this PC and the disk space used, and keeps the last 10 minutes |
| `src/BdsManager/MetricsPanel.cs` | Draws the cards and graphs of the Server Metrics page |
| `src/BdsManager/MainForm.KeepRunning.cs` | "Restart and Recovery Settings" on the Server page: restarts after a crash, the daily restart and starting with Windows |
| `src/BdsManager/MainForm.Discord.cs` | "Discord Webhook Integration" on the Server page, and the messages |
| `src/BdsManager/MainForm.Mode.cs` | BDS Mode: the button, and switching between Single-Instance and Multi-Instance Mode |
| `src/BdsManager/ModeDialog.cs` | The window to choose the mode, with its two pictures |
| `src/BdsManager/MainForm.ConsoleBox.cs` | The Console page's box: the type, colour and recipient buttons, and its suggestions |
| `src/BdsManager/ConsoleInput.cs` | Turns what is typed on the Console page into a command; colour codes; what the box suggests |
| `src/BdsManager/ConsoleBox.cs` | The console's and the log viewer's text, with Minecraft's colour codes shown as colours |
| `src/BdsManager/DiscordWebhook.cs` | The webhook address (checked and encrypted) and the form messages are sent in |
| `src/BdsManager/DiscordSender.cs` | Posts messages in the background, in order, and tries again if needed |
| `src/BdsManager/CrashRestarts.cs` | Decides whether a server that crashed is started again |
| `src/BdsManager/RestartSchedule.cs` | Decides when the daily restart happens, and when players are warned |
| `src/BdsManager/WindowsStart.cs` | The Windows start-up entry |
| `src/BdsManager/MainForm.Shell.cs` | The window around the pages: title bar, server status, the Server Actions button and the page list |
| `src/BdsManager/Ore.cs` | The look of the app: colours, fonts, drawing helpers, windows and menus |
| `src/BdsManager/Ore*.cs` | The controls drawn in that look: buttons, switches, text boxes, lists, sections, messages, icons and the scenery |
| `src/BdsManager/Fonts` | Pixelify Sans, Jersey 10 and Monocraft (the Java theme), with their licences |
| `src/BdsManager/Lang.cs` | The languages: looking texts up with `T(…)`, and the files in `Data\languages` |
| `src/BdsManager/LangForms.cs` | Puts windows that are open into another language |
| `src/BdsManager/Languages` | The official language files, one `.json` per language |
| `src/BdsManager/DurationSetting.cs` | A number of minutes, hours or days, as chosen in the Bedrock Server Updater section |
| `src/BdsManager/PlayerActivity.cs` | Follows players joining and leaving, and reads the server's `list` reply |
| `src/BdsManager/MainForm.Settings.cs` | "Reset Server Configurations" on the Server page: restoring and resetting them, and noting each world's own |
| `src/BdsManager/WorldSettings.cs` | Remembers the gameplay settings of each world |
| `src/BdsManager/WorldPlayers.cs` | Keeps each world's own allowlist and permissions, if that's turned on |
| `src/BdsManager/WaitingPermissions.cs` | Permissions chosen for players who haven't joined yet |
| `src/BdsManager/SettingsBackups.cs`, `RestoreSettingsDialog.cs` | Lists the copies of settings files, compares them with now and tidies old ones |
| `src/BdsManager/SettingsReset.cs`, `ResetSettingsDialog.cs` | Puts chosen settings files back to the server's defaults |
| `src/BdsManager/MainForm.PreviewServer.cs`, `PreviewServers.cs` | Preview servers: creating an instance for a Minecraft Preview world, and telling the two kinds apart |
| `src/BdsManager/MainForm.Addons.cs` | The Add-ons page: importing packs, load order and removing packs |
| `src/BdsManager/AddonPacks.cs` | Reads pack manifests, extracts `.mcaddon` / `.mcpack` files, and reads and writes `world_resource_packs.json` / `world_behavior_packs.json` |
| `src/BdsManager/MainForm.Adapters.cs`, `NetworkAdapters.cs` | The network adapters of this PC, and the one chosen for each instance |
| `src/BdsManager/MainForm.SeveralAdapters.cs` | The switch that lets each instance use its own network interface, and going back to the default one |
| `src/BdsManager/MainForm.InternetPaths.cs` | Finds out whether the adapter of an instance has another internet connection than the default one, and warns |
| `src/BdsManager/MainForm.AdapterUse.cs`, `InstanceNetwork.cs` | What that choice does: the check before a start, the addresses for the router, and the network settings in backups |
| `src/BdsManager/IpChange.cs`, `IpSettingsDialog.cs` | Sets a static IP address or DHCP, and puts the earlier settings back if they aren't kept |
| `src/BdsManager/ConnectionTest.cs`, `ConnectionWindow.cs` | Tests the connection of an adapter |
| `src/BdsManager/MainForm.Router.cs` | The router section of the Network Settings page: what to forward, the steps, help and the warning |
| `src/BdsManager/MainForm.About.cs` | The About page: overview of BDS Manager, the server, the world, the network and this PC |
| `src/BdsManager/LiveScroll.cs` | Scrolling areas that move while the scroll bar is dragged, also over Remote Desktop |
| `src/BdsManager/AboutInfo.cs` | Opens a file in a text editor, and reads facts about this PC for the About page |
| `src/BdsManager/KeyboardFocus.cs` | Shows which control has the keyboard, only while the Tab key is used |
| `src/BdsManager/Prompt.cs` | Questions and messages, opened in the middle of the app |
| `src/BdsManager/RecycleBin.cs` | Sends deleted worlds and backups to the Recycle Bin |
| `src/BdsManager/LevelDat.cs` | Lists worlds and reads each world's seed and last-played time from `level.dat` |
| `src/BdsManager/NewWorlds.cs` | New worlds waiting to be loaded for the first time |
| `src/BdsManager/PlayerLists.cs` | Reads and writes `allowlist.json` and `permissions.json` |
| `src/BdsManager/IPlayerListHost.cs` | What the players list needs from the main window |
| `src/BdsManager/PlayersPanel.cs` | The Players list on the Permissions page, and the Kick window |
| `src/BdsManager/PlayersPanel.Transfer.cs` | Import and export of player permissions |
| `src/BdsManager/PlayerTransfer.cs` | The file that player permissions are exported to |
| `tests/BdsManager.Tests` | Tests for the installer's safety rules and the update check |

