<p align="center"><img src="docs/icon-512.png" width="128" alt="Bridge icon"></p>

# Bridge

**English** · [Türkçe](README.tr.md)

Bridge connects your own Windows computers to each other: you see and use the other computer's screen, hear its sound,
play with your gamepad on it, send files and share copy-paste between them. At home it works over your own network;
away from home it works through Tailscale. It is a simple front end for well-known open-source tools
(Sunshine, Moonlight, Tailscale, ViGEmBus) and sets them up for you.

Bridge is the new name of **Kopru 3.5** and can connect to computers that still run Kopru (see [Kopru compatibility](#kopru-compatibility)).

<p>
  <img src="docs/main-en.png" width="360" alt="Main window">
  <img src="docs/settings-en.png" width="300" alt="Settings">
</p>
<p>
  <img src="docs/panel-en.png" width="420" alt="Panel during a stream">
  <img src="docs/stats-en.png" width="200" alt="Stream info">
  <img src="docs/notifications-en.png" width="300" alt="Notifications">
  <img src="docs/menus-en.png" width="360" alt="Menus">
</p>

## Features

- **Connect with one click** to your other computers, full screen or in a resizable window.
- **Picture profiles**: automatic (your screen's resolution, 60 FPS), high quality, high FPS (your monitor's full Hz),
  sharp 30 FPS, and a 1080p profile for weak internet. Over the internet the speed is measured first. If a stream
  breaks off it reconnects by itself at the same speed; only if that happens again within 10 minutes it goes slower for a
  while, and it returns to full speed once the line is fast again.
- **Sound** only on your side or on both computers. A virtual speaker (Steam Streaming Speakers or VB-CABLE) is used
  automatically when the other computer has one.
- **Gamepad**: an Xbox / PlayStation controller plugged into the computer you sit at works on the other one.
- **Mini panel during a stream** (Ctrl+Shift+X): window / full screen, mouse, statistics, send / receive files,
  picture quality, choose the other computer's screen, sound, Alt+Tab / Windows key behaviour, disconnect.
- **Files**: drag files or folders onto a computer card, or use the panel. They arrive in the other computer's
  Downloads folder (through Tailscale's own encrypted file sending).
- **Shared copy-paste**: copy text on one computer, paste it on the other.
- **Its own notifications** (bottom-right, never take the keyboard focus): disconnected / connection lost, a remote
  session on this computer ended, files received (Open / Show in folder), and a tiny "clipboard synced" pill. Nothing
  pops up over a stream: important ones wait until you leave the stream window. While a fullscreen app or a
  presentation runs, only important ones show. They follow Windows' "Show animations" setting and can be turned off
  in Settings.
- **Remembers how you stream:** window or full screen, and the window's size and place, whether you switched with
  Ctrl+Alt+Shift+X, the panel or Settings; the next connection opens the same way.
- **Your own shortcuts** for the stream, a password lock, a tray icon and "start with Windows".
- **English and Turkish**, chosen from Windows' language at first start, changeable in Settings.

## System requirements

- Windows 10 (version 1803 or newer) or Windows 11, 64-bit
- .NET Framework 4.7.2 or newer (already part of Windows 10 1803+ and Windows 11)
- The computer you connect **to** must stay awake and have a monitor connected (or a dummy plug).
- Memory used by Bridge itself (measured, see note): **about 45 MB idle, about 61 MB at most** while opening and
  closing every window and showing every notification over and over. During a stream the picture is handled by Moonlight on your side and by Sunshine on
  the other side; those use their own memory (Sunshine idles at roughly 35-65 MB).

> Note: Bridge's figures were measured in its built-in test mode with sample data; Kopru 3.5, which has the same code
> without the language files, used about 50 MB idle in daily use.

## Installation

1. Download `Bridge-<version>-Setup.exe` from the [Releases](../../releases) page and run it. It installs for your user only
   (no administrator rights) to `%LOCALAPPDATA%\Programs\Creaps\Bridge` and adds Start menu and desktop shortcuts
   (the Creaps Installer, in English or Turkish). If Kopru is running, the installer says so; close Kopru before you
   start Bridge.
2. Windows SmartScreen may say "Windows protected your PC", because the app isn't code-signed. Click **More info →
   Run anyway**.
3. Start Bridge, choose a password for this computer and press **Install and start**. Windows asks once for permission
   ("Do you want to allow…?"): say **Yes**. The parts below are then installed in the background.

### What Bridge installs (and where it comes from)

Bridge does not ship these programs. On first setup (or when you press **Settings → Repair**) it installs what is
missing, first with **winget** (Windows Package Manager), and if that fails from the project's official download:

| Part | What it does | Installed from |
|---|---|---|
| **Sunshine** | Streaming server: lets other computers connect to this one | winget `LizardByte.Sunshine`, else the latest GitHub release of LizardByte/Sunshine |
| **Moonlight** | The app that shows the other computer | winget `MoonlightGameStreamingProject.Moonlight`, else the latest GitHub release of moonlight-stream/moonlight-qt |
| **ViGEmBus** | Virtual gamepad driver, so your controller works on the other computer | winget `ViGEm.ViGEmBus`, else ViGEmBus 1.22.0 from GitHub |
| **Tailscale** *(optional)* | Access from outside home and file sending | Only when you press **Install** in the notice on the main page: winget `tailscale.tailscale`, else pkgs.tailscale.com |

Setup also sets Sunshine's user name and password (your Bridge password), turns off Sunshine's own tray icon, and adds
one firewall rule ("Kopru Pano") that lets **only your own Tailscale devices** (100.64.0.0/10) reach TCP port 47970,
which Bridge uses for copy-paste, file requests, screen choice and the speed test.

### Setting up two computers

1. Install Bridge on **both** computers and finish the first setup on each (each gets its own password).
2. On the computer you sit at, press **Add computer**. Computers on the same network show up in the list; pick one, type
   **that computer's** Bridge password and press **Add**. Pairing with Moonlight happens automatically.
   <br><img src="docs/add-en.png" width="300" alt="Add computer">
3. Press **Connect**. To connect the other way too, add this computer on the other one as well.
4. For access from outside home and for sending files: on both computers press **Install** in the Tailscale notice on Bridge's main page
   and sign in to Tailscale with the **same account**. The other computer then shows up with a 100.x.x.x address.
   File sending needs "Send Files" turned on in the Tailscale admin console.

Shortcuts during a stream (changeable in Settings → Change shortcuts):

| | |
|---|---|
| Ctrl+Shift+X | Mini panel |
| Ctrl+Alt+Shift+X | Full screen / window |
| Ctrl+Alt+Shift+Q | Disconnect |
| Ctrl+Alt+Shift+Z | Release / capture the mouse |

The Ctrl+Alt+Shift shortcuts are Moonlight's own; Bridge never handles them a second time, so each press does its
action exactly once. **Alt+Tab and the Windows key** go to the other computer in full screen and stay on this computer
in a window (Settings → "Alt+Tab and the Windows key go"; "always there" and "always here" are the other choices).
While the mouse is released they always stay on this computer.

## Bridge on a Mac

The Mac version connects **from the Mac to your Windows PC**: you see and use the PC in a window or full screen, with sound, gamepad,
files and shared copy-paste. It needs **Moonlight on the Mac** and **Bridge on the PC**. It can't be used the other way round: nobody can
connect *to* a Mac with it.

- Download `Bridge-<version>-Mac-arm64.dmg` (Apple Silicon: M1 and later) or `Bridge-<version>-Mac-x64.dmg` (Intel) from the release page,
  open it and drag Bridge to Applications. Needs macOS 14 or later.
- Bridge has no paid Apple certificate yet, so macOS stops it the first time: choose **Done**, then
  **System Settings → Privacy & Security → Open Anyway**. macOS may ask again after an update.
- On the PC, install Bridge and finish its setup (see [Installation](#installation)).
- On the Mac, get [Moonlight](https://github.com/moonlight-stream/moonlight-qt/releases/latest), drag it to Applications and open it once.
  Bridge says so when it is missing, but never installs anything itself.
- [Tailscale](https://tailscale.com/download/mac) is optional: from outside home, for sending files and for shared copy-paste, use it on both
  computers with the same account.
- Press **Add computer…**, pick the PC, type its Bridge password, then **Connect**. When macOS asks about devices on your local network,
  allow Bridge.
- Different from Windows: Moonlight's own shortcuts (⌃⌥⇧ + letter) can't be changed, only the mini panel's (⌃⇧X); ⌘Tab and the other system
  shortcuts go together; the place and size of the stream window aren't remembered.
- Settings and log: `~/Library/Application Support/Creaps/Bridge`; the password's salted hash is in your keychain. The Mac version is in
  `Mac/` (Avalonia, .NET 10); `Mac/package.sh` builds it on a Mac.

## Kopru compatibility

Bridge is Kopru 3.5 under a new name, with English/Turkish and an installer. Everything the two computers say to each
other is unchanged, so **Bridge can connect to a computer running Kopru 3.5 and the other way round**:
the Sunshine user `kopru`, the pairing method, Sunshine's ports and Bridge's own port 47970 are the same as in Kopru.

- **Only one of them per computer.** Both use the same Sunshine service, firewall rule and port. If Kopru is running,
  Bridge says so and waits until you close Kopru; it never closes Kopru itself. The installer warns as well.
- **Your settings come along.** On its first start Bridge copies Kopru's settings folder (`%LOCALAPPDATA%\Kopru`:
  password, computer list) to its own folder. The Kopru folder is left as it is.
- After you switch a computer to Bridge, remove Kopru yourself: delete its folder and, if you used "start with Windows"
  in Kopru, turn it off there first (Bridge uses its own startup entry and doesn't touch Kopru's).

## Where settings are kept

- Settings and log: `%LOCALAPPDATA%\Creaps\Bridge` (`config.json`, `bridge.log`). The password is stored only as a salted
  hash (PBKDF2-SHA256).
- "Start with Windows" adds the value `Creaps.Bridge` under `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`.
- Received files go to your Downloads folder.

**Updates:** an installed Bridge checks GitHub for a new version about once a day (Settings → "Check for updates
automatically", on by default; "Check for updates" checks right away). It only asks GitHub which version is the latest,
nothing else is sent. A new version shows as a notification with what's new and **Update / Later / Skip this
version**, never over a stream; "Update" lets the Creaps Installer download, verify and install it, then Bridge starts
again with your settings.

**Uninstalling** (Windows Settings → Apps → Bridge) closes Bridge, removes its startup entry and shortcuts, and deletes
the settings folder only if you tick "Also delete my settings and data". Sunshine, Moonlight, Tailscale, ViGEmBus and the firewall rule stay installed,
because Kopru or other apps may use them; remove them from Windows Settings → Apps (and the "Kopru Pano" rule from
Windows Defender Firewall) if you no longer need them.

## Network and privacy

Bridge sends nothing to any server of its own. Its small port (TCP 47970) listens only on the computer's Tailscale
address and accepts only Tailscale devices. Downloads come from winget, GitHub and Tailscale's official site, and only
during setup or repair. The update check asks GitHub's API for the latest release (with only a `User-Agent` and an
`Accept` header: no ID, no telemetry); you can turn it off in Settings.

## Building from source

Nothing extra is needed: Bridge is C# 5 for .NET Framework 4.8 and is compiled with the `csc.exe` that comes with Windows.

- **`Build.cmd`** (double-click): builds `App\Bridge.exe`. It works even while Bridge is running (the running exe
  is renamed to `Bridge.old.exe` and removed on the next start). Output goes to `build.log`.
- **`Package.cmd`**: builds without test code and makes `Dist\Bridge-<version>-Setup.exe` (and its `.sha256`) with the
  Creaps Installer's `creaps-pack.exe` (found at `..\CreapsInstaller\Dist\` or through the `CREAPS_PACK` variable).

- **Mac:** `Mac/package.sh` on a Mac with the .NET 10 SDK makes a `.dmg` and a `.zip` for Apple Silicon and Intel. How computers talk
  ([docs/PROTOCOL.md](docs/PROTOCOL.md)), speeds, settings and texts are the same files as on Windows.

Layout: `src\` code (`UpdateCheck.cs` is the shared Creaps update check), `Localization\Strings.en.txt` /
`Strings.tr.txt` texts (embedded in the exe), `Installer\manifest.json` the installer description, `docs\` screenshots.

## Third-party software

Bridge doesn't include or modify any of these; it downloads the official installers on request. Each has its own license:
[Sunshine](https://github.com/LizardByte/Sunshine) (GPL-3.0),
[Moonlight](https://github.com/moonlight-stream/moonlight-qt) (GPL-3.0),
[Tailscale](https://github.com/tailscale/tailscale) (BSD-3-Clause),
[ViGEmBus](https://github.com/nefarius/ViGEmBus) (BSD-3-Clause).

The Mac version contains the .NET runtime, Avalonia, SkiaSharp and HarfBuzzSharp (MIT license) and the font Inter (SIL Open Font License 1.1);
the texts are in [Mac/THIRD-PARTY.txt](Mac/THIRD-PARTY.txt) and [Mac/Inter-OFL.txt](Mac/Inter-OFL.txt) and in the app. It doesn't download
Moonlight or Tailscale, it only opens their official pages.

## License

© 2026 Onur AVCI (Creaps). All rights reserved; see [LICENSE](LICENSE). If you'd like to use any part of it, please
ask first by opening an issue.
