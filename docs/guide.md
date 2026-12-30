# BDS Manager guide

What each page does, and what is good to know. To install BDS Manager, see the [README](../README.md#installing). The servers, players and addresses in the pictures are made up.

- [Getting started](#getting-started)
- [Server](#server): [instances](#instances), [updates](#server-updates), [restarts](#restart-and-recovery), [Discord](#discord), [email](#email), [settings](#server-settings)
- [Console](#console)
- [Worlds](#worlds)
- [Game Rules](#game-rules)
- [Permissions](#permissions)
- [Add-ons](#add-ons)
- [Network Settings](#network-settings)
- [Web Management](#web-management)
- [Backups](#backups)
- [Server Metrics](#server-metrics)
- [Logs](#logs)
- [About, updates and language](#about-updates-and-language)
- [Good to know](#good-to-know)

## Getting started

When BDS Manager first starts, you choose a mode. You can change it later with the orange **BDS Mode** button.

- **Single-Instance Mode** runs one server and hides everything you only need for several.
- **Multi-Instance Mode** runs several servers side by side.

<img src="screenshots/mode.png" alt="Choosing the BDS Mode" width="500">

An *instance* is one Bedrock server with its own folder, worlds, settings, players, ports and backups. Click **New Instance** to create one. Every step is filled in already, so change only what you like and click **Create Instance**. BDS Manager then downloads the server, picks free ports, adds the firewall rules and creates the first world. Windows asks for permission once, for the firewall rules.

<img src="screenshots/new-instance.png" alt="The New Instance window" width="500">

New servers have the allowlist on. Add at least one player in the **Players** step, or turn the allowlist off, or nobody can join.

For friends to join over the internet, you also need to [forward the ports on your router](#on-your-router).

## Server

<img src="screenshots/server.png" alt="The Server page" width="800">

### Instances

**Instance Management** has a card for each instance with **Start**, **Stop** and **Restart**. Click a card, or use the **Select instance** list, to choose which instance the other pages show. This doesn't start or stop anything. **Server Actions**, at the top left of every page, starts and stops any of them.

**Manage Instances** is where you rename, duplicate, label and delete instances. Two buttons there help with servers you already have:

- **Import Instance…** adds a server that is already on this PC. Choose its `bedrock_server.exe`, then link it where it is or copy it into BDS Manager.
- **Refresh Instances** takes servers that no longer exist off the list and adds new ones from the `Instances` folder.

Deleting an instance shows every step first. You can also only take it off the list, which keeps its files.

If you move a server folder on the same drive, BDS Manager finds it again. Otherwise, choose **Locate…** in **Manage Instances**.

**Preview servers.** Players with Minecraft Preview (beta) need a Preview server. Choose **Preview** as the version when you create an instance. Preview and official servers are kept and updated separately.

### Server updates

**Bedrock Server Updater** looks for new server versions on minecraft.net. It asks before it installs one, unless you switch on **Install updates after no player activity for**. It then installs updates by itself once nobody has been online for that long.

An update stops the server safely, replaces only the files that changed, and keeps your worlds, settings, allowlist and permissions. If it fails, the old files are put back.

### Restart and recovery

- **Auto Start Instance on BDS Manager Launch** starts this server whenever BDS Manager opens.
- **Auto start configured instances after a crash…** starts a crashed server again, at most 3 times an hour.
- **Restart the server every day at** a set time. If players are online, it can warn them in the chat first, wait until they leave, or skip that day.
- **Start BDS Manager when you sign in to Windows** opens it in the notification area.
- **Run as a Windows service** keeps the servers running without BDS Manager being open. See below.

### Running as a Windows service

Normally the servers run for as long as BDS Manager is open. With **Run as a Windows service** on, they run from the moment Windows starts, also when nobody is signed in. Starting servers, restarts, backups, updates, Discord messages, emails and the Web Management UI all go on without the window.

BDS Manager's window and its icon in the notification area are then only for looking and controlling:

- **Closing them doesn't stop any server.** Use **Stop** in **Server Actions** for that. The X and **Close BDS Manager** leave the icon in the notification area. To take the icon away too, right-click it and choose **Close (the Service Keeps Running)**.
- **Restart Service**, next to the switch and in the menu of the icon, stops the servers safely, restarts the service and starts the servers again.
- **Updating BDS Manager** leaves the servers running. If the update contains a new version of the service itself, that is used after **Restart Service** or the next time Windows starts.
- **When Windows shuts down**, the servers are stopped safely first.
- **If you stop the service in Windows' list of services**, it stays stopped until you start it or Windows starts again. BDS Manager asks whether to start it, right away if it is open and otherwise when you open it.

While the service is on, the two Auto start switches are about the service, and say so:

- **Auto Start Instance when the Service Starts** starts this server every time the service starts.
- **Auto start configured instances after a crash, and when the service starts** starts a crashed server again, and the servers that were running when the service ended. One you stopped yourself stays off.

To turn the service on, open **Restart and Recovery Settings** on the Server page. Windows asks for permission once, and running servers are restarted. Turning it off goes back to how it was. Your settings, worlds and backups stay where they are.

The service has a Windows account of its own that can use BDS Manager's folders and little else. A few things to know:

- BDS Manager must be in a folder on a drive of this PC, not on the network. The same goes for the servers and the folder for backups.
- If you add a server or a backup folder outside BDS Manager's folder later, **Allow Folders…** appears next to the switch. Click it to let the service use that folder.
- Things that need an answer from you or permission from Windows, such as a new firewall rule, wait until you open BDS Manager.
- Other users of the PC can only read what is in BDS Manager's folder, not change it, because Windows starts the programs in it by itself. Users you gave access by name keep it. Turning the service off puts this back as it was.
- Turn the service off before you delete BDS Manager.

**Moving BDS Manager.** Stop the service in Windows' list of services and close BDS Manager, icon included. Move the whole folder, then open BDS Manager in its new place. Dragging a folder to another drive copies it, and the old one stays. BDS Manager then asks **Was BDS Manager moved here?** With **Use the Servers Here** it uses the servers in the new place from then on. If a world was used in the old folder after you copied it, that world is copied over first, and what it replaces is kept in `Data\replaced-servers`. It also offers to remove the service of the old folder. It never deletes the old folder: do that yourself once you have checked your worlds.

If the old folder is gone, BDS Manager notices that the service is missing and offers **Repair the Service**, which sets up the service, its access to the folders and the Windows Firewall rules for the new place. **Repair Service…**, next to the switch, does the same at any time, and asks about services of other folders. A window shows each step while this is done, and BDS Manager then opens again by itself. The same goes for turning the service on and off.



### Discord

BDS Manager can post to two Discord channels for each instance: a public one for players and a private one for admins. Each has its own list of messages to switch on or off.

1. In Discord, open **Edit Channel → Integrations → Webhooks → New Webhook**, then **Copy Webhook URL**.
2. In BDS Manager, open **Discord Webhook Integration** on the Server page, switch on **Enable Module** and click **Settings…**.
3. Click **Set Up Discord Integration…** for the channel, paste the URL and click **Save and Send Test Message**.

Treat the URL like a password: anyone who has it can post in the channel. BDS Manager keeps it encrypted. Player names are only posted if you switch that on.

### Email

BDS Manager can send an email when something happens, through your own mail server.

1. On the Server page, open **Email Notification Configuration** and switch on **Enable Email Notifications**.
2. Click **SMTP Setup**, fill in your mail server and click **Test Settings**. Turn off **Apply to all instances** to give an instance its own mail server.
3. Under **Deliver to**, type the addresses, separated by commas or Enter. Switch on **Also send to Web UI users** to include the Web Management accounts that have an email address. The **Subject prefix** starts every subject.
4. Click **Send Triggers** and switch on what you want to hear about. Everything is off at first.

The password is kept encrypted. Every email, and every error, is noted in `Data\logs\BDS-Manager logs`.

### Server settings

- **Advanced Server Configurations** has the less common settings of `server.properties`. They take effect when the server restarts.
- **Reset Server Configurations** can bring back an earlier copy of your settings (**Restore Settings…**) or the server's defaults (**Reset to Defaults…**).

## Console

<img src="screenshots/console.png" alt="The Console page" width="800">

Type a command at the bottom and click **Send**. Suggestions appear as you type, and **Up** brings back earlier commands. The button left of the box switches from commands to messages: **Say**, **Whisper**, **Tellraw** or **Title**, with a colour if you like.

**Banner…** chooses what the console shows when a world loads: the server's own banner, one with the world's name (in a frame or beside a cat), your own, or none. It is chosen for each instance, and changes only the console. The log files keep the original, as plain text without colours.

## Worlds

<img src="screenshots/worlds.png" alt="The Worlds page" width="800">

A server runs one world at a time. **Load World** switches to another, and each world keeps its own game settings. Right-click a world to start, copy, export or delete it.

- **New World…** creates one. You choose whether to load it now or later.
- **Import World…** takes a `.mcworld` or `.zip` file. **Import Local World…** takes a world straight from Minecraft on this PC.
- **Export World…** makes a `.mcworld` file that you can open in Minecraft.
- **Delete World…** makes a backup first, unless you turn that off.

When you import or export a world:

- **Players' items don't come along.** Put them in a normal chest first.
- **Marketplace packs don't work** on a dedicated server and are taken out of the imported copy.
- **Worlds from Minecraft Preview need a Preview server.** BDS Manager offers to create one.

The original world is never changed.

## Game Rules

<img src="screenshots/game-rules.png" alt="The Game Rules page" width="800">

Every game rule of the loaded world, with what it does and its default. Changes apply at once, and the server must be running. An orange stripe marks a rule that differs from the default.

## Permissions

<img src="screenshots/permissions.png" alt="The Permissions page" width="800">

- **Allowlist:** while it is on, only players on the list can join.
- **Permissions:** **Operator** can use commands, **Member** is a normal player, **Visitor** can only look around.

To add someone, type their Xbox gamertag, choose a permission and click **Add Player**. This also works before they first join. Changes are shown in orange until you click **Apply Changes**.

Right-click a player to kick them, or to see when they played. **Export…** and **Import…** move players between instances. **Separate allowlist and permissions for each world** gives every world its own lists.

## Add-ons

<img src="screenshots/addons.png" alt="The Add-ons page" width="800">

Import `.mcaddon`, `.mcpack` or `.zip` files into the loaded world. The pack at the top loads first; use **Move Up** and **Move Down** to change the order. Untick a pack to disable it without removing it. The server loads packs when it starts, so restart it after a change.

## Network Settings

<img src="screenshots/network-settings.png" alt="The Network Settings page" width="800">

Each instance has its own section with its ports and public IP address. BDS Manager picks free ports for new instances, keeps the public IP up to date, and warns if two servers use the same ports.

### Windows Firewall

BDS Manager adds two rules for each instance, one for TCP and one for UDP, and checks them before the server starts. Windows asks for permission when they change. If you use another firewall, BDS Manager lists what to allow there instead.

### On your router

For players outside your home network, forward the instance's TCP port and UDP ports to this PC. **Router configuration requirements** lists exactly what to enter. [portforward.com](https://portforward.com/) has guides for most routers.

> Anyone on the internet can reach a forwarded port. Forward only the ports listed, and only to this PC.

### Several network adapters

**Advanced Network Settings (Experimental)** can tie an instance to one network adapter and set static IP addresses. Most people don't need it.

## Web Management

<img src="screenshots/web-instances.png" alt="The Web Management UI in a browser" width="800">

Manage your servers from a browser on a phone or another PC.

| In the browser | Only in BDS Manager on the PC |
| --- | --- |
| Start, stop and restart servers | Create, import, rename and delete instances |
| Check for and install server updates | Create, edit, import, export, back up and restore worlds |
| See who is online, and who played today | Change the allowlist and permissions |
| See the worlds, and start or stop one | Change server, network and firewall settings |
| Watch and use the console | Set up Discord, themes and language |
| Change the restart and recovery settings | Manage web accounts and the HTTPS certificate |

<img src="screenshots/web-players.png" alt="Players in the browser" width="540"> <img src="screenshots/web-phone.png" alt="The Web Management UI on a phone" width="150">

### Turning it on

1. Install Microsoft's [ASP.NET Core Runtime 10](https://dotnet.microsoft.com/download/dotnet/10.0) (the Windows x64 installer).
2. On the **Web Management** page, turn on **Web Management UI**. Choose an account name, a password of at least 10 characters and a port (8080 unless you change it). Windows asks for permission to add a firewall rule. **Open**, beside the port, opens the page in your browser.
3. Open the address it shows in a browser and sign in.

The browser warns about the certificate the first time, because BDS Manager made it itself. Continue to the page, or set up a trusted certificate as below. BDS Manager must be running for the web pages to work.

**Web UI User Accounts** adds, renames and deletes accounts, resets passwords and removes lockouts after failed sign-ins.

<img src="screenshots/web-management.png" alt="The Web Management page" width="800">

### A trusted certificate

With a domain of your own, BDS Manager can get a free certificate from Let's Encrypt, so browsers no longer warn. You need a free Cloudflare account that manages the domain's DNS. Turn on the switch under **HTTPS Certificate** and follow the steps. The certificate renews by itself, and no port is opened to the internet.

The name points at this PC's address in your own network. If a device can't find it, your router, firewall or a DNS filter such as Pi-hole may be blocking it ("DNS rebinding protection"). Allow your domain there, or add the name there as a local DNS record. The last step of the setup tells you whether the record is missing or your network is blocking it.

## Backups

<img src="screenshots/backups.png" alt="The Backups page" width="800">

**Backup now** saves the loaded world and the server's settings files. It works while people are playing if BDS Manager started the server.

**Scheduled backups** follow a *strategy*, which says how often to back up and how many backups to keep. Choose one for each instance under **World Backup Strategies**.

> Check the strategy of a new instance: **Default (No backup)** is chosen to begin with, and makes no backups. **Normal** backs up every 15 minutes and keeps 24.

**Full and incremental.** The first backup of a world is full. Later ones store only what changed, and need that full backup to be restored. If you delete a full backup, the ones built on it are deleted too.

**Restore World…** checks the backup before it touches your world, and first saves the world as it is now, so you can undo a restore.

**Export…** and **Import…** move backups to another PC.

## Server Metrics

<img src="screenshots/metrics.png" alt="The Server Metrics page" width="800">

Processor, memory, players and storage for each server, with graphs of the last 10 minutes. It is off at first. Resume or pause each card to choose what is measured.

## Logs

<img src="screenshots/logs.png" alt="The Logs page" width="800">

- **Player history:** who played, when and for how long. Export it to open it in Excel.
- **Log files:** the console and BDS Manager's own messages, one file per day. They are kept for 30 days unless you change it.

## About, updates and language

<img src="screenshots/about.png" alt="The About page" width="800">

**About** sums up BDS Manager, the server, the world, the network and this PC.

BDS Manager looks for its own updates on GitHub every hour, downloads a new version in the background and shows a notice at the top. Click the notice to install it. BDS Manager looks once more then, so you always get the newest version, even if an older one was found first. It installs an update only after you confirm, unless you switch on **Install BDS Manager updates after no player activity for**. It then updates itself once nobody has been online on any server for that long (120 minutes unless you change it). Either way, it stops the running servers safely and starts the same ones again afterwards. You can turn the checks off here. **Email notification for BDS Manager Updates** sends an email when there is an update, once email notifications are set up on the Server page.

**Language:** click the globe at the top right. The texts are in `Data\languages`, where you can change them. To add a language, copy `english.json` and translate it. The translations weren't made by native speakers, so corrections are welcome.

## Good to know

- **Closing the window** keeps BDS Manager and your servers running in the notification area. To stop everything, click **Stop Servers and Quit**. With the [Windows service](#running-as-a-windows-service) on, the servers go on running either way.
- **Players are never disconnected without a question** when you stop a server yourself. BDS Manager names who is online first.
- **Servers started outside BDS Manager** can be stopped, but it can't see their players or back them up while they run.
- **Starting it from a script:** `BDS-Manager.exe --minimized` opens it in the notification area. Add `--start-server` to start the server too.

### Where things are kept

Everything is next to `BDS-Manager.exe`, so you can move or copy the whole folder. If BDS Manager can't write there, it uses `%LOCALAPPDATA%\BDS Manager` instead of `Data`.

| Folder | What is in it |
| --- | --- |
| `Instances` | The servers and their worlds |
| `Data` | BDS Manager's settings |
| `Data\world_backups` | World backups, unless you chose another folder |
| `Data\instances` | The settings, player history and earlier settings files of each instance |
| `Data\downloads` | Downloaded server versions |
| `Data\updates` | The three newest versions of BDS Manager it has downloaded, and `update.log`, which tells how its last updates went |
| `Data\logs` | Log files |
| `Data\service` | The Windows service and its log, if you use it |

### Where the update information comes from

Server versions come from the links behind the [Bedrock server download page](https://www.minecraft.net/en-us/download/server/bedrock), at `https://net-secondary.web.minecraft-services.net/api/v1.0/download/links`. BDS Manager's own versions come from its [GitHub releases](https://github.com/Crazy-Clown/BDS-Manager/releases).
