# BDS Manager: the full guide

Everything BDS Manager does, page by page. For a short overview, installing and building, see the [README](../README.md).

## Contents

- [The pages](#the-pages)
- [What it does](#what-it-does)
  - [BDS Mode](#bds-mode)
  - [Instances](#instances)
  - [Keeping the server running](#keeping-the-server-running)
  - [Discord Webhook Integration](#discord-webhook-integration)
  - [Setting up a new server](#setting-up-a-new-server)
  - [Preview servers](#preview-servers)
  - [Language](#language)
  - [Worlds](#worlds)
  - [Backups](#backups)
  - [Network Settings](#network-settings)
  - [Permissions: allowlist, players and kicking](#permissions-allowlist-players-and-kicking)
  - [New worlds](#new-worlds)
  - [Advanced server configurations](#advanced-server-configurations)
  - [Game rules](#game-rules)
  - [Logs: player history and log files](#logs-player-history-and-log-files)
  - [Log files and server warnings](#log-files-and-server-warnings)
  - [Servers started outside BDS Manager](#servers-started-outside-bds-manager)
  - [Add-ons](#add-ons)
  - [About](#about)
- [Where the update information comes from](#where-the-update-information-comes-from)

## The pages

Shown with a made-up server, players and addresses. The look is inspired by Ore UI, the style of Minecraft's own menus; everything in it is drawn by BDS Manager itself, and no Minecraft artwork is included.

**Server**

**BDS Instance Manager** creates, opens and manages your servers. Beside its title, **Servers running** says how many of your instances are running. Its **Select instance** list, with the name and colour of each instance, switches this and all other pages to another one. Below it, **Status** shows the chosen one at a glance: installed and latest versions, who is online, uptime, the world that is loaded, its addresses and its **TCP Ports** and **UDP Ports**. Click its title bar to fold it in. **Bedrock Server Updater** checks minecraft.net and installs new server versions, automatically if you like. **Restart and Recovery Settings** starts it again after a crash, restarts it every day and starts it with Windows, each if you want it to. **Reset Server Configurations** are kept when the server updates; **Restore Settings…** brings back an earlier copy, and **Reset to Defaults…** puts them back to the standard ones. **Advanced Server Configurations** has the other settings of `server.properties`, such as the idle timeout and script debugging.

The other sections, **Bedrock Server Updater**, **Restart and Recovery Settings**, **Discord Webhook Integration**, **Advanced Server Configurations** and **Reset Server Configurations**, are folded in at first. Click a title bar to open or close one; BDS Manager remembers which ones you left open, except the advanced ones, which fold in again when you leave the page. While the updater is closed, its title bar still shows a running download or an available update.

**Server Metrics** is a page of its own, below Backups. It is off at first; turn **Server Metrics on** to use it. While it is off, nothing is measured. At the top, **All Instances** shows how busy all servers together and this PC are, with graphs of the last 10 minutes. Below it, every instance has a section in its colour that you can fold in, with only its own numbers: the processor use, memory, players and storage of that server. Those begin paused: click **Resume All**, or play in the corner of a card, for what you want to follow, and pause it again the same way. A paused card is dimmed and measures nothing, and BDS Manager remembers your choice. While a server is stopped, its cards are paused; the ones you follow go on when it starts. Point at a graph to see the value at that moment.
- **Processor:** the server's share of all processors, as in Task Manager, and that of the whole PC in the bar below.
- **Memory:** what the process of the server uses, with the highest of these 10 minutes in the bar below. Under **All Instances** that bar is the whole PC.
- **Players:** how many are online, and the most at once in these 10 minutes. Not known for a server started outside BDS Manager.
- **Storage:** the disk space of the instance's worlds, backups and server files, and what is free on the drive of the server. It is measured again every 5 minutes while the section is shown.

A ⚠ appears when the memory of the PC or the drive is more than 90 % full. The graphs start empty when BDS Manager starts or another instance is opened; nothing of this is saved or sent anywhere.

<img src="screenshots/server.png" alt="BDS Manager: Server" width="700">

**Console**

The server's live console together with BDS Manager's own activity log. Type server commands at the bottom and click **Send**. The button left of the box chooses what you send: **Console** (any command), **Say**, **Whisper** (a private message to one player), **Tellraw** or **Title**. For a message you can pick a colour and, except for Say, who it is for; typing `@` lists the players who are online. While you type a command, game rules, advanced server settings (as `name=value`) and message commands for the online players are suggested. In the empty box, **Up** brings back the commands you sent before, newest first (the last 30), and **Down** goes the other way; press Enter to send one again. Coloured messages are shown in their colour in the console and in the log viewer. **Dark console** is in the title bar of the box. The [Logs](#logs-player-history-and-log-files) page has everything for as long as you keep it, 30 days at first.

<img src="screenshots/console.png" alt="BDS Manager: Console" width="700">

**Worlds**

Every world on the server, with its status, seed, when it was created and last played, and its latest backup. Load, start or stop a world, create as many as you like, edit, back up or delete them, or open their folders. Each world keeps its own gameplay settings.

<img src="screenshots/worlds.png" alt="BDS Manager: Worlds" width="700">

**New World, Edit World and Delete World**

A new world is created in one window: its settings, who may join, and whether it is loaded and the server started with it. A progress bar shows each step. Deleting worlds works the same way: every step is listed first, and nothing happens before you confirm it. Edit World has the main `server.properties` settings in one form, each with a short explanation and its allowed values.

<img src="screenshots/edit-world.png" alt="BDS Manager: Edit World" width="700">

**Game Rules**

Every game rule of the loaded world with a description, its value and its default. Search as you type, flip a switch or pick a number, and the running server changes it at once.

<img src="screenshots/game-rules.png" alt="BDS Manager: Game Rules" width="700">

**Permissions**

Turn players into operators, members or visitors, even before they first join; see who is online and who is on the allowlist, and kick players. Import and export permissions and the allowlist as one file. The allowlist is part of the same list. Worlds can share one allowlist and set of permissions, or each have their own.

<img src="screenshots/permissions.png" alt="BDS Manager: Permissions" width="700">

**Add-ons**

Import `.mcaddon`, `.mcpack` and `.zip` add-ons into the active world. Put resource and behavior packs in the order they should load, turn them on or off, or remove them.

<img src="screenshots/addons.png" alt="BDS Manager: Add-ons" width="700">

**Network Settings**

Everything needed to let friends join over the internet: detect your public IP (IPv4 or IPv6), set the ports, update the Windows Firewall rules, and see exactly what to forward on your router.

<img src="screenshots/public-access.png" alt="BDS Manager: Network Settings" width="700">

**Backups**

Back up worlds by hand or on a schedule, even while the server is running. Incremental backups store only what changed since the last one. Restore any saved backup from the list.

<img src="screenshots/backups.png" alt="BDS Manager: Backups" width="700">

**Logs**

Who played when, in which world and for how long, with the total time of each player. The daily log files can be read, filtered and searched here too, or opened in Windows.

<img src="screenshots/logs.png" alt="BDS Manager: Logs" width="700">

**About**

An overview of BDS Manager, the server, the loaded world, the network and the PC. BDS Manager's own updates are here too: it checks GitHub and can update itself.

<img src="screenshots/about.png" alt="BDS Manager: About" width="700">

**Language**

BDS Manager in English, German, French, Spanish, Arabic, Chinese (Simplified) or Chinese (Traditional), switched straight away with the globe at the top right. Here in German.

<img src="screenshots/language.png" alt="BDS Manager in German" width="700">

## What it does

- **Keeps its own data next to the exe.** Settings, downloads, install backups, file hashes and (by default) world backups are kept in a `Data` folder beside `BDS-Manager.exe`, so the app and its data can be moved or copied together. Paths such as `Data\downloads` below are inside that folder.
  - **A folder it can't write to** (such as Program Files): BDS Manager keeps its data in `%LOCALAPPDATA%\BDS Manager` instead, and the activity log says so.
- **Manages several servers.** Each one is an *instance* with its own name, folder, worlds, settings, players and backups, and several can run at the same time (see [Instances](#instances)). The status at the top left, on every page, shows the instance you select, its world and whether its server is running, and how many others are (such as **+1**): green **Online**, amber **Starting…** or **Stopping…**, grey **Offline**, blue **Running outside BDS Manager**, red **Not installed**. While the server is online under BDS Manager, the status also shows **Players: 2/10**: how many are on now (counted live from the console as players join and leave) out of `max-players`. Hover over it to see who is on. It refreshes every few seconds, so a server started or stopped outside BDS Manager shows up too.
- **Sets up a new server for you.** **New Instance** downloads the server and sets it up, the official release or the Preview version. The same offer appears on first launch, and when the server folder was deleted or emptied while BDS Manager was closed (see [Setting up a new server](#setting-up-a-new-server)).
- **Keeps itself up to date.** BDS Manager looks for a new version of itself on [GitHub](https://github.com/Crazy-Clown/BDS-Manager/releases) when it starts and every 24 hours. Switch off **Automatic Updates** (under **Software updates** in the BDS Manager box on the About page, beside **Check Now**) to stop these checks (they are on by default); **Check Now** checks straight away.
  - When there is one, a blue notice appears at the top right of the window. Click it to go to the About page, where **Update to …** installs it and **What's New** opens its release page. Nothing is downloaded or installed until you confirm.
  - The new `BDS-Manager.exe` is downloaded beside the current one and checked against the checksum GitHub lists. BDS Manager then closes, the new version takes its place and starts. If the server was running under BDS Manager, it is stopped safely first (with the usual warning if players are online) and started again afterwards. The `Data` folder isn't touched.
  - BDS Manager needs to be able to write to the folder it runs from. If it can't, it says so and nothing changes.
- **Reads the installed version from `bedrock_server.exe`** in your server folder (its file version), so the Server page shows the right version whether or not the server is running. If the exe is missing, it says "Not installed".
- **Shows what the server is doing.** In the Status box on the Server page, **World** (under **Server:**) is the world the running server loaded (from its "Level Name" line) with its seed from `level.dat`; when the server is stopped it shows the world it loads next. **Players** lists who is on, counted live from the console (for a server BDS Manager runs). **Uptime** is how long the server process has been running, and since when. The big **Server Actions** button at the top left of the window, on every page, starts and stops servers. **Stop Servers and Quit** (**Stop Servers and Quit** if several run), at the bottom left, always asks first and stops all of them. If players are online, the question lists who will be disconnected, and **Cancel** is the default. If you go ahead, it saves the world, stops the server and closes BDS Manager completely, instead of leaving it in the tray. If the server isn't running, it asks before quitting. Anyone who joins while the question is open is asked about separately. **Private IP** is the address of this PC in your network, and **Public IP** the one on the internet.
- **Checks minecraft.net** for the latest Windows server build when you click **Check for Updates** (the big button in the **Bedrock Server Updater** section of the Server page, or **Check for Server Updates** in the tray menu). While a newer version is known, the big button says **Update Available** instead. If you're already up to date, it says so (including when the server is running) and offers **Reinstall Anyway** to download and install the same version again, for example to repair the server's files.
- **Checks automatically, if you want it to.** Switch on **Automatic Bedrock server update check every**, under **Check for Updates** in the Bedrock Server Updater section (on by default), and BDS Manager checks at the interval you choose beside it, and also each time it starts while **Check on startup** (to the right of the interval; on by default) is on. At start-up every instance with that switch on is checked, not only the open one; an update for another instance is mentioned in a notification. The interval is a number and **minutes**, **hours** or **days** (24 hours unless you change it; at least 5 minutes). Switch it off to check only when you click **Check for Updates**. When a newer version is found, it asks whether to update now. **Update Now** downloads it, stops the server safely and installs it after you confirm. If BDS Manager is in the tray, a notification appears instead; click it to be asked. However often it checks, it asks about the same version at most once every 24 hours while it's running. With several instances, each keeps its own switch and interval, but they share one look at minecraft.net (one for official and one for Preview servers).
- **Installs updates by itself, if you want it to.** Switch on **Install updates after no player activity for** (under the automatic check option; off by default) and choose how long, in **minutes**, **hours** or **days** (90 minutes unless you change it). An update found by the automatic checks is then installed without any questions once the server has had nobody on it for that long:
  - BDS Manager follows players joining and leaving in the server console. The time counts from when the last player left, or from when BDS Manager started (it can't know who was on before that), so a long wait starts again whenever BDS Manager is restarted.
  - Just before installing, it asks the server with `list` and goes ahead only if the server reports 0 players. If someone is on, the wait starts again.
  - It downloads the update, stops the server safely, installs it and starts the server again if it was running. No windows open: progress shows under **Check for Updates** and in the log, and a notification says when it's done.
  - Your settings are kept, and the replaced files are backed up as with any update.
  - If anything fails, the server folder is put back as it was, the server is started again, and BDS Manager tries again 30 minutes later.
  - A server started outside BDS Manager is never updated automatically, because BDS Manager can't see who is on it.
  - **Check for Updates** still asks, as before.
- **Downloads the latest zip** when you choose **Update Now** (or **Reinstall Anyway**). Downloads are saved in `Data\downloads`. The last 3 are kept, and always the newest official release and the newest Preview version, so a new instance is made without downloading the same version again. The progress bar and the status text beside it in the Bedrock Server Updater section (half the space each) show only update progress; backups, restores, add-ons and world changes report in their own windows and in the activity log.
- **Asks before installing.** It then stops the server safely by sending the `stop` command, which saves the world, before it replaces any files.
- **Warns before disconnecting players.** Anything you do that stops the server checks first whether players are on: **Stop Server**, installing an update, restoring a backup, loading or deleting the active world, restarting for new world or port settings, and exiting BDS Manager. If anyone is online, a warning names them and the action, and you choose **Disconnect and Continue** or **Cancel** (the default). Players are counted live from the console, so this works for a server BDS Manager runs; a server started outside BDS Manager gets its usual "stop it?" question instead. Automatic installs never need this, because they only run once nobody has been on for the time you chose.
- **Lets you install later.** If you choose not to install straight away, an **Install downloaded &lt;version&gt;** button appears next to the version number, with a matching item in the tray menu. It's still there after a restart, as long as that download is newer than your installed version.
- **Keeps your configuration:** `server.properties`, `permissions.json`, `allowlist.json`, `packetlimitconfig.json` and `profanity_filter.wlist`. An update never replaces them with the new version's defaults:
  - **`server.properties` is merged:** you get the new version's file, with its current comments and any new settings, and your settings put back in exactly as you had them. Settings the new version doesn't list are kept at the end of the file. The log lists the new settings and where yours differ from the new defaults. Comments you added yourself aren't carried over, and a setting you deleted comes back with its default; the previous file is in the backup. Renamed settings can't be converted automatically.
  - **`packetlimitconfig.json` and `profanity_filter.wlist` are updated only if you never changed them,** that is, if yours is exactly what an earlier server version shipped. Otherwise yours is kept.
  - **`permissions.json` and `allowlist.json` are always kept.**
- **Resets settings when you ask for it.** **Reset to Defaults…**, under **Reset Server Configurations** on the Server page, opens a window where you tick what to reset for the instance shown (with several instances, the title names it): server settings, player permissions, the allowlist, network packet limits or blocked words. Nothing is ticked at first.
  - It happens straight away. If the server is running, it's stopped safely first (with the usual warning if players are online), and you're asked whether to start it again.
  - The defaults come from the package of your installed version in `Data\downloads`. If it isn't there any more, it's downloaded again (about 90 MB).
  - Resetting the server settings keeps the loaded world (`level-name`, `level-seed`), the ports and the public address. The active world's gameplay settings are reset with it; those of your other worlds aren't.
  - New servers come with the allowlist on, so after resetting the server settings only players on the list can join. If you also empty the allowlist, nobody can join until you add players.
  - The previous files are copied to `Data\instances\<instance>\backups\<timestamp>-reset-settings` first, so **Restore Settings…** can bring them back. If a file can't be written, all of them are put back.
- **Brings back earlier settings.** BDS Manager copies a settings file to `Data\instances\<instance>\backups` before every change it makes. **Restore Settings…**, under **Reset Server Configurations** on the Server page, lists these copies: when each was saved, what's in it, what was about to change, and how many differences there are with your settings now.
  - Select a copy to see each setting, player permission and allowlist entry it would change, now and after restoring. Everything is ticked at first; untick what you want to leave as it is now, or use **Untick All** and tick just what you want. With several lines selected (Ctrl+click or Shift+click), Space ticks or unticks them together. Network packet limits and blocked words are restored as whole files. A copy that's the same as now is gray.
  - Restoring server settings keeps the loaded world, the ports, the public address and any options a newer server added.
  - The server reloads a restored allowlist or permissions while it runs. For other settings it has to stop; you're asked first.
  - Your current settings are saved first, so you can undo a restore from the same list. **Open Folder** shows the files themselves.
  - The newest  copies are kept. Worlds have their own backups on the Backups page.
- **Never touches world folders.** Anything under a `worlds` folder is skipped, and files are never deleted.
- **Writes only what changed.** Every file in the package is hashed (SHA-256) and compared with the file already in your server folder. Identical files are skipped: they're not rewritten or backed up. The hashes of installed files are kept in `Data\instances\<instance>\file-hashes`, with each file's size and modified time. While those still match, a file isn't read again, so later updates are quicker. If the stored hashes are missing, files are compared by reading them, which is slower but gives the same result.
- **Shows its progress.** While installing, a window shows the current step (checking the package, installing changed files, finishing up), a progress bar, how many files are done and the file being handled. The bar on the Server page follows along.
- **Backs up before replacing.** Every file it replaces is copied to `Data\instances\<instance>\backups\<timestamp>` first, and the last 5 updates are kept in full; older ones keep only their settings files. If an install fails part-way, the replaced files are restored automatically.
- **Offers to start the server** when the update is done. The server runs with its console shown in the app, so you can type commands such as `list` or `say`.
- **Opens every prompt in the middle of BDS Manager,** wherever its window is, including all questions and messages during a download and install. When BDS Manager is hidden in the tray, they open in the middle of the screen.

### BDS Mode

BDS Manager works in one of two modes, which you choose when it first starts and can change at any time with the orange **BDS Mode** button at the top right:

- **Single-Instance Mode** runs one Bedrock server. The instance bar and the BDS Instance Manager are hidden, the big button in the sidebar is a plain **Start Server** / **Stop Server**, and the Network Settings page shows the settings of that one server only.
- **Multi-Instance Mode** runs several servers side by side, with **Server Actions**, the instance bar and the advanced network settings.

If you have several instances and switch to Single-Instance Mode, you choose which one to load from a list that shows each instance's world, whether its server is running and how many players are online. A server that is running on the instance you choose stays running. Any other running server is stopped safely first: you are asked before that happens, and shown the players who would be disconnected. The other instances are kept on disk and come back in Multi-Instance Mode.

### Instances

Each Bedrock Dedicated Server you run with BDS Manager is an instance. **BDS Instance Manager**, at the top of the Server page, has a list to choose the instance that all pages show, and two buttons:
- **New Instance** shows everything about the new server as one checklist that is filled in already: change what you like, then create it (see [Setting up a new server](#setting-up-a-new-server)). The server goes into a folder with the name of the instance in `Instances`, next to `BDS-Manager.exe`; **Other Place…** puts it somewhere else.
- **Manage Instances** lists them all, running or not: their labels, whether the server runs, the world it runs (or starts with), its TCP and UDP ports, official or Preview, the server version, size and, under **Running Process Location**, the path of their `bedrock_server.exe`. From here you can also change colours and labels, rename and duplicate them, and go to the **Network Settings** of one. **New Instance** here opens the same window as on the Server page; once you close it, **Manage Instances** is there again with the new instance selected (unless you chose **Network Settings** at the end). Instances whose `bedrock_server.exe` is missing are shown in red. To use a server that isn't in the list, click **Open Instance…** and choose its `bedrock_server.exe`, wherever it is on this PC: BDS Manager opens it and it stays there, gets the name of its folder and is remembered. BDS Manager then offers to set the Windows Firewall rules for that server if they don't allow it yet, looks on minecraft.net for a newer version of its kind, official or Preview, and asks whether to update if there is one.

It has a search box that filters the list while you type, by name or label, and completes what you type.

In this window, a double-click on an instance makes it the one that all pages show, as **Select instance** on the Server page does, and **New Instance** creates one.

**If you move or rename a server folder,** BDS Manager follows it: on the same drive it finds the folder again by itself, and the instance keeps its name, settings, players and backups. After a move from another drive into the `Instances` folder, it asks whether the server it finds there is the one that is missing. Anywhere else, select the missing instance in **Manage Instances**, click **Locate…** and choose its new folder.

**If a server is gone for good,** for example after you emptied its folder in File Explorer, its instance says **Not installed**. A **Refresh Instances** button then appears above **Manage Instances**; **Manage Instances** has one too, right of **Open Instance…**. It takes every instance whose server is missing off the list, and adds new ones it finds in the `Instances` folder. Nothing is deleted: the settings and backups of those instances are kept, for if their server comes back and you open it again.

**To delete an instance,** use **Delete…** in either window, or right-click it. One window lists every step before anything happens, and **Edit** unfolds the choices of a step:
- **Stop the server:** it is stopped safely first. If players are online, the window names them.
- **Server files and worlds:** the server folder is deleted for good. Untick **Delete for good, without the Recycle Bin** above **Confirm Deletion** to move it to the Recycle Bin instead; the same goes for its backups. A drive without a Recycle Bin, such as a network drive, always deletes for good. Turn the switch off to only take the instance off the list: no server files are deleted, and if you open it again later, it gets its settings back. BDS Manager itself and other instances are always kept if they are in that folder.
- **Windows Firewall:** the rules of this instance are removed. Windows asks for permission once. The step isn't there while BDS Manager doesn't [use the Windows Firewall](#windows-firewall).
- **Backups:** kept, unless you turn on **Delete its backups too**. Another instance can take them with **Import…** on the Backups page.
- **Logs:** its lines are deleted from the log files. With **Edit** they are moved to the [log archive](#logs-player-history-and-log-files) or left in the log files instead. If the instance is only taken off the list, they are left in the log files.
- **List and settings:** it is taken off the list. Its settings and player history are deleted with the server files.

The red button works only after you tick **Confirm Deletion**, if something is deleted or players are disconnected. **Pending** above it sums up what becomes of the instance, its worlds, players, backups and logs. The same window then shows a progress bar and each step as it is done, and anything that couldn't be deleted. If you delete the instance that is open, the newest of the others is opened afterwards (the window says which), so an instance is always open.

**To rename an instance,** select it in **Manage Instances** and click **Rename…** (or press F2, or right-click it). Its settings, player history and backups stay with it; the folder of the server keeps its name.

**To duplicate an instance,** click **Duplicate…** there, or right-click it. Choose a name and a place; the window says how much is copied and how much room there is. The copy gets the server files, worlds, add-ons and settings, but not the backups, the player history or its Discord webhooks. If the server is running, BDS Manager stops it safely for the copy and starts it again afterwards. If you cancel, nothing of the copy stays.

The right-click menu can also open the instance or its folder, copy its path, and create a new instance. On the empty area of the list it has **New Instance…** and **Open Instance…**. In **Manage Instances** it also has **Start Server** and **Stop Server**, **Rename…** and **Duplicate…**. When the instance has several worlds, **Start Server** there asks which one to start with, and loads it first if it isn't the active one. When all its worlds were deleted, it asks you to create a new world instead.

**What each instance has of its own:** everything in its server folder (worlds, `server.properties`, allowlist, permissions, add-ons), its backups, and every choice you make in BDS Manager: update checks and automatic installs, its backup strategy, public access, the settings and players of each world, known players, and the saved copies of its settings files. Only the language, the console colours, the backups folder, the list of strategies, the updates of BDS Manager itself and the log files are shared. To take players from one instance to another, use **Export…** and **Import…** on the [Permissions](#permissions-allowlist-players-and-kicking) page.

**Several servers at the same time.** **Instance Management** on the Server page has a card for every instance, with its name, labels, state, players, world and ports (rest the mouse on one that is cut off to see all of it), and its own **Start**, **Stop** and **Restart** (while it runs) buttons. **< Manage** unfolds a button for each page of that instance (Console to Logs); Logs opens the log files, followed by a pencil, **Manage Instance**, which opens Manage Instances with that instance selected. Updating one server doesn't stop the others. Switching to an instance only chooses which one the pages of BDS Manager show; it doesn't stop any server.
- **The bar at the top of a page** says which instance it is about. The Console, Worlds, Game Rules, Permissions, Add-ons and Logs pages have one, in the colour of the instance, with its state, players, world and labels. Choose another instance in its list. All pages then show that instance: the list on the Backups page chooses it too, the Discord settings are those of that instance, and Network Settings opens at its network settings. Choosing an instance in those lists works the same way.
- **Click an instance** to switch to it: all pages then show that one, and its card says **Currently Selected Instance**.
- **Updates** are shown for each instance: its card says **Up to date**, or has a blue **Update to …** button that shows the instance and offers to install the update. BDS Manager looks them up for every instance with automatic update checks, once a day.
- **Server Actions,** the big orange button at the top left, lists all instances, running or not, in their colours. Each has **Start** or **Stop**, an **Auto start** switch, and while its server runs a restart button left of **Stop**, the same as on its card in Instance Management; **Restart All**, **Start All** and **Stop All** are for all of them at once; Restart All asks once about the players online on any of the servers. The list moves with the window when you drag it. If players are online, you are asked before their server stops. While no instance is open, it is a green **Create Instance** button instead, which opens the New Instance window; once an instance is open, it is Server Actions again.
- **Auto start** chooses the instances whose server BDS Manager starts each time you open it. It is set for each instance on its own, here or with **Auto Start Instance on BDS Manager Launch** in [**Restart and Recovery Settings**](#keeping-the-server-running); the **Auto start** value on an instance's card shows it. Starting servers again after a crash, and when BDS Manager starts with Windows, is a separate switch for all instances in the same settings.
- **The menu of the tray icon** (right-click it) has **Start** or **Stop** for every instance, in its colour, and **Start All** and **Stop All**. While a server runs, the last item is **Stop All and Exit**: it asks once, naming the players online, then stops every server safely and closes BDS Manager.
- **Ports:** two servers can't use the same ports. A new or duplicated instance gets the first free TCP port from 19132 up (19132, 19133, 19134 and so on) and the first free block of UDP ports from 19194 up (19194-19294, 19295-19395, 19396-19496 and so on), saved in its own `server.properties`. Ports of an instance that you removed from BDS Manager are used again, and ports that another program on the PC uses are left out. **Keep the public IP up to date automatically** is on for it from the start. Before every start BDS Manager checks that the instance has a valid TCP port and UDP range, and fills in free ones if it doesn't. If you start a server whose ports are in use by another program, BDS Manager gives it free ports of its own without asking, also free of the instances that are stopped, and notes the new values in the log. If its ports, or part of its UDP range, are those of another server that is running (after `server.properties` was changed by hand, for example), it is not started: BDS Manager tells you which ports clash, and you change them on the Network Settings page. That page refuses ports that another instance is set to use, and restoring a backup whose ports another instance uses now offers **Restore Without Ports**, which keeps the ports the instance has. Its firewall rules then follow the new ports at the usual check before the start. Only one of the servers that run can be found by itself in the Friends tab on your network (`enable-lan-visibility`), because that always uses port 19132; players add the others with their address and port.
- **When you start a server,** a small window shows the ports players need and the addresses, to copy or to set up in your router. Turn **Show this at every start** off if you don't want it; a switch on the Network Settings page turns it on again. If BDS Manager has a question about the allowlist, it comes after you close this window.
- **Stop Servers and Quit** stops all of them. With only one instance, and in Single-Instance Mode, the button is called **Stop Server and Quit**. An update of BDS Manager starts the ones that ran again afterwards.
- The pages with worlds, game rules, permissions, add-ons and the console are about the open instance. **Server Metrics** shows all of them.
- Notifications, Discord messages and the lines in the log files name the instance if you have several, and questions and windows about an instance have its name and colour at the top.

**Colours and labels.** Each instance has a colour, so you recognize it at a glance in Instance Management, in the list of instances on the Network Settings and Backups pages, and on every window about it. BDS Manager picks one that isn't in use yet; click the coloured square to choose another of the 16. With **Labels…** in Manage Instances you give an instance labels of your own, such as `survival` or `test`, and find it by them.

**Upgrading from 3.14 or earlier:** the server folders BDS Manager knows become instances with the name of their folder. Nothing is moved. Each starts with the choices you had, and the old settings file is kept as `Data\settings-before-instances.json`. See [Backups](#backups) for what happens to your backups.

**Going back to 3.23:** the settings from before version 4 are kept in `Data\settings-before-4.0`. Quit BDS Manager, copy the files in there over those in `Data`, and start the older `BDS-Manager.exe`.

### Keeping the server running

Three switches under **Restart and Recovery Settings** on the Server page, all off until you turn them on. The daily restart is set for each instance.

- **Auto Start Instance on BDS Manager Launch.** The server of the instance that is open is started each time you open BDS Manager. Each instance has its own setting; **Auto start** in **Server Actions** is the same switch.
- **Auto start configured instances after a crash, and when BDS Manager starts with Windows.** This is one switch for every instance, also for those you add later. After a crash, BDS Manager starts the server that crashed again within a few seconds and shows a notification; other servers aren't touched. If it has already done so 3 times within an hour, it leaves the server stopped and says so. Stopping the server yourself, also with `stop` in the console, doesn't count as a crash. A server that hangs but doesn't close isn't noticed.
- **Restart the server every day at** a time you choose, in steps of half an hour. If players are online, it can:
  - **warn them in the chat 10, 5 and 1 minutes before** and then restart. Nobody is disconnected without a warning, also when they join at the last moment;
  - **wait until everyone has left**, or
  - **skip the restart that day.**

  A server that is stopped at that time isn't started. If the time passed more than half an hour ago, because the PC was asleep for example, the restart is left for the next day.
- **Start BDS Manager when you sign in to Windows.** BDS Manager starts in the notification area and, if **Auto start configured instances after a crash, and when BDS Manager starts with Windows** is on, starts the servers of the instances with **Auto start** on, and those that were running when BDS Manager last ended unexpectedly (a crash, a power cut or Windows shutting down). A server you stopped, or that was stopped when you closed BDS Manager as usual, stays stopped unless its instance has **Auto start**. After a power cut or a Windows update, they come back once you have signed in. This is a normal start-up entry for your Windows account: you can also turn it off in Task Manager, and the switch follows. If you move BDS Manager, start it once from its new folder.

### Discord Webhook Integration

BDS Manager can post what happens with your server on your own Discord server. Each instance can have two channels there, each with its own webhook and its own choice of messages:

- **Public Server Notifications**, for the channel your players read: when the server is online, and who is playing.
- **Private Admin Notifications**, for a channel only your admins can read: crashes, backups and updates.

You can set up both, or only one. It is all under **Discord Webhook Integration** on the Server page, for the instance chosen at the top of the page. **Enable Module** at the top of that section is the main switch, and it is off at first. Off stops all messages, announcements too, for every instance; the title of the section then says **Off**, and **Settings…** beside the switch is greyed out. Your webhooks and choices are kept for when you switch it on again.

For each of the two channels:

1. In Discord, on a PC or in a browser, point at the channel and click its gear (**Edit Channel**). Click **Integrations**, **Webhooks**, then **New Webhook**. You need the **Manage Webhooks** permission on that Discord server.
2. Click the new webhook, then **Copy Webhook URL**.
3. In BDS Manager, switch on **Enable Module** and click **Settings…** beside it. In the window that opens, under **Public Server Notifications** or **Private Admin Notifications**, click **Set Up Discord Integration…**, paste the URL and click **Save and Send Test Message**. The message appears in the channel straight away.

**Send Test Message** sends it again, **Change Webhook…** takes another URL, and **Disconnect Discord** makes BDS Manager forget the URL of that channel; your choices are kept.

<img src="screenshots/discord.png" alt="BDS Manager: Discord Webhook Integration" width="700">

Then switch on what each channel gets. Every message has its own switch.

**Public Server Notifications**

| Switch | Example |
| --- | --- |
| Server online | 🟢 **Survival Island** is online (version 1.26.71.1). |
| Server offline | ⚪ **Survival Island** is offline. Before a restart or an update: 🔄 **Survival Island** is restarting and will be back soon. |
| Player joined (off at first) | ➡️ **Alex** joined (2/10 online). |
| Player left (off at first) | ⬅️ **Alex** left (1/10 online). |
| First-time players (off at first) | 🎉 **Alex** joined for the first time (1/10 online). |
| Console social messages: say, tellraw and title (off at first) | 📢 Build contest tonight at 8! |
| Daily restart warnings | ⏰ **Survival Island** restarts in 10 minutes. (The same warnings as in the game chat, so only if players are online.) |

**Private Admin Notifications**

| Switch | Example |
| --- | --- |
| Server online | 🟢 **Survival Island** is online (version 1.26.71.1). |
| Server offline | ⚪ **Survival Island** is offline. |
| Server crashes | 🔴 **Survival Island** stopped unexpectedly and is being started again (attempt 1 of 3). |
| Backup succeeded (off at first) | 💾 The backup of **Survival Island** was saved. |
| Backup failed | ⚠️ The backup of **Survival Island** failed. The Logs page of BDS Manager shows why. |
| Bedrock server updates | 🆕 Version 1.26.80.1 of the Bedrock server is available (installed: 1.26.71.1). ✅ The server was updated to version 1.26.80.1. |
| BDS Manager updates available | 🆕 BDS Manager 4.3.0 is available (installed: 4.2.1), with a link to its release page. |
| BDS Manager update succeeded | ✅ BDS Manager was updated to version 4.3.0. |
| BDS Manager update failed | ⚠️ BDS Manager could not be updated to version 4.3.0. It still runs version 4.2.1. |
| Console social messages: say, tellraw and title (off at first) | 📢 Build contest tonight at 8! |
| Daily restart warnings (off at first) | ⏰ **Survival Island** restarts in 10 minutes. |

**Your own messages:** on the Console page, choose **Say**, **Tellraw** or **Title** with the button left of the box, and a colour if you like. With **Post on Discord** ticked, the message is also posted in the channels of that instance that have **Console social messages** switched on, in its colour. A `say`, `tellraw` or `title` typed as a command is posted the same way.

- **A crash in the public channel:** it has no switch for crashes. With **Server offline** on, it says that the server is restarting, or that it is offline if it stays stopped.
- **Each update is mentioned once,** when the automatic checks (or yours) find it, and again when it is installed. With **Automatic Bedrock server update check every** or **Automatic Updates** switched off, only your own checks find them.
- **No bot, account or open port is needed.** Messages go straight from your PC to Discord. They only go out: nothing can be controlled from Discord.
- **A first-time player** is one BDS Manager hasn't seen on any world of the instance before. Anyone who only played before you used BDS Manager counts as new once. Such a player is announced once: as a first-time player where that switch is on, otherwise as a player who joined.
- **Player names are only posted if you switch that on.** IP addresses, XUIDs and folders are never posted, and a name can't notify anyone, whatever is in it.
- **The URL is like a password:** anyone who has it can post in the channel. It is saved encrypted for your Windows account and never appears in the logs. On another PC you need to paste it again. If it got out, delete the webhook on Discord and make a new one.
- **The same webhook for both channels** is possible: a message that both want is then posted once.
- Messages are in the language of BDS Manager, and are posted while BDS Manager runs the server. If Discord can't be reached, BDS Manager tries again for about two and a half minutes, then writes it in the log. The server never waits for Discord.
- **Coming from version 4.2.1 or older:** Discord is set up again. The old webhook and choices are not taken over, and the module is off until you switch it on.

#### Discord with several instances

Every instance has its own two webhooks and its own choices. The Settings window opens on the instance chosen at the top of the page. To set up another one, choose it in the **Instance** list at the top of the window: everything in the window then applies to that instance, until you close it.

- **Instances can post in the same channel:** give them the same webhook URL.
- **Each message has the name and the colour of its instance**, so you can tell them apart in the same channel. Switch off **Messages in the colour of the instance** for plain messages of that instance that end with its name.
- News about BDS Manager itself is posted once in each channel, not once for every instance.

### Setting up a new server

BDS Manager sets up a server in three situations, always asking first:
- **New Instance**, on the Server page or in the welcome message at the first launch (see below).
- **An existing server folder without `bedrock_server.exe`:** choose **Download and Set Up** to install it there.
- **The server folder is gone at start-up:** it was deleted, or `bedrock_server.exe` was removed, while BDS Manager was closed. Choose **Download and Set Up** to recreate it there, or **Open Another Instance…**. If the folder is on a drive that isn't connected, BDS Manager says so and doesn't recreate it.

**New Instance** is one window with a list of steps. Each is filled in and has an **Edit** button that unfolds its choices. The window opens with the **Instance** step unfolded; **Continue** goes on to the next step, **Back**, left of it, opens the step before, and after the last one shows all the steps folded in, with **Create Instance**:

<img src="screenshots/new-instance.png" alt="BDS Manager: New Instance" width="520">

- **Instance:** its name, its colour, official release or Preview, and the folder. It also says whether the latest version is on this PC already: BDS Manager asks minecraft.net in the background.
- **World:** its name, seed, game mode, difficulty, cheats, the server name, the most players and so on. The world is called **World 1** at first, or **World 2**, **World 3** and so on if an instance has a world of that name already; the server name is that of the instance.
- **Players:** whether only players on the allowlist can join, the default permission, and players to add straight away, with their permission. With the allowlist on and nobody on it, **Create Instance** goes back to this step and says so: add a player, or turn the allowlist off.
- **Network:** the TCP and UDP ports. Free ones are filled in. The network interface is only there while [each instance can use its own](#a-network-interface-for-an-instance).
- **Windows Firewall:** whether BDS Manager adds the rules for these ports. The step isn't there while BDS Manager doesn't [use the Windows Firewall](#windows-firewall), or if a firewall of another maker decides on this PC.
- **Backups:** one of your backup strategies, or **Custom (create new)**. That saves your settings as a new backup strategy, which other instances can use too: give it a name at the top (without one, it gets the name of the instance), and switch on **Make it the default strategy** (it then needs a name of its own before the instance can be created) to use it for new instances and for every instance without one of its own. The step isn't there while [world backups are off](#backups).

Nothing is downloaded or changed until you click **Create Instance**. The window then shows how far it is, with a progress bar for all steps together and a tick for each step that is done. The steps are Get the server, Install the server, Network, Windows Firewall, Players and Permissions, Create the world and, while world backups are on, Backups with the strategy the instance got. Windows asks once whether Windows PowerShell may make changes: that is BDS Manager adding the firewall rules. **Close** is greyed out until it is done; then the window shows a **Start Server** button. If something fails, it says what, the instance you had is open again, and **Back to the Choices** lets you try again.

A version that was downloaded before, for another instance or an update, is used again from `Data\downloads`. Only a newer version is downloaded. Without a connection to minecraft.net, the newest one in that folder is used.

In an existing server folder, BDS Manager does this instead:
1. Downloads the latest server from minecraft.net (the official release or the Preview version, as you chose), or reuses a download it already has.
2. Installs it with the usual progress window. Worlds and settings already in the folder are kept.
3. Starts the server once in the background, with no prompts from BDS Manager. As soon as the server reports that it started, BDS Manager stops it. This first run creates the server's own files and the default world. Just before that first run, BDS Manager points the Windows Firewall rules at the new folder's `bedrock_server.exe`, so players can connect and Windows doesn't ask about the firewall itself. A window first says which rules are set and why Windows then asks whether Windows PowerShell may make changes: **Continue** sets them, **Skip** goes on with the set-up without changing them. The rules follow the server folder: they no longer cover a server folder used before.
4. Shows that the server is installed and ready, with these buttons:
   - **Create New World…** opens the usual [New World window](#new-worlds). Unless you choose otherwise, the world is loaded and the server starts with it straight away, which creates it.
   - **Start Server** starts the server.
   - **Close** closes the message.

The list on the left of the window has eleven pages: **Server** (status, updates, core server settings), **Console** (the activity log and server console), **Worlds** (world list, loading, editing and new worlds), **Game Rules** (the rules of the loaded world), **Permissions** (allowlist, player permissions and kicking), **Add-ons** (resource and behavior packs), **Network Settings** (making the server reachable online), **Backups** (backup settings, saved backups, restoring), **Server Metrics** (how busy the servers are), **Logs** (who played when, and the daily log files) and **About** (an overview of everything at a glance). The server's status, the **Server Actions** button and **Stop Servers and Quit** stay beside the list whichever page is open. Ctrl+Tab and Ctrl+Shift+Tab go to the next and previous page. The **Console** page uses the whole area for the activity log and server console: type a server command at the bottom and click **Send**. By default the console shows white text on a black background, so it's easier to read. Untick **Dark console** (beside **Send**) for black text on white; the choice is remembered. The console is saved each day, and the **Logs** page shows those files (see [Logs](#logs-player-history-and-log-files)).

### Preview servers

Minecraft Preview (beta) needs its own version of the Bedrock Dedicated Server, and players need Minecraft Preview to join it. There are two ways to set one up:
- **When you import a Minecraft Preview world**, choose **New Preview Instance…**. BDS Manager creates a new [instance](#instances) with the Preview version, opens it and shows the import again. If you already have a Preview instance, it also offers **Use My Preview Server**.
- **When you create an instance** (also at the first launch), choose **Preview (beta)** instead of **Official release**.

The two are kept apart:
- Each server has its own folder, with its own worlds, settings, players and add-ons. Setting up a Preview server changes nothing in the other folder.
- Preview servers are only updated with Preview versions, and full releases only with full releases.
- Each instance has its own backups folder. Importing backups of the other kind is refused. Backups from older versions of the same kind can still be restored: the server upgrades the world when it loads it.
- "Preview" is shown with the version and, on every page, under the server's status.

**To switch** between them, use the list at the top of the Server page. If you open a server that is newer than the latest official release and that BDS Manager didn't set up, it asks whether it is a Preview server.

### Language

BDS Manager is available in **English**, **Deutsch**, **Français**, **Español**, **العربية** (Arabic), **简体中文** (Chinese Simplified) and **繁體中文** (Chinese Traditional). Click the globe at the top right of the window; point at it to see the language in use. The window changes straight away, without a restart.

- The first time it starts, BDS Manager uses the display language of Windows if it has that language, and English if not. That is the choice **Same as Windows** in the Language window; a language you choose yourself is always kept.
- The console, the log files, and the names of settings such as `level-name` stay in English.
- Each language is a file in `Data\languages`: `english.json`, `german.json`, `french.json`, `spanish.json`, `arabic.json`, `chinese-simplified.json` and `chinese-traditional.json`. You can change any text in them. Choose the language again to see your changes. Your changes are kept when an update of BDS Manager brings new texts. (The `official` folder in there is BDS Manager's own copy, used to tell your changes apart.)
- **To add a language**, copy `english.json` to a new name such as `italian.json`, change `"language"` to the language's own name and `"culture"` to its code (`it`), and translate the texts on the right. It is then in the list. Keep the parts in braces, such as `{count}`, as they are; they may be moved within the sentence. A text that is missing, or that has a wrong name in braces, is shown in English.

The translations were not made by native speakers. Corrections are welcome as an issue or pull request.

### Worlds

The **Worlds** page lists every world in your `worlds` folder:

| Column | What it shows |
| --- | --- |
| World Name | The world's folder name. The active world (`level-name`) is in bold. |
| Status | **Running**: the server BDS Manager runs has this world open. **Loaded**: the active world, played the next time the server starts. **Not loaded yet**: a new world. Other worlds show nothing. It changes as soon as the server starts or stops. |
| Seed | The world's seed, read from its `level.dat`. A world the server hasn't created yet shows `level-seed` from `server.properties`, or "Random". |
| Created | When the world's folder was created. For an imported world, when it was imported. |
| Last played | When the server last saved the world, from `LastPlayed` in its `level.dat`. |
| Last backup | The newest backup and how many there are, or "No backups". |

**To play a different world**, select it and click **Load World**, or double-click it. For the active world the button reads **Already Active**.
- If the server is running, BDS Manager asks to stop it first, which saves the current world.
- It then sets `level-name` and `level-seed` in `server.properties`, taking the seed from the world's own `level.dat`, brings back the world's own settings (see below), and offers to start the server with that world.

**Each world has its own gameplay settings:** game mode, force game mode, difficulty, cheats, default player permission, force texture packs, view distance and tick distance. The server has one `server.properties` for all worlds, so BDS Manager notes these settings (in `Data\instances\<instance>\settings.json`) when you leave a world, and puts them back when you load it again. The message after loading lists what changed. A world you load for the first time since this was added has nothing noted yet; it starts with the settings in use, and you can change them with **Edit World…**. The server name, max players and ports are shared by all worlds. The allowlist and permissions are too, unless you [give each world its own](#permissions-allowlist-players-and-kicking).

A new world you haven't loaded yet is listed in gray with the status "Not loaded yet" (see [New worlds](#new-worlds)). Once loaded, it shows "Created on next start" until the server has started with it. The list keeps itself up to date: a world or backup that is added, removed or changed outside BDS Manager shows up within a couple of seconds. Pop-up windows and prompts open in the middle of BDS Manager, or in the middle of the screen when it's in the tray.

The buttons under the list are in two rows of equal width:

| | | |
| --- | --- | --- |
| **Load World** | **New World…** | **Edit World…** changes the active world's settings (see [Editing the active world](#editing-the-active-world)) |
| **Backup World** backs up the selected world | **Open World Folder** opens it in File Explorer | **Delete World…** |

**Backup World** works like **Backup now** on the Backups page, but for the selected world. For the active world it makes a live backup if the server is running. A world that isn't active isn't in use by the server, so its files are copied directly, even while the server runs. Each world's backups appear in the Backups list under its own name, with the usual full and incremental chain.

**Right-click menus:**
- Right-click a world to select it and choose **Start World**, **Stop World**, **Load World**, **Open World Folder**, **Edit World…**, **Copy World…**, **Backup World**, **Export World…** or **Delete World…**. **Load World** is greyed out for the world that's already loaded. **Edit World…** is available only for the active world, because it edits `server.properties`.
- **Start World** starts the server with that world. If it isn't the active world, it's loaded first with its own settings; if the server is running another world, you're asked before that one is stopped. **Stop World** is available for the world the server is running, and stops the server safely, with the usual warning if players are online.
- Right-click the empty area of the list, or anywhere else on the page, for **New World…**, **Import Local World…** and **Import World…**. Both import items are in a world's own menu too, above **Export World…**.
- The keyboard's menu key (or Shift+F10) opens the same menus.

**To import a world**, click **Import World…** (at the top right) and choose a `.mcworld` file, or a `.zip` of a world.
- BDS Manager looks at what's in the file, not at its name. Resource packs, behavior packs, Java Edition worlds and damaged or incomplete worlds are refused, with the reason.
- You see what the file holds and can change the world's name. An existing world is never replaced.
- Resource and behavior packs that come with the world are put in the world's folder and copied to the server's `resource_packs` and `behavior_packs` folders. If the world uses packs that aren't in the file or on the server, they're listed by name and you choose: **Load World and Add Packs** loads the world and opens the Add-ons page, where you can import them; **Remove Missing Packs** takes them out of the world. Either way, the original world isn't changed.
- **Marketplace packs don't work on a dedicated server:** they're encrypted, and only Minecraft itself and Realms can use them. If the world uses any, or encrypted packs inside it, BDS Manager names them before you import it, so you can decide whether the world is still worth importing without them. If you go ahead, they're removed from the imported world. The original isn't changed. On the Add-ons page they show "(Marketplace)" as their folder.
- **Minecraft Preview worlds need a Preview server:** a world last opened in Minecraft Preview (beta) doesn't work with the full release of Minecraft or its server. BDS Manager tells you before the import and offers to create a Preview instance for it (see [Preview servers](#preview-servers)). On a Preview server, a world from the full release becomes a Preview world; the original isn't changed.
- The world's own game mode, difficulty and cheats setting are used when you load it.
- **Player data isn't carried over.** Everyone starts without their items, XP and ender chest. To keep items, open the world offline first, put them in a normal chest and export it again; then collect them from the chest on the server.
- While it's copied, a progress window shows how far it is. **Run in Background** hides it: the progress is then shown at the top left of the main window, and clicking it brings the window back. A message says when the import is done.
- Afterwards you can load the world straight away. From there it works as for a new world: you're asked which players may join if each world has its own allowlist, and whether to start the server.

**To import a world from Minecraft on the same PC**, click **Import Local World…**. It lists the worlds Minecraft has for the Windows user who is signed in (Minecraft for Windows, its older Microsoft Store version and Minecraft Preview), with the one played last on top. Choose one, and it's copied to the server under its own name, with the packs it uses. The original isn't changed. Everything else works as above, including the note about player data. Quit the world in Minecraft first. The button is only there if Minecraft is installed on this PC.

If other people sign in to this PC with their own Windows account, the list has an **Other Windows Users…** button that adds their worlds. Windows keeps each user's files private, so it asks for administrator permission first. A separate helper then looks for the worlds and copies the one you choose; BDS Manager itself keeps running without administrator rights.

**To play a world on another PC**, select it and click **Export World…**. It's saved as a `.mcworld` file with its packs, including packs that are only in the server's folders. Its progress window has **Run in Background** too, as for an import. Double-click the file on the other PC and Minecraft imports it. The world must not be in use: if the server is running it, the server is stopped safely first. Player data isn't carried over here either, so put items in a normal chest before you export.

**To copy a world**, right-click it and choose **Copy World…** (under **Edit World…**). It opens the New World window as **Copy World**, filled in from that world: its game settings, and its seed, which can't be changed because the copy has the same terrain. The name is the world's with **(Copy)** after it. If that one exists already, it is **(Copy) (1)**, **(Copy) (2)** and so on. The Players step is the same as in New World. **Add the world to the list, start it later** is chosen to begin with. If the server has the world open, BDS Manager says first that the server has to be shut down for a clean copy, and how many players will be disconnected. The window then has a **Stop the server** step. The server is stopped when you click **Copy World** and stays stopped afterwards: start it again yourself when the copy is done.

**To delete a world**, select it and click **Delete World…** (or press Delete). A window lists what happens, step by step, and **Edit** changes a step:
- **Stop the server:** only if it is running that world. It's stopped safely, and the players who are disconnected are named.
- **Backups:** **Make a backup before deleting** is on unless you turn it off. If the backup fails, the world isn't deleted. **Delete historical backups** is on too: the backups the world has already are deleted once the world is, and the backup made just before is always kept. Turn it off to keep them.
- **World files:** the world folder is deleted for good. Untick **Delete for good, without the Recycle Bin** above **Confirm Deletion** to move it, and the historical backups, to the Recycle Bin instead.
- **Next world:** only if the server is running the world. The last played of your other worlds is loaded in its place, or another one you choose here. If you delete the active world while the server is stopped, the last played one is loaded without this step, and **Status** names it.

The **Status** section sums it up with the name and colour of the instance. Nothing is deleted before you tick **Confirm Deletion** and click the red button. The steps stay in the window under a progress bar, and each says what came of it. If the server had to be stopped, **Start Server** starts it with the next world. If there is no other world, starting the server asks you to create a new one in the **New World** window first.

While the worlds are backed up, the Backups step says **Backing up "world"**. While they're deleted, the heading names them. **Run in Background** hides the window while it works, so you can go on using BDS Manager for large worlds. A notice at the top left of the main window, where running backups are shown, says what it's doing (**Backing up "world"** during the backup, **Deleting "world"** after that) and how far along it is. Click the notice to bring the window back. When it's done, a message says so, and it also says the backup was made if you chose one. If something went wrong, the window comes back with what happened.

**To delete several worlds at once,** select them with Ctrl+click or Shift+click (Ctrl+A selects all of them) and click **Delete 3 Worlds…**. The same window lists them together. One that can't be backed up is not deleted, and you're told which. The other buttons work on one world at a time.

### Backups

Everything about backups is on the **Backups** page.

**Enable Backups**, at the top of the Backup settings, turns world backups on or off for all instances. When it is off, the settings fold away, nothing is backed up (also not on a schedule), and the saved backups can't be restored, imported, exported or deleted; **Backup World** and the backup items in the right-click menus are greyed out, and the New Instance, Delete Instance and Delete World windows leave out their Backups step. The backups themselves and all your settings are kept, and come back as they were when you turn it on again.

**Backup now** saves the active world, together with the server's settings files, as a ZIP file in a `world_backups` folder, in which every [instance](#instances) has a folder with its name. `world_backups` is in BDS Manager's `Data` folder, next to `BDS-Manager.exe`; use **Change…** to put it somewhere else, for all instances. Renaming an instance renames its backups folder too. The page has a **Backup now** button for each instance, whether it is open or not. Inside each ZIP, the world's files sit in a folder named after the world, and copies of `server.properties`, `allowlist.json`, `permissions.json`, `packetlimitconfig.json` and `profanity_filter.wlist` (those that exist) sit in a `server config` folder.

**Upgrading from 3.23 or earlier:** version 4 starts with a clean list. Backups in `Data\world_backups\<instance>` are shown as before. Others, such as those in a folder you chose for one instance, those of Preview servers (which were in `world_backups_preview`) and those from 3.14 or earlier, stay where they are and aren't listed; **Import…** takes them over.

**Backup strategies** say when worlds are backed up, how, and how many backups are kept. **Manage Strategies…** adds, changes and deletes them; each has a name and:
- whether worlds are backed up automatically (**Automatic Backup every**), and how often while the server is running: a number with **minutes**, **hours** or **days** beside it, from 5 minutes to 30 days. The strategy shows it again in the unit you chose.
- how many of the newest backups are kept of each world (**Total snapshots to retain in Backup chain**)
- **Full, then incremental per schedule** or **Full backups only**

Or a strategy can make **no backups**: switch on **Disable Backups** in it, and the worlds of the instances that use it are never backed up, not on a schedule and not by hand (Backup now and Backup World are greyed out for them: point at one to see why, and Delete World makes no backup first). Their existing backups are kept, and can still be restored or deleted. BDS Manager comes with one such strategy, **Default (No backup)**, as the default one (it can't be edited, so **Edit…** is greyed out for it), and with **Normal**, which backs up every 15 minutes and keeps 24 backups; choose either for an instance on this page, or in the Backups step of New Instance, where **Default (No backup)** is selected to begin with.

A new BDS Manager begins with one strategy, **Default**: every 15 minutes while a server runs, incremental (the first backup of each world is a full one), keeping the newest 24. That covers about six hours of playing; raise the number kept to go back further. If you already use BDS Manager, your strategies stay as they are.

Choose the strategy of each instance under **World Backup Strategies**, where you also see its last and its next backup. The **Default strategy**, at the top of the page, is for every instance without one of its own. If you delete a strategy, the instances that used it get the default one; when that one makes no backups, BDS Manager says so before you confirm.

**Network settings in backups.** Every backup has the server's settings files, so the ports and the public IP in `server.properties` are in it. With **Back up network settings** (beside **Enable Backups**; off by default, for all instances), new backups also have what BDS Manager itself keeps: the network interface of the instance, IPv4 or IPv6, the automatic public IP updates and the UDP ports. A restore of such a backup then offers **Also restore the network settings of the instance**, which isn't ticked at first. It brings the ports and the public IP back even if you keep the settings files there are now. An adapter that isn't in the PC any more is left out. While the switch is off, a restore doesn't offer it. The IP settings of the adapter in Windows are never part of a backup.

**The whole world folder is backed up:** the world database, `level.dat`, the world's `behavior_packs` and `resource_packs` folders, `world_behavior_packs.json`, `world_resource_packs.json` and every other file in it, whether the server is running or not. A restore brings all of it back.

**Full and incremental backups.** The first backup of a world is always a full backup, `world_backups\<instance>\<world>\<yyyy-MM-dd_HH-mm-ss>_full.zip`. It is the *locked master*: it's marked read-only, and later incremental backups build on it. Each [strategy](#backups) says which kind it makes:
- **Full, then incremental per schedule** (the default): after the master, each backup (`..._incr.zip`) stores only the world files whose contents changed since the previous backup, plus the settings files. Every ZIP holds a `backup-manifest.json` listing every world file with its size, time and SHA-256 hash, and which ZIP in the chain holds it. A file with the same size and time as last time is taken as unchanged without being read. Any other file is hashed, and stored only if its hash differs. Any incremental backup can be restored on its own: the app rebuilds the world from the master and the incrementals it needs.
- **Full backups only**: every backup is a new locked master.
- **Backup now** (and **Backup World** on the Worlds page) asks first: you can type a **note**, such as "Before the castle", and if the world already has a master, choose whether this backup is incremental or a new full backup. The note is shown in the **Note** column of the list and before a restore. It is kept in the ZIP itself (as its comment), so it stays with the backup. Up to 100 characters.
- Scheduled backups follow the strategy of the instance.
- A new full backup is made automatically if the world has no master yet, if a backup the chain depends on is missing, after Keep − 1 incremental backups (at most 50), or if only 1 backup is kept. The log says why.

**How backups run.**
- Backups run in a separate process (`BDS-Manager.exe --backup-worker`), so the app stays responsive. Several worlds can be backed up at the same time, one for each instance.
- **Backups at the same time** (Backup settings) is how many world backups run at once, for all instances together: 1, 2 or 3, and 1 to begin with. A backup that comes due while that many are running waits its turn and starts by itself when another has ended; it shows "Waiting for another backup to finish…" in Active Backups and can be cancelled there. A backup you start yourself goes before the scheduled ones that wait. While a backup waits, its server is not asked to pause saving yet.
- **Active Backups** opens when you start a backup. It shows every backup that is running, in the colour of its instance, with the world, the type, the step, a progress bar, the current file and a **Cancel** button. **Run in Background** hides it. Once they have all ended, the button says **Completed**. While backups run, also scheduled ones, a notice at the top left of BDS Manager shows how far they are; click it to open the window again. You can open other instances meanwhile.
- **Live, while BDS Manager runs the server:** the backup uses the server's own `save hold` / `save query` / `save resume` commands, so players stay online. Saving is paused only while the files the server writes (the world database and `level.dat`) are copied; the rest of the world folder is read after saving resumes. The ZIP is written after the server has resumed (backups are stored uncompressed, which is quicker; the world data is already compressed by the server), and the log shows how long saving was paused.
- **While the server is stopped:** the world folder is read directly.
- **A server started outside BDS Manager** can't be backed up live, because BDS Manager can't read its replies. Start the server from BDS Manager, or stop it first.
- Each new ZIP is written as a `.partial` file, then read back and checked against its hashes before it gets its real name, so a half-written backup never appears in the list. A cancelled or failed backup leaves nothing behind.
- **Scheduled:** **Back up automatically** in the strategy turns them on and off. Scheduled backups run for every instance whose server BDS Manager is running. They save the loaded world, and the other worlds of that instance that changed since their last backup.
- **Kept:** the newest N backups of each world (24 by default). An older backup is removed only when no kept backup depends on it, and the newest master is always kept.

**World backups** lists every backup of every world of every instance, newest first, with the instance and its colour, the date, type, size and note. The type is Full (locked master) or Incremental. Use **Show** to filter it to one instance, one world, or one world of one instance. A backup is always restored to the instance it came from. Backups made by earlier versions of BDS Manager are listed too, marked "Full (older format)" or "Folder (older format)", and can be restored the same way.

**To restore**, select a backup and click **Restore World…** (beside **Refresh**, above the list), double-click it, or right-click it and choose **Restore World…**.
- If the backup includes settings files, you're asked first whether to **keep the settings files that are in the server folder now** (the default) or **replace them with the ones saved in this backup**. Backups made before version 1.5 have no settings files, so this step is skipped.
- A final confirmation then lists exactly what will happen: for an incremental backup, which master it's rebuilt from; which settings files are used; and whether the restored `server.properties` switches the active world. Nothing changes until you confirm.
- If a ZIP the backup needs is missing, the app says which one and doesn't restore.
- If the server is running that world, or settings files are being replaced while it runs, the server has to stop. After the confirmation you're asked separately, **Stop Server and Restore** or **Cancel** (which leaves the server running and changes nothing). It's stopped safely, so the world is saved first.
- When the restore has finished, the app offers to start the server: again if it stopped it, or now if the restored world (or its restored settings) is the one the server runs. If the restore fails after the server was stopped, the world is left as it was and the app offers to start the server again.
- Replaced settings files are copied to `Data\instances\<instance>\backups\<timestamp>-restore-settings` first.
- The world as it is now is saved first as a full backup marked "Saved automatically before a restore", so a restore can be undone.
- The backup is unpacked and every file is checked against its saved hash before your world folder is touched. If anything goes wrong, the world is left as it was.

**To delete backups**, select one and click **Delete Backup…** under the list (or press Delete, or right-click it), then confirm. To delete several at once, Ctrl+click or Shift+click them (Ctrl+A selects all); the button then reads **Delete N Backups…**. Deleted backups are deleted for good; untick **Delete for good, without the Recycle Bin** in the confirmation to move them to the Recycle Bin instead. Deleting a full backup (the locked master) also deletes all the incremental backups in its chain, because they can't be restored without it: the confirmation warns you and lists each one first. Incremental backups are deleted before their full backup, so a failure part-way never leaves an incremental backup without its master.

**To move backups to another PC**, use **Export…** here and **Import…** there (both at the right above the list).
- **Export…** lists your backups with one row for each full backup and the incremental backups built on it: they are only of use together, so they can't be split. If backups are selected in the list, theirs are ticked; otherwise the ones of the world shown are. Then choose where to put them, such as a USB stick or a network share. They go into a `world_backups` folder there. Exporting to the same place again adds only what it doesn't have yet.
- **Import…** takes such a folder, the other PC's own `world_backups` folder, the folder of another instance or of one world in it, or a folder that holds it (such as a copy of the whole BDS-Manager folder). Tick the ones you want. A row that can't be ticked is here already, or can't be restored because the full backup it is built on is missing.
- If a world with that name is already here, the imported backups go under a name of their own, such as "Survival (imported)", and restoring one makes a world with that name. Tick **Add them to the backups of the world with the same name** if it is the same world and you want them together.
- Every backup is copied, then read back and checked against its saved hashes. A damaged one is left out, with those built on it, and named at the end. **Cancel** keeps what was already copied completely. The originals are never changed.
- **Run in Background** hides the progress window while backups are copied: the progress is then shown at the top left of the main window, and clicking it brings the window back. A message says when it's done.
- **Imported backups are kept until you delete them.** They don't count towards **Total snapshots to retain in Backup chain**, and new incremental backups never build on them.
- Backups include the server's settings files, such as the allowlist with its player names, so treat an export like the server itself.

### Network Settings

**Basic Network Settings**, at the top of the page, shows which servers are running and on which ports, and warns about instances that can't run at the same time because they use the same ones. **Network Instance Settings** below it has a section for each instance, in its colour, with everything described here; every section has its own buttons. The sections are folded in at first, with the private IP address and the ports in their title; **Network** on the card of an instance opens its section. If you change something that a running server uses, BDS Manager asks whether to restart that server.

The page writes your public IP address into `server-public-ip` and the UDP port range into `server-udp-ports`, the format servers from 1.26.70 expect:

```
server-public-ip=203.0.113.10
server-udp-ports=19135-19155
```

If the local ports differ, both ranges are written (`server-udp-ports=21200-21220:19135-19155`, public then local). Older files with the IP in front of the ports still work in BDS Manager; the IP moves to `server-public-ip` the next time the IP or the ports are written, because the server refuses to start with two different addresses.

- **Detect Public IP** looks up your address (via api.ipify.org, with checkip.amazonaws.com and icanhazip.com as fallbacks). **Address type** (**IPv4** or **IPv6**) chooses which kind of address is looked up and applied (IPv4 unless you change it; IPv6 uses api6.ipify.org, ipv6.icanhazip.com and v6.ident.me). You can also type it in. It fills in the box; **Apply Settings** writes it.
  - Both kinds go in `server-public-ip`, which holds one address. With an IPv6 address there, players who only have IPv4 may not be able to join, so IPv4 suits most servers.
  - Switching doesn't change `server.properties` by itself; click **Apply Settings**. If automatic updates are on, the next check writes the kind you chose.
  - An IPv6 address belongs to one PC, so detect it on the PC that runs the server. Allow the ports in the router's IPv6 firewall instead of forwarding them. Windows may use a temporary IPv6 address that changes regularly; if so, type in the PC's permanent one and leave automatic updates off.
- **Keep the public IP up to date automatically** (on by default, for every instance): BDS Manager looks up your public IP each time it starts and every 24 hours while it runs. It does this once for all instances, whether their servers run or not. If the IP has changed, it updates `server-public-ip` silently (uncommenting the line if needed), without asking. With the switch off, the `server-public-ip` of that instance is never changed automatically. (BDS Manager still looks up the IP once when it starts, only to show it on the **About** page.)
  - Only the IP is changed. The UDP port ranges are kept exactly as they are written, `server-port` is never touched, and no firewall rules are changed.
  - Before each change, the previous `server.properties` is copied to `Data\instances\<instance>\public-ip-backups\<timestamp>`. That folder is separate from the install backups, so these copies never push an install backup out, and they are never deleted or overwritten. World backups are not touched.
  - If the server is running, it picks up the new address the next time it starts; the log says so.
- **UDP ports** takes a range such as `19135-19155`, or a single port.
- **Local ports** is optional. Leave it blank to use the same range, or enter a range of the same size if your router maps to different ports on this PC.
- **Apply Ports**, beside the UDP ports, writes only `server-udp-ports`, without looking up the public IP.
- **Apply Settings** writes everything on the page that goes in `server.properties`: the server port, the public IP and the UDP ports.
- **Reset to Current**, the orange button beside it, puts the settings in use back in the boxes. It lights up once you change something.
- **If you leave the page with changes you haven't applied** (or close the window, or quit), BDS Manager lists them and asks whether to apply or discard them, or to stay (**Cancel**). Applying them also updates the firewall rules if a port changed; Windows may ask for permission.
- **Apply Ports** and **Apply Settings** ask first, uncomment the settings' lines in place and back up `server.properties`. If a setting is on more than one line, the extra lines are commented out. An existing backup copy is never overwritten.

**Server port, TCP** shows `server-port` (19132 by default). **Apply Port** asks for confirmation, then writes `server-port=` immediately, backing up the file first.

#### Network adapters and static IP addresses

**Advanced Network Settings (Experimental)** only has a switch at first, **Let each instance use its own network interface**. Turning it on first warns that this is an experimental feature to use at your own risk, for which advanced networking knowledge is recommended; turning it off folds the section in again. While it is on, the section lists the network adapters of this PC that can have an IPv4 address: whether they are connected, their IP address, whether it comes from the router (DHCP) or is static, the subnet mask, the gateway and the DNS servers. Select one for its device, hardware address, link speed and current throughput. The buttons below, or a right-click on an adapter, do the following:

- **Change IP Settings…** sets a static address, subnet mask, gateway and DNS servers, or goes back to DHCP. Settings that can't work are refused, and so is an address that another device already answers to.
  - Windows asks for an administrator. BDS Manager then tests the connection. If it works, the new settings are kept. If not, you choose between **Go Back** and **Keep Anyway**; without an answer within a minute, the earlier settings come back. They also come back if BDS Manager is closed or the change cuts you off.
  - If the address changes, the port forwarding rules in your router need the new one.
- **Use DHCP** lets the router give the address and the DNS servers again.
- **Test Connection** checks, through that adapter, that it has its address, that the router answers, that the internet can be reached (1.1.1.1, 8.8.8.8 or www.minecraft.net on port 443) and that the DNS servers answer. A firewall in your network that blocks these can make the test fail. **Cancel Test** ends it early; after a change of the settings, you then choose whether to keep them.
- **Choose for Instance…** chooses the adapter of an instance. **Network interface** in the section of the instance does the same, and shows the addresses of that adapter. At first it is **Default interface**: players can join through every adapter. Both are only there while **Let each instance use its own network interface** is on. See [A network interface for an instance](#a-network-interface-for-an-instance).
- **Network Adapters** and **Windows Firewall** open the windows of Windows as administrator.

#### A network interface for an instance

Most PCs have one network, so this is off at first: every instance uses the default interface of the PC, and players can join through every adapter. If the PC has several networks, turn on **Let each instance use its own network interface** under **Advanced Network Settings (Experimental)**. Turning it off again puts all instances back on the default interface, but keeps what was chosen for each. If a server that runs has an adapter of its own, all servers have to be stopped for that: BDS Manager says which, and stops them if you agree.

While it is on, choose an adapter as the **Network interface** of an instance, or when you create it with **New Instance**, to keep its server to that network:

- **Players can only join through this adapter.** The Bedrock server has no setting for it and listens on every adapter, so the Windows Firewall does this: BDS Manager makes the rules of the instance for that adapter only, and turns off other inbound rules that let players in to this server through every adapter, such as those Windows makes itself. Windows asks for permission. The rules belong to the adapter, not to its address, so they stay right if its IP address or its name changes. This needs the Windows Firewall: with a firewall of another maker, limit the server there.
- **The server only starts while the adapter is connected.** If it is unplugged, turned off or without an IP address, BDS Manager refuses to start the server, says why and takes you to the network settings of the instance. Automatic starts wait up to 60 seconds for it first. The server isn't started either while the firewall rules would let players in on another network.
- **If the connection is lost while the server runs**, or the adapter gets another IP address, a notification tells you. The port forwarding in the router then needs the new address.
- **Everything is logged:** adapters that are connected, disconnected or get another address, refused starts, firewall rules and public IP addresses. Search for `Network` on the [Logs](#logs-player-history-and-log-files) page to find these lines; those about one instance start with `Network [name]`.
- **Router configuration requirements** shows the private and the public IP address of each instance. The public IP of an instance with its own adapter is looked up through that adapter. It is hidden while no instance is open, as there is nothing to forward yet.

Every instance still needs its own ports. With adapters on two different internet connections, Windows can send the answers of a server out through the other one, and players from the internet then can't join; on one network with one router this doesn't matter. BDS Manager finds this out by itself: it compares the routers of the adapters and, if they differ, the public IP addresses. If the connections seem to be separate, it warns you when you choose the adapter and in the section of the instance. It is only a warning: with a VPN, or a router that shares several internet connections, it can be wrong.

#### Windows Firewall

The top of the page shows whether the Windows Firewall is **On** or **Off** for the networks the PC is connected to, or replaced by the firewall of another maker. The About page shows the same. If no firewall protects the PC, BDS Manager tells you once with a notification, and **Open Windows Security** takes you to where you can turn it on. This is checked when BDS Manager starts, before a server starts and when you open the page.

**Use the Windows Firewall** sets whether BDS Manager makes and checks rules there. It is on by default if the Windows Firewall is the one that protects this PC. The switch never turns the Windows Firewall itself on or off, and rules that are already there stay.

**With a firewall of another maker** (as listed in Windows Security under **Manage providers**), rules in the Windows Firewall have no effect. The page then names that firewall, the switch is off, and one button for that firewall takes the place of the buttons below. If BDS Manager can't open it, the button lists what to allow there: the TCP port, the UDP ports and the server's program. You get the same list after you change ports or set up a new server.

After every port change (**Apply Port**, **Apply Ports**, **Apply Settings**, or applying when you leave the page), BDS Manager updates two inbound allow rules. You can also click **Update Firewall Rules** at any time.

**TCP Rule** and **UDP Rule** show the rule of the instance as Windows has it: on or off, its ports and its program. From there you can copy its name and open Windows Firewall; Windows has no way to open its window at one rule, so click **Inbound Rules** and look for the name. **Network Adapters** opens the network connections of Windows (`ncpa.cpl`) as administrator, and **Windows Firewall** opens Windows Defender Firewall (`wf.msc`) as administrator, so you can see and change the rules: Windows asks for permission first. So does the button in the window of a rule.

| Rule name | Protocol and ports | Taken from |
| --- | --- | --- |
| Bedrock Dedicated Server (*instance*) TCP | TCP `server-port` | `server.properties` |
| Bedrock Dedicated Server (*instance*) UDP | UDP range | the instance's **Local ports** box, or **UDP ports** if that's blank (never from `server.properties`) |

- **Names:** every instance has its own two rules, with its name, such as `Bedrock Dedicated Server (Survival) TCP`. After you rename an instance, BDS Manager offers to rename its rules, and asks again when you start its server. Rules from before version 4 are recognized and replaced the next time. If you delete an instance, its rules can be removed with it.
- **Scope:** both rules apply to all profiles (Domain, Private and Public), and only to the server folder's `bedrock_server.exe`.
- **Replacing:** existing rules with these names are replaced, so there's never a duplicate.
- **Notice first:** before changing anything, a notice lists the exact rules.
- **Permission:** if BDS Manager isn't running as administrator, Windows then shows its permission (UAC) prompt.
- **Status:** the page shows the rules last created, and flags them **Out of date** when the ports no longer match.
- **Checked before every start:** before the server starts, BDS Manager reads the rules from Windows. If they are missing, turned off, made for a different `bedrock_server.exe` (another folder), or don't cover the ports, it asks: **Repair and Start** sets the rules again and turns them on (Windows asks for permission) and then starts the server, **Start Anyway** starts without changing them, and **Cancel** doesn't start. If the repair fails, or you dismiss the Windows prompt, BDS Manager says so and offers **Try Again** and **Go to Network Settings**, which opens the settings of that instance. A rule that blocks the server is reported too; remove it or turn it off in Windows Defender Firewall. Restarts after an automatic update don't wait for an answer: the server starts, and a notification offers the repair. If the rules can't be read, the server starts and the activity log says so.

On your router, forward TCP `server-port` and the UDP range to this PC. The **Router configuration requirements** section of the page lists exactly what to forward, to which local address, and the address and port players connect to. It also shows the steps, opens your router's page, and links to help for port forwarding: guides by router model on [portforward.com](https://portforward.com/) and a [step-by-step guide on wikiHow](https://www.wikihow.com/Set-Up-Port-Forwarding-on-a-Router).

> Be careful with your router's rules: an open port can be reached by anyone on the internet, and a wrong rule can expose your PC or other devices. Forward only the ports listed, only to this PC. If you aren't sure, ask someone who knows about networks to do it for you.

### Permissions: allowlist, players and kicking

The **Permissions** page has two boxes:
- **Allowlist** has the **Allowlist** switch, with **Separate allowlist and permissions for each world** beside it, and says what the setting means: only players on it can join, anyone can join, or it is on but empty, so nobody can join. The **Allowlist** switch turns it on or off (`allow-list` in `server.properties`). The server reads that only when it starts, so BDS Manager offers to restart a running server.
- **Players and Permissions** lists everyone BDS Manager knows about, with their **Status**, **XUID**, **Permission** and whether they're on the **Allowlist**. The status is **Online** or **Offline**; online players come first, in bold. If the server runs outside BDS Manager, it is **Unknown**, because BDS Manager can't see who is on it. Players appear here once they join while BDS Manager runs the server, or when they're on the allowlist or in `permissions.json`. The box grows with the window, down to the bottom of the page.

Changes are only marked at first, and saved to the file when you click **Apply Changes**. The previous file is backed up first. If BDS Manager is running the server, it sends `allowlist reload` or `permission reload` so the change applies at once. A server started outside BDS Manager is sent the same command through its console window, if possible; otherwise the change applies at the next start.

**Separate allowlist and permissions for each world** (a switch, off at first): the server has one allowlist and one set of permissions for all worlds. With this on, BDS Manager notes the ones of the world you leave (in `Data\instances\<instance>\settings.json`) and puts back those of the world you load: the allowlist, whether it's on, the permissions, and permissions waiting for players who haven't joined yet.
- The lists in use when you turn it on belong to the loaded world. The first time you load a world after that, BDS Manager asks whether to copy the current ones or start with empty ones. Changes from then on are only for that world. With an empty allowlist that is on, nobody can join until you add players.
- The **Players and Permissions** list then shows only the players of the loaded world: those on its allowlist, with a permission in it, or who joined it while BDS Manager ran it (noted since 3.4). The **Player** box still offers everyone BDS Manager knows.
- Switch worlds with BDS Manager. If you change `level-name` in `server.properties` yourself, the lists don't follow.
- If you turn it off, the lists in use stay for all worlds. Those of your other worlds are kept, and come back if you turn it on again.

**Allowlist** (`allowlist.json` in the server folder): the **Allowlist** column of the players list shows who is on it.
- **To add someone,** type their Xbox gamertag in the **Player** box (or pick a known player), choose a permission and click **Add Player**. The permission is **Member** for every new name until you choose another. While you type, the rest of a name BDS Manager knows is suggested in gray: press **Tab** to fill it in, or keep typing to ignore it. BDS fills in the XUID the first time the player joins, or BDS Manager does straight away if it has seen that player join.
- **Add to Allowlist** puts the selected players on the allowlist. If all of them are on it already, the button says **Remove from Allowlist** and takes them off it. A player taken off it stays in the players list, with **No** in the column, until you remove them with **Remove Player**. The right-click menu has the same.
- **Ignores player limit,** in the right-click menu, lets a player on the allowlist join even when the server is full. The column then says **Yes (ignores limit)**.

**Players** (permission levels are saved in `permissions.json` in the server folder):
- Permission levels:
  - **Operator** can use commands.
  - **Member** is a normal player.
  - **Visitor** can only look around.
  - Players not in `permissions.json` get `default-player-permission-level` from `server.properties`, shown as **Default (member)** for example.
- `permissions.json` only stores XUIDs. BDS Manager shows names for players it knows: those on the allowlist with an XUID, and anyone who joined while BDS Manager ran the server (it reads "Player connected" lines from the console).
- **Players who haven't joined yet** have no XUID, so their permission waits: choose it as for anyone else (type the gamertag if they aren't in the list) and it is shown as **Visitor (when they join)**, for example. BDS Manager saves it to `permissions.json` the first time they join the server it runs. If the server runs without BDS Manager, that happens once the server has added their XUID to `allowlist.json` and BDS Manager is open. **Set Default Permission** forgets a waiting permission.
- **To add or change someone**, pick a known player or type a gamertag or an XUID, choose a level and click **Modify**. Selecting a row fills these in. **Set Default Permission** gives the player the default level again.
- **Remove Player** (or the Delete key) removes the selected players completely: from this list, the allowlist and `permissions.json`, along with a permission waiting for them. They are marked **Will be removed** until you click **Apply Changes**. If a player is online, BDS Manager offers **Kick and Remove** instead: the Kick window opens with **Remove them from the players list** on, and the player is kicked and removed at once, without **Apply Changes** (other changes you marked stay marked). Turn that switch off to only kick them. **Cancel** in either window changes nothing. A removed player shows up again if they join later. With separate lists for each world, they are removed from the loaded world only.
- **Nothing is saved until you click Apply Changes.** Until then the list shows each change in orange, for example **Member → Operator**, and the orange **Discard Changes** button forgets them all. **Apply Changes** saves them together, with one backup and one reload of the server. If you go to another page, close the window or quit with changes you haven't applied, BDS Manager asks whether to apply or discard them, or to stay (**Cancel**). Minimizing the window keeps them waiting.
- **To change several players at once,** select them with Ctrl+click or Shift+click (Ctrl+A selects everyone). The **Player** box then says **Multiple Selected**, and **Modify**, **Set Default Permission**, **Add to Allowlist**, **Remove Player** and the right-click menu apply to all of them. Kicking is one player at a time.
- **Right-click a player** to set **Operator**, **Member** or **Visitor**, set the default permission, put them on the allowlist or take them off it, remove or kick them.
- **Kick…** (the button, or the right-click menu) removes an online player from the server, while BDS Manager runs it. One window asks for a reason, which the player sees (optional), and, while the allowlist is on, whether to take the player off it too; below that it says whether they can join again. **Kick** then does both at once, without **Apply Changes**: the allowlist is saved first (the previous one is backed up), the player is kicked, and the server reloads the allowlist. Their permission is kept, and they stay in the players list. It sends, for example, `kick "Steve" Breaking server rules` to the server console. A kicked player can join again unless the allowlist is on and they are no longer on it.
- **Export…** (at the bottom right) saves everyone with a permission or on the allowlist to one `.json` file: gamertag, XUID, permission, and whether they're on the allowlist. Permissions waiting for players who haven't joined yet are in it too. Changes you haven't applied are not.
- **Import…** reads such a file. It also reads `permissions.json` and `allowlist.json` from any server; select both to import them together. One window says which players are new, which differ and which aren't in the file:
  - **Merge** adds the players from the file and uses the file's permissions where they differ. Players who aren't in it keep theirs.
  - **Overwrite** makes the permissions and allowlist the same as in the file. Players who aren't in it get the default permission, are taken off the allowlist and stay in the list. With `permissions.json` alone the allowlist isn't touched, and the other way round.
  - If nothing differs and everyone here is in the file, there is just **Import**.
  - **Reset the imported permissions to the server default** gives the players from the file the default permission instead of the one in the file. Whether they're on the allowlist still comes from the file.
  - An import is **only for the loaded world**. If no world is loaded, BDS Manager asks you to load one first. If your worlds share one allowlist and set of permissions, applying the import turns on **Separate allowlist and permissions for each world**, and your other worlds keep the lists they had.
  - The changes are then shown in orange like any other; **Apply Changes** saves them, **Discard Changes** forgets them.

### New worlds

**New World…** opens a window that asks everything at once, so no questions pop up along the way. At the top it shows the instance the world is created in, with its colour and folder. Below is a list of three steps that are filled in already; **Edit** unfolds the settings of a step. The window opens with the **World** step unfolded; **Continue** goes on to the next step, **Back**, left of it, opens the step before, and after the last one shows all the steps folded in, with **Create World**:

<img src="screenshots/new-world.png" alt="BDS Manager: New World" width="520">

- **World:** its name and gameplay settings. The first time they start with what's in `server.properties` now, after that with the values of your last new world. They belong to the new world only.
- **Players:** the allowlist and the default permission. While the allowlist is on, you see who is on it and can add players with their permission; if nobody is on it, the step warns that nobody can join. If each world has [its own allowlist and permissions](#permissions-allowlist-players-and-kicking), you choose whether the new world starts with a copy of the current players or without them.
- **Load and start:** what happens with the world.
  - **Load it and start server:** if the server is running, it is restarted (the step then warns that this disconnects the players on it).
  - **Add the world to the list, start it later:** nothing changes for the server, also while it is running another world. The server creates the world's files the first time it starts with it. This is chosen at first while the server is running.

The server name, the player limit, the ports and the Windows Firewall rules belong to the instance, not to a world, so there is nothing about them here: change them with **Edit World…** or on the Network Settings page.

**Create World** then does all of it. The steps stay in the window under a progress bar, and each is ticked off when it is done. Creating or loading a world never asks about the Windows Firewall rules: those belong to the instance, and are checked when you start its server on the Server page.

| Step | Setting | `server.properties` key | Values |
| --- | --- | --- | --- |
| World | World name | `level-name` | a folder name not used yet in `worlds` |
| | Seed | `level-seed` | a number or text; blank means random |
| | Game mode | `gamemode` | survival, creative, adventure |
| | Force game mode | `force-gamemode` | on: always use the game mode above |
| | Difficulty | `difficulty` | peaceful, easy, normal, hard |
| | Cheats | `allow-cheats` | on: commands allowed (achievements off) |
| | Force texture packs | `texturepack-required` | on: players must use the world's texture packs to join (default off) |
| | View distance | `view-distance` | 5 or more chunks (default 32) |
| | Tick distance | `tick-distance` | 4–12 chunks around each player stay active (default 4) |
| Players | Allow list | `allow-list` | on: only players in `allowlist.json` can join |
| | Default Player Permission | `default-player-permission-level` | visitor, member (default), operator: for players without a permission of their own |

You can create as many worlds as you like, also while the server is running. `server.properties` holds the settings of one world at a time, so the new world's seed and settings wait in `Data\instances\<instance>\settings.json` until you load it.

**Load World** then writes them to `server.properties`, keeping a backup of the file first, lists what changed, and offers to start the server. Bedrock creates the world when the server starts. The allowlist switch, which all worlds share unless each has its own, is set at that moment too.

BDS Manager also creates the new world's folder with empty `world_behavior_packs.json` and `world_resource_packs.json` files (`[]`). So once the world is loaded you can already import and order add-ons for it on the Add-ons page, before the server first starts it. The server then creates the world in that folder and keeps the pack lists, loading the packs from the first start.

Your previous world isn't deleted: load it on the Worlds page to play it again, with its own gameplay settings. Names that are already in the world list are refused, so an existing world can't be picked up by mistake.

#### Editing the active world

**Edit World…** (on the Worlds page, between **Open World Folder** and **Delete World…**) opens the settings of the active world in a form, filled in from `server.properties`. It works whether the server is running or not.
- The world name can't be changed here; use **New World…** or **Load World** to play a different world.
- The seed is shown but can't be changed once the server has created the world, because its terrain is already generated. For a new world that hasn't been started yet, the seed can still be changed.
- The Gameplay settings belong to this world only. The Server and Network settings can be changed here too, and apply to all your worlds.

When you click **Save Changes**, the changed settings are written to `server.properties` straight away, keeping a backup of the file first. The ports stay in step with the Network Settings page and the firewall, as for a new world. If the server is running, it only reads the settings when it restarts. BDS Manager lists what changed and asks whether to restart the server now for the changes to take effect. For a server started outside BDS Manager, you're told to restart it yourself.

Closing the window keeps BDS Manager running in the notification area. Starting BDS Manager again brings its window back. Right-click its icon there to open the window, **Check for Server Updates**, **Check for BDS Manager Updates**, or start and stop the server. To quit, right-click the tray icon and choose **Exit**, or **Stop All and Exit** while a server runs.

### Advanced server configurations

**Advanced Server Configurations** on the Server page has the settings of `server.properties` that aren't in the New World window, Edit World or the Network Settings page: the idle timeout, the number of threads, movement and combat checks, content logs, script debugging and more. It is off at first: turn **Advanced Server Configurations on** at the top of the section to see them. Turning it off leaves the section open with only the switch, so the sections below it show again. While it is off, nothing is read or loaded for it. Once on, it works like the Game Rules page: each setting has its name, its key, what it does, its default and its value. A setting that differs from the default has an orange stripe.

<img src="screenshots/advanced-settings.png" alt="BDS Manager: Advanced Server Configurations" width="700">

- **All of them are listed, also those commented out** in the file. Changing one puts it in use; **Use Default** takes it back, and comments it out again if Minecraft's own file has it like that.
- **New settings need no update of BDS Manager.** One it doesn't know is listed under **Others**, with the comment Minecraft wrote in the file.
- **Search** and the drop-down beside it work as on the Game Rules page. The drop-down can also show those that are **commented out** or **waiting for a restart**.
- **Reset to Defaults…** lists the settings that were changed and asks before it sets them back.
- **The server reads these when it starts.** A change is saved at once. While the server runs, the setting is marked **RESTART NEEDED** and **Restart Server** appears. If you leave the page first, BDS Manager asks: **Apply and Restart Server**, **Discard Changes** (back to what the server is using now) or **Restart Later**.
- Before the first of a series of changes, the file is copied, so **Restore Settings…** can bring it back.

### Game rules

The **Game Rules** page shows the rules of the loaded world, such as Keep Inventory, Fire Spread or Random Tick Speed. Each has its name, the id used in commands, what it does, its default and its value now. A rule that differs from Minecraft's default has an orange stripe. While the server runs, the title says **Running:** with the instance and **World:** with the world.

- **Search** filters the list with every letter you type. It looks in the names, ids and descriptions; Esc clears it. The drop-down beside it shows one kind of rule, or only those **changed from the default**.
- **Switches** are for rules that are on or off. For rules with a number, type it and click **Apply**, or click one of the buttons with common values.
- **Reset to Defaults…** sets every rule that was changed back to Minecraft's default. It lists them and asks first.
- Changes are sent to the server as `gamerule` commands and apply at once. The page shows the new value when the server has confirmed it; if the server refuses, the page says why.
- The server must be running to change rules. While it is stopped, the page shows the rules saved in the world.
- A `gamerule` command typed on the **Console** page shows on this page too. Changes an operator makes in the game show when you open the page again or click **Refresh**.

BDS Manager never sets rules by itself: they belong to the world and are saved in it. Only the rules your version of the server has are listed. In newer versions, for example, **Player Waypoints** takes the place of **Locator Bar**, and **Invisible Armor** is new.

### Logs: player history and log files

The **Logs** page has two parts, chosen at the top.

**Player history** lists every visit to the server of the open instance, the newest first: the player, the world, when they joined and left, and how long they were on. Choose a player or a world to see only their visits; the line below adds them up.

- The **Permissions** page shows when each player was **last online** and their **total time**. Right-click a player there and choose **Player History** to see their visits.
- **Export…** saves the visits shown as a `.csv` file, which opens in Excel and other spreadsheets. **Clear History…** deletes the whole history of the instance after asking.
- **Keep a history of player logs for** sets how long visits are kept: 30 days, 90 days, 1 year (the default) or without a limit. Turn the switch off to stop adding visits. Both are set for each instance.
- The first time, the history is filled from the log files of the last 30 days. Those files are shared by all instances, so if you have several, only visits to a world that just one of them has are added.
- Only visits while BDS Manager runs the server are seen. The time is the time connected, also when a player is idle. If BDS Manager is cut off, by a power cut for example, the visits going on end at the last minute it noted.
- The history stays on this PC, in `Data\instances\<instance>`. Removing a player on the Permissions page doesn't delete their visits.

**Log files** shows the daily files: pick a day on the left to read it. The drop-down shows everything, only the lines of the server, only player events (players joining and leaving, and kicks), only the lines of BDS Manager, or only warnings and errors, and the wide search box beside it shows only the lines with that text. **Delete Selected Log**, at the right of the search box, deletes the file of the day that is selected, after asking. **Newest on top**, under the drop-down, and **Dark console**, under **Delete Selected Log**, change how the lines are shown. Double-click a day to open its file in the program Windows uses for `.log` files. **Refresh**, in the bottom right corner, reads the files again. The files are shared by all instances; the line "Server started" says which instance it was.

**Where the logs are:** `Data\logs\content` holds the logs of the instances and their worlds (the daily files and the archive), and `Data\logs\BDS-Manager logs` the log of BDS Manager itself.

**Archived logs:** when you delete an instance, its log lines can be moved to `Data\logs\content\archive\<instance>\<world>\<date>.log`. Lines from while no world was loaded are in the folder of the instance itself. Once there is an archive, a list above the files lets you read the files of a deleted instance, or of one of its worlds, in the same viewer. Archived files are kept until you purge them. Only lines that name the instance are moved: those from while it was the only one, or had another name, stay in the shared files, unless it is the only instance when you delete it. **Purge Archived Logs…**, at the top right of the Logs page, deletes the archived logs of all instances at once, after asking: they go to the Recycle Bin (if the drive has one), and the current log files and the player history are kept.

**BDS Manager's own log:** BDS Manager also keeps a log of itself in `Data\logs\BDS-Manager logs\<date>.log`, one file per day, kept as long as the other log files. It has a line for each start and stop of the program and for each process it runs: starting and stopping servers (by hand, automatically or after a crash), installing and updating BDS, updating BDS Manager, backups and restores, and working with worlds, instances and settings. It holds no instance or world names and no lines of the servers. **Open Log Folder**, at the top of the Logs page beside **Purge Archived Logs…**, opens `Data\logs`, with this folder and the logs of the instances. For example:

```
2026-12-17 08:00:00 | INFO    | Program started
2026-12-17 08:00:05 | INFO    | Process started: Update BDS
2026-12-17 08:02:30 | INFO    | Process completed: Update BDS
2026-12-17 08:02:31 | INFO    | Server started automatically
2026-12-17 08:05:00 | ERROR   | Unexpected shutdown detected: BDS Manager did not shut down normally (last entry 2026-12-17 08:02:31)
2026-12-17 08:05:00 | INFO    | Program restarted
2026-12-17 08:05:02 | WARNING | Previous process did not finish: World backup
2026-12-17 08:08:00 | INFO    | Program shut down normally
```

### Log files and server warnings

Everything shown in the activity and server console is also written to a log file in BDS Manager's data folder: `Data\logs\content\<date>.log`, for example `Data\logs\content\2026-12-13.log`. Each day starts a new file, and **Keep log files for** on the Logs page sets how long they are kept: 30 days (the default), 90 days, 1 year or without a limit. BDS Manager asks before a shorter time deletes any. Beside it you see the size of the file shown and of all log files together. The first lines of the console say where today's file is.

When the server prints a warning or an error (a `WARN` or `ERROR` line in its console), a **Server warnings and errors** window opens. It lists the time, the level and the message of each one; errors are shown in red, and hovering over a line shows the full console line. More warnings are added to the same window while it's open, so you don't get a window for each one.
- **Close** hides the window. It opens again, with the full list, if the server reports another warning.
- **Ignore Until Restart** hides the window and doesn't open it again until the server is next started. The warnings are still shown in the console and written to the log file.
- **Copy** copies the selected lines (or all of them) to the clipboard, and **Open Log Folder** opens `Data\logs\content` in File Explorer.

The list starts empty each time the server starts. The warning the server prints on every normal start ("Content logging to console is disabled") isn't shown in the window.

If the server starts with the allowlist on and nobody on it, it prints a warning of several lines. BDS Manager shows one message for that instead: **Add Players** opens the Permissions page, and **Turn Off and Restart Server** lets anyone join. The server's own lines stay in the console and the log file.

### Servers started outside BDS Manager

If `bedrock_server.exe` is already running from your server folder, BDS Manager offers to type `stop` into that server's console window. If that doesn't work (for example, the server runs as administrator or as a service), it asks before force-closing the server. You can also cancel and stop the server yourself.

### Add-ons

The **Add-ons** page imports resource packs and behavior packs into the loaded world and sets the order they load in. The page names that world, and says whether the server is running it now or loads it at the next start. A world you imported but didn't load isn't shown here until you load it.

**To import**, click **Browse…**, choose one or more `.mcaddon`, `.mcpack` or `.zip` files (hold Ctrl or Shift to choose several), and check what each contains (shown under the file name). Then click **Import** and confirm:

- Every pack in the file is found by its `manifest.json`. A `.mcaddon` usually holds a behavior pack in `data` and a resource pack in `resources`; `.mcpack` files inside a `.mcaddon` are opened too. The manifest's modules say which kind each pack is. If they don't, a pack in a `data` (or behavior) folder is a behavior pack, and anything else is a resource pack.
- Each pack is extracted to a folder named after the pack itself (its name as shown in the list): behavior packs to `behavior_packs\<pack name>` in the world folder, and resource packs to `resource_packs\<pack name>`. For example, `mobs.mcaddon` → `behavior_packs\Example Mobs 1.0.1 Add-on` and `resource_packs\Example Mobs 1.0.1 Add-on`. Colour codes and characters Windows doesn't allow are left out; a pack with no readable name uses the file name instead. If the name is taken by a different pack, `_2` is added. Packs imported by earlier versions keep their file-named folders until a newer version is imported, which moves them to the new name (the old folders go to the Recycle Bin).
- Each pack is added to the end of `world_behavior_packs.json` or `world_resource_packs.json` in the world folder, with its `pack_id` (the manifest's UUID) and `version`. Both files are created if they don't exist. Existing entries are kept as they are; a file that isn't valid JSON is never overwritten.
- If a resource pack has subpacks, you're asked which one to use, and it's written as `subpack`. To change it later, right-click the pack and choose **Change Subpack…** (see below), or import the pack again.
- The packs are then copied to the same `resource_packs` and `behavior_packs` folders in the server's folder (created if needed). A different pack already there with the same folder name, such as `vanilla`, is never replaced.
- A pack that's already in the world (same UUID) is handled by its version:
  - **The same version, or older:** it's skipped, and nothing is copied. If it's a resource pack with more than one subpack, you're asked whether to change its subpack (**Change Subpack** or **Keep Current**). If every pack in the file is skipped, a message says so.
  - **A newer version:** the world's copy is replaced. It keeps its folder, its place in the load order and its subpack (offered as the starting choice), and the old copy goes to the Recycle Bin. A disabled pack is enabled again.
  - The confirmation lists what happens to each pack: new, "updates the installed …" or "already installed: skipped".
- Several files are imported together: one confirmation lists every pack, and one progress window runs over all of them. A pack that is in more than one of the files is imported once, at its highest version.
- A progress window shows what's being extracted or copied, how much is done, and the current file. Removing packs shows one too. **Run in Background** hides the import's window: its progress is then shown at the top left of the main window, where running backups are shown, and clicking it brings the window back.
- The import window has a **Cancel** button. Each pack is first extracted and copied into hidden `.<pack name>.importing` folders, in the world folder and in the server's own pack folders. Cancelling deletes those folders, and any pack folder the import created, so the world, the server folder and the pack lists are left as they were. If a pack was already installed, the installed version stays. The packs are put in place only once everything has been copied. If you click Cancel just as that last step starts, the import finishes, and the activity log says so. With several files, the files imported before you cancel stay imported; only the file being imported is undone.

```json
[
	{
		"pack_id" : "aaaaaaaa-1111-4111-8111-000000000004",
		"subpack" : "SP1",
		"version" : [ 1, 1, 69 ]
	}
]
```

**Resource packs** and **Behavior packs** list the world's packs with their name (read from the pack's language file), version, subpack and folder. The top pack loads first. Select one and click **Move Up** or **Move Down** (or press Alt+↑ / Alt+↓) to change the order; the JSON file is rewritten in the new order straight away. **Remove…** (or Delete) takes the pack out of the list and moves its folders to the Recycle Bin, after asking. The server's copy is kept if another world also uses the pack. **Open Pack Folder** shows the selected pack's files in Explorer; it is gray if no pack is selected or its folder can't be found.

**To remove or disable several packs at once**, select them with Ctrl+click or Shift+click (Ctrl+A selects all), then click **Remove…** or **Disable**. Each list has its own selection; packs in the other list that are linked to the selected ones are offered too.

Add-ons often come as a behavior pack and a resource pack that need each other, linked by the `dependencies` in their `manifest.json` files. When you remove a pack that is linked to another pack in the world (in either direction), the confirmation lists the linked packs, and **Also remove the linked pack** (ticked by default) removes them in the same step. Untick it to remove only the pack you selected.

**To disable a pack without removing it**, untick it in the list, or select it and click **Disable**. Tick it (or click **Enable**) to turn it back on. A disabled pack shows "(disabled)" in grey and keeps its folders and its place in the load order; its line in the JSON file is commented out with `//`, so the server skips it but nothing is lost:

```json
[
	// {
	// 	"pack_id" : "aaaaaaaa-1111-4111-8111-000000000003",
	// 	"subpack" : "SP1",
	// 	"version" : [ 1, 0, 5 ]
	// }
	{
		"pack_id" : "aaaaaaaa-1111-4111-8111-000000000002",
		"version" : [ 1, 0, 6 ]
	}
]
```

Commas go only between enabled packs, so the file is always valid for the server. Linked packs are switched together: disabling (or enabling) a behavior pack also disables (or enables) the resource pack it's linked to, and the other way round, and a message lists what else changed.

**Right-click a pack** for a menu with the same actions as the buttons: **Move Up**, **Move Down**, **Disable** (or **Enable**), **Open Pack Folder** and **Remove…**. A pack that has more than one subpack also gets **Change Subpack…** at the top. Packs without subpacks, such as behavior packs, don't get it.
- **Change Subpack…** asks which subpack to use, starting from the current one, and writes it as `subpack` in the pack's line. The line keeps its place in the list, and a disabled pack stays disabled.
- If a linked pack (the other half of the add-on) has subpacks too, you're then asked about it as well. Each one can be changed or kept.
- The keyboard's menu key (or Shift+F10) opens the same menu.

The server loads packs when it starts. If it's running, changes take effect the next time it starts.

### About

The **About** page is an overview of the whole setup. It's filled in the background just after BDS Manager starts, so it's ready when you open it, and refreshed whenever you open the page (and every few seconds while it's open). Below **BDS Manager**, the sections are folded in at first: click a title bar to open or close one, and BDS Manager remembers it:

- **BDS Manager:** its version, where it's running from, its `Data` folder, whether a newer BDS Manager is available, whether server update checks are automatic, and whether it's running as administrator.
- **Bedrock Dedicated Server:** the server folder, the installed server version (and whether an update is available), whether the server is running and for how long, the server name, its ports, and the backups (how many, their total size, the newest, and whether automatic backups are on).
- **World and game:** the instance, which you can change here too, the loaded world and its folder size, seed, last played time, game mode, difficulty, cheats, max players, allowlist, operators, default permission and view distance.
- **Network:** the computer name, its private (local network) IP address, its public IP address, the addresses players connect to, whether the Windows Firewall is on, and its rules for the server. The firewall rules are read from Windows itself (no administrator rights needed): BDS Manager's own rules and any rule Windows has for `bedrock_server.exe`. The page says whether they allow the server port (TCP) and the UDP port range, or whether a rule blocks the server. If the public IP has changed since it was written to `server.properties`, the page says so.
- **This PC:** the Windows version, processor, memory, free disk space on the server's drive, and how long Windows has been running.

## Where the update information comes from

The download page at https://www.minecraft.net/en-us/download/server/bedrock loads its links from
`https://net-secondary.web.minecraft-services.net/api/v1.0/download/links`. BDS Manager reads the `serverBedrockWindows` entry from that endpoint. If the endpoint is unavailable, it looks for a direct link in the page itself.

