<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="addy-os/assets/addy-logo-dark.png">
    <source media="(prefers-color-scheme: light)" srcset="addy-os/assets/addy-logo.png">
    <img alt="AddyOS" src="addy-os/assets/addy-logo-dark.png" height="72">
  </picture>
</p>

<h3 align="center">macOS-grade desktop shell for Windows 11 — featuring <strong>Addy</strong>, powered by Gemini Live</h3>

<p align="center">
  Builds directly with the Windows C# compiler (<code>.NET Framework 4.x</code>, zero SDKs required).<br/>
  <strong>Upstream Attribution:</strong> Open-source fork built on <a href="https://github.com/gadgetcue/MacDock">MacDock</a> by <a href="https://github.com/gadgetcue">@gadgetcue</a>, with optional icon lookup via <a href="https://macosicons.com">macOSicons</a>.
</p>

---

## ✨ What's New in AddyOS v1.2.3

- **Zero False Wake Triggers (`AddyWake.cs`)**: Adds a `DictationGrammar` rejection sink alongside the wake grammar so ambient noise and room speech are absorbed instead of force-matched; raises default confidence gate to `0.88` with a **Wake sensitivity** picker (`Strict (0.88)` / `Balanced (0.82)` / `Sensitive (0.75)`) in **Settings > Addy**; trims default greetings to `Hey, Hello, Okay, Wake up`; adds a `2.5s` post-close debounce; and logs exact `OpenAddy(source=...)` triggers in `dock.log`.
- **Direct Spotify Song & Playlist Autoplay + UIAutomation Verification (`AddyTools.cs`)**: Resolves exact `spotify:track:<id>`, `spotify:playlist:<id>`, and `spotify:album:<id>` URIs, focuses Desktop Spotify, invokes the content-area `Play` button via `System.Windows.Automation`, falls back cleanly if still paused, and verifies the live `"Artist - Track"` playing title.

## ✨ Earlier in v1.2.2

- **Sub-500ms `gemini-4-live` Priority & `thinkingLevel: MINIMAL`**: Prioritizes benchmark-verified `gemini-4-live` (`425–463 ms` Conv TTFA, **`399 ms` Tool TTFA** with `thinkingLevel: "MINIMAL"`), followed by `gemini-3.8-live` and `gemini-2.5-flash-native-audio-preview-09-2025`, demoting the slow `22s`-timeout models and automatically bypassing stale cached `@addy-last-good-model` entries.

## ✨ Earlier in v1.2.1

- **Sub-5s Conversational Turn Latency**: Disables Gemini 2.5 thinking overhead (`thinkingBudget: 0`), disables heavy turn-by-turn `googleSearch` grounding by default (moved to fast explicit `web_search` tool + toggleable in **Settings > Addy**), compacts `systemInstruction` + tool schemas, lowers `silenceDurationMs` to `300ms`, tightens `140ms` Echo Guard, fixes `WaveOutStream` return/slot tracking, and logs per-turn TTFA (`[TURN]`) telemetry in `dock.log` and Diagnostics.
- **Unfrozen Live Transcription Captions**: Turn-scoped transcript reset on turn boundaries and interruptions with word-boundary `TailCaption` scrolling — consecutive turns update live cleanly while complete turns go to the `≡` History drawer.
- **Direct Autoplay `play_media` & Upgraded Desktop Control**: Resolves top YouTube `watch?v=<id>&autoplay=1` videos directly and supports Spotify track URI resolution + foreground play triggering; removes confirmation blocks on `close_application` (supporting `"this app"`/`"current window"` + `EnumTopWindows` UWP/desktop matching) and adds `switch_app`, `tab_and_app_control`, `type_text`, `open_system_utility`, and `web_search`.
- **Clean Borderless `AddyOS Settings` Window**: Removes duplicate Windows `— □ ×` chrome via `FormBorderStyle.None` + `DWMWA_WINDOW_CORNER_PREFERENCE` rounded corners, 5px `WM_NCHITTEST` resize edges, draggable header + double-click maximize, leaving only macOS Traffic Lights.

## ✨ Earlier in v1.2.0

- **Ultra-Low Latency Wake (`<400ms` cached connect)**: Remembers your last working Gemini Live model (`@addy-last-good-model`), puts quota-exhausted models on a 30-minute cooldown, caches `/v1beta/models` discovery for 24 hours, tunes `automaticActivityDetection` (`END_SENSITIVITY_HIGH`, `400ms` silence) + `40ms` PCM mic capture + crisp `160ms` Echo Guard, and fixes `RebuildItems` UI stalls & 60fps pacing.
- **"Yes Boss" Time-Aware Persona & Wake Greeting**: Local clock-aware greeting right on wake (*Morning / Afternoon / Evening / Late Night*), ultra-concise 1–2 sentence action-first responses, and proactive memory capture.
- **Compact Siri-Style Pill & Instant Close**: Keeps `AddyPanel` sleek and compact by default with an animated orb, live 16-bar waveform, 1–2 line rolling live caption, toggleable **History** icon button, crisp **`×` Close** button, **`Esc`** dismiss, and **`dismiss_assistant`** voice close (`"close"`, `"bye"`, `"stop"`, `"go to sleep"`).
- **Fuzzy App Launcher & Spotify / YouTube / Media Control**: Cached fuzzy launcher (`open_application` handling imperfect transcriptions via token + Levenshtein matching across Start Menu `.lnk`, Store/UWP, and Dock apps), plus `play_media` (Spotify desktop/web & YouTube) and `media_control` (`play`/`pause`/`next`/`previous`/`stop`).
- **Upgrade-Safe Persistent Brain (`%UserProfile%\Documents\AddyOS\Brain\`)**: Atomic `brain.json` + synced `MEMORY.md`/`USER.md`/`PERSONA.md` (`remember_fact`, `recall_memories`, `forget_fact`), real multi-day scheduled `reminders.json` (`set_reminder`, `list_reminders`, `delete_reminder`) with 15s background notification + chime alerts, daily `.bak` rotation, and `.zip` Export/Import in **Settings > Addy**.
- **Multi-Greeting Local Wake Word**: Trigger Addy hands-free using **`Hey Addy`**, **`Hi Addy`**, **`Hello Addy`**, **`OK Addy`**, **`Okay Addy`**, **`Yo Addy`**, **`Wake up Addy`**, **`Listen Addy`**, or your own comma-separated greetings in **Settings > Addy** (`System.Speech.Recognition`, zero idle API cost).
- **Apple Liquid Glass Overhaul**: Frosted translucent Dynamic Island, Top Menu Bar, and Dock with `GlassRim` specular borders, crisp zero-clip telemetry readouts, and an animated **Live Voice Waveform** in the Dynamic Island and Addy panel.
- **macOS Traffic Light Window Buttons**: Native Red / Yellow / Green controls in AddyOS Settings plus a toggleable non-DLL-injection Win32 overlay (`SetWinEventHook` + `DwmGetWindowAttribute`) in **Settings > Appearance**.
- **`Alt+Tab` macOS App Switcher**: Frosted Liquid Glass window switcher with squircle icons, **`Q`** to close apps, and **`H`** to minimize.
- **Zero-Account macOS Icon Engine**: Fetches macOS squircle icons from public CDNs or wraps native `256px` Windows app icons in frosted macOS squircles automatically—zero account or API key required (`macosicons.com` supported as an optional override in **Settings > Icons**).
- **One-Click Diagnostics**: Inspect live model availability, mic status, wake greetings, and recent `dock.log` entries straight from **Settings > Addy**.

---

See the [changelog](CHANGELOG.md) for the upstream v3.4.0 desktop shell features.

![MacDock desktop: menu bar, Dynamic Island, widgets and Dock](docs/v3.4/mockups/desktop.jpg)

![Dock magnification](docs/v3.4/mockups/clip-magnify.gif)

All pictures and clips are real captures of v3.4 on Windows 11, shown in a MacBook mockup.

## What's new in 3.4
- **Island timer**: a ruler to set the time, a running view and a compact dial in the pill. One timer and stopwatch shared with the desktop widgets; alert tones are off by default.
- **Hover and press animation** on desktop widgets and the Dynamic Island.
- **Launchpad**: All Apps and Hidden categories, and single apps can be hidden.
- **Now Playing**: choose your music app; Play with nothing playing opens it.
- **StandBy and screensaver**: a Wallpaper style, with a home-to-lock transition.
- **Wallpapers**: time-of-day sets, aerial clips, your own download location and an optional Memory saver.
- **File Share** is faster, with list, grid and stack views and a choice of save folder.
- Fixes for uninstall prompts, Island swipes and more: see the [changelog](CHANGELOG.md).

![Hover and press animation on widgets](docs/v3.4/mockups/clip-press.gif)

## Feature tour

### Dock
Magnification, running indicators, drag to reorder, drop files on apps, folders as Fan, Grid or List, minimized-window thumbnails, position lock and a working Recycle Bin.

![Magnified Dock](docs/v3.4/mockups/dock-magnify.jpg)

### Genie minimize and maximize
Windows are drawn into their Dock thumbnail and flow back out.

![Genie minimize and restore](docs/v3.4/mockups/clip-genie.gif)

![Maximize animation](docs/v3.4/mockups/clip-maximize.gif)

### Mission Control, window previews and Stage Manager
Mission Control lays out the open windows. Hovering or clicking a Dock icon can preview its windows. Stage Manager keeps the front app centred with recent apps on the left.

![Mission Control](docs/v3.4/mockups/clip-mission.gif)

![Mission Control, still](docs/v3.4/mockups/mission-control.jpg)

<img src="docs/v3.4/mockups/settings-windows-stage.jpg" width="49%" alt="Stage Manager settings"> <img src="docs/v3.4/mockups/settings-windows-previews.jpg" width="49%" alt="Window preview settings">

### Launchpad and Spotlight
Categories, folders, renaming, hiding and uninstall, in three styles (Settings > Launchpad > Launchpad style): **Applications panel** (default), **Classic** and **Full screen**. Spotlight (Win+Space by default) searches from the keyboard.

**Applications panel**

![Launchpad](docs/v3.4/mockups/launchpad.jpg)

![Launchpad opening and closing](docs/v3.4/mockups/clip-launchpad.gif)

<img src="docs/v3.4/mockups/settings-launchpad.jpg" width="49%" alt="Launchpad settings">

### Dynamic Island
A pill at the top for media, notifications, power events, timers, clipboard history and files, with a sliding tab bar and Smart Stack cards.

![Island expanding into Now Playing and lyrics](docs/v3.4/mockups/clip-island.gif)

![Island with music player and calendar](docs/v3.4/mockups/island.jpg)

![Island clipboard tab](docs/v3.4/mockups/island-clipboard.jpg)

#### Music player (Now Playing)
Cover art, scrubber, favourite, volume, output picker, and optional lyrics from LRCLIB.

![Now Playing in the Island](docs/v3.4/mockups/island-nowplaying.jpg)

![Media card in Control Center](docs/v3.4/mockups/control-center-media.jpg)

#### Addy Assistant (Gemini Live)
Type, or speak to **Addy** for local Windows commands and conversational voice powered by **Gemini Live** (replacing the upstream local GGUF model). API keys are encrypted per-user with Windows DPAPI in `%APPDATA%\AddyOS\secrets.dat`.

![Assistant answering a sum](docs/v3.4/mockups/island-siri.jpg)

### Notification banners and phone notifications
Windows notifications appear as macOS-style banners. Android (KDE Connect, or Bluetooth for calls and SMS) and iPhone (Bluetooth) notifications can show in the Island.

![A demo notification banner](docs/v3.4/mockups/notification-banner.jpg)

<img src="docs/v3.4/mockups/settings-phone.jpg" width="49%" alt="Phone notification settings">

### Control Center
Wi-Fi, Bluetooth, File Share, Focus, Night Light, mirroring, screen recording, media, display and sound.

![Control Center](docs/v3.4/mockups/control-center.jpg)

![Opening Control Center and Edit Controls](docs/v3.4/mockups/clip-control-center.gif)

#### Edit Controls (customisation)
Add, remove, resize and rearrange tiles: pick from the gallery, drag them into place, or drag a corner to resize.

![Edit Controls window](docs/v3.4/mockups/control-center-edit.jpg)

### Menu bar
Per-app menus, readouts, draggable status items, and panels for weather, world clock, calendar, sound, battery, Wi-Fi and Bluetooth.

<img src="docs/v3.4/mockups/menu-weather.jpg" width="32%" alt="Weather"> <img src="docs/v3.4/mockups/menu-worldclock.jpg" width="32%" alt="World Clock"> <img src="docs/v3.4/mockups/menu-calendar.jpg" width="32%" alt="Calendar">

<img src="docs/v3.4/mockups/menu-sound.jpg" width="32%" alt="Sound"> <img src="docs/v3.4/mockups/menu-wifi.jpg" width="32%" alt="Wi-Fi"> <img src="docs/v3.4/mockups/menu-bluetooth.jpg" width="32%" alt="Bluetooth">

<img src="docs/v3.4/mockups/menu-battery.jpg" width="32%" alt="Battery">

### Desktop widgets
Over 40 kinds in three sizes. Online widgets are off until you turn them on.

#### Customising widgets
Open the **Edit Widgets** gallery to add a widget in a chosen size, drag to move and snap, right-click to resize or remove, and drop one widget onto another to stack them.

![Edit Widgets gallery](docs/v3.4/mockups/widget-gallery.jpg)

![Widget edit mode](docs/v3.4/mockups/widget-edit.jpg)

#### Calendar widget
Click it to expand the month with your events and holidays.

![Expanded Calendar widget](docs/v3.4/mockups/widget-calendar-expanded.jpg)

### Apps
#### Activity Monitor (task manager)
CPU, memory, disk, network and GPU by process.

![Activity Monitor](docs/v3.4/mockups/app-activity-monitor.jpg)

#### Calendar
Day, week, month and year views.

![Calendar app](docs/v3.4/mockups/app-calendar.jpg)

#### Notes and Reminders
Notes with formatting, folders and sharing; Reminders with lists and dates.

<img src="docs/v3.4/mockups/app-notes.jpg" width="49%" alt="Notes"> <img src="docs/v3.4/mockups/app-reminders.jpg" width="49%" alt="Reminders">

#### Calculator, Quick Look and PC Manager
<img src="docs/v3.4/mockups/app-calculator.jpg" width="30%" alt="Calculator">

![Quick Look](docs/v3.4/mockups/app-quick-look.jpg)

![PC Manager](docs/v3.4/mockups/app-pc-manager.jpg)

#### Everything included
Activity Monitor, Quick Look, Notes, Calculator, Reminders, Calendar, PC Manager, Control Center editor, Settings, Launchpad, Stage Manager, StandBy screensaver, dictation, emoji, avatar and GIF picker, screenshots and screen recording, phone notifications, AI app shortcuts (opens an installed assistant or its web page), File Share (any browser on the same Wi-Fi), LocalSend, and image and PDF tools (Reduce File Size, Convert File).

### Screenshots and screen recording
Select an area, window or preset size; the picture appears as a floating thumbnail. The recording toolbar captures a display, window or area.

![Selecting and capturing an area](docs/v3.4/mockups/clip-screenshot.gif)

![Selection tool](docs/v3.4/mockups/screenshot-select.jpg)

![Screenshot pop-up](docs/v3.4/mockups/screenshot-popup.jpg)

![Recording toolbar](docs/v3.4/mockups/record-toolbar.jpg)

### Dictation and emoji
Voice typing recognised on your PC (Settings > Dictation), and an emoji picker with GIFs and emoji suggestions.

![Dictation bubble](docs/v3.4/mockups/dictation.jpg)

<img src="docs/v3.4/mockups/emoji.jpg" width="360" alt="Emoji picker">

### Wallpaper
Time-of-day sets, aerial videos, real photo categories and an online gallery. Downloads happen only when you ask.

![Wallpaper settings with Featured photos](docs/v3.4/mockups/settings-wallpaper-featured.jpg)

### StandBy screensaver
Two widgets side by side, full-screen clock faces, calendar, now playing, weather and photos.

![StandBy: music and calendar](docs/v3.4/mockups/standby-music-calendar.jpg)

![StandBy: date and calendar](docs/v3.4/mockups/standby-clock-calendar.jpg)

![StandBy: now playing](docs/v3.4/mockups/standby-now-playing.jpg)

## Settings
The sidebar has these pages. Open a group to see them.

Further sub-pages without a picture here: Quick Look; Dynamic Island Widgets, Alerts, Pop-ups, Gestures, Internet and Advanced; Menu Bar Clock and Account, System Status, Tools, Apps, System Readouts, Item Order and Tray Icons; Dictation Speech Engine and Advanced; Widgets Region and Internet Data; Screensaver Photos and Video; Wallpaper Aerial Videos, Credits, Auto Change and Download Location; Wi-Fi Networks, Bluetooth Devices, Hotspot, VPN and IP, Sound Devices, App Notifications, App Permissions, Start with Windows and Installed Apps.

<details>
<summary><b>MacDock</b>: General, Appearance, Icons, Profile, Advanced, About MacDock</summary>

**General**

<img src="docs/v3.4/mockups/settings-general.jpg" width="560" alt="General settings">

**Appearance**

<img src="docs/v3.4/mockups/settings-appearance.jpg" width="560" alt="Appearance settings">

**Icons**

<img src="docs/v3.4/mockups/settings-icons.jpg" width="560" alt="Icons settings">

**Profile**

<img src="docs/v3.4/mockups/settings-profile.jpg" width="560" alt="Profile settings">

**Advanced**

<img src="docs/v3.4/mockups/settings-advanced.jpg" width="560" alt="Advanced settings">

**About MacDock**

<img src="docs/v3.4/mockups/settings-about.jpg" width="560" alt="About MacDock settings">

</details>

<details>
<summary><b>Desktop & Dock</b>: Dock, Windows & Previews, MacDock Apps, Stage Manager, Minimizing, Window Previews, Launchpad, Widgets, Choose Widgets</summary>

**Dock**

<img src="docs/v3.4/mockups/settings-dock.jpg" width="560" alt="Dock settings">

**Windows & Previews**

<img src="docs/v3.4/mockups/settings-windows.jpg" width="560" alt="Windows & Previews settings">

**MacDock Apps**

<img src="docs/v3.4/mockups/settings-windows-apps.jpg" width="560" alt="MacDock Apps settings">

**Stage Manager**

<img src="docs/v3.4/mockups/settings-windows-stage.jpg" width="560" alt="Stage Manager settings">

**Minimizing**

<img src="docs/v3.4/mockups/settings-windows-minimize.jpg" width="560" alt="Minimizing settings">

**Window Previews**

<img src="docs/v3.4/mockups/settings-windows-previews.jpg" width="560" alt="Window Previews settings">

**Launchpad**

<img src="docs/v3.4/mockups/settings-launchpad.jpg" width="560" alt="Launchpad settings">

**Widgets**

<img src="docs/v3.4/mockups/settings-widgets.jpg" width="560" alt="Widgets settings">

**Choose Widgets**

<img src="docs/v3.4/mockups/settings-widgets-gallery.jpg" width="560" alt="Choose Widgets settings">

</details>

<details>
<summary><b>Wallpaper & Screensaver</b>: Wallpaper, Online Gallery, Screensaver, StandBy</summary>

**Wallpaper**

<img src="docs/v3.4/mockups/settings-wallpaper.jpg" width="560" alt="Wallpaper settings">

**Online Gallery**

<img src="docs/v3.4/mockups/settings-wallpaper-online.jpg" width="560" alt="Online Gallery settings">

**Screensaver**

<img src="docs/v3.4/mockups/settings-screensaver.jpg" width="560" alt="Screensaver settings">

**StandBy**

<img src="docs/v3.4/mockups/settings-screensaver-standby.jpg" width="560" alt="StandBy settings">

</details>

<details>
<summary><b>Menu Bar & Island</b>: Menu Bar, Controls, Control Center, Dynamic Island, Now Playing, Addy, Phone notifications</summary>

**Menu Bar**

<img src="docs/v3.4/mockups/settings-menubar.jpg" width="560" alt="Menu Bar settings">

**Controls**

<img src="docs/v3.4/mockups/settings-menubar-controls.jpg" width="560" alt="Controls settings">

**Control Center**

<img src="docs/v3.4/mockups/settings-controlcenter.jpg" width="560" alt="Control Center settings">

**Dynamic Island**

<img src="docs/v3.4/mockups/settings-island.jpg" width="560" alt="Dynamic Island settings">

**Now Playing**

<img src="docs/v3.4/mockups/settings-island-nowplaying.jpg" width="560" alt="Now Playing settings">

**Addy**

<img src="docs/v3.4/mockups/settings-island-siri.jpg" width="560" alt="Addy settings">

**Phone notifications**

<img src="docs/v3.4/mockups/settings-phone.jpg" width="560" alt="Phone notifications settings">

</details>

<details>
<summary><b>Tools</b>: Screenshots & Recording, Screen Recording, Dictation, Shortcuts & Gestures, Touchpad Gestures</summary>

**Screenshots & Recording**

<img src="docs/v3.4/mockups/settings-capture.jpg" width="560" alt="Screenshots & Recording settings">

**Screen Recording**

<img src="docs/v3.4/mockups/settings-capture-recording.jpg" width="560" alt="Screen Recording settings">

**Dictation**

<img src="docs/v3.4/mockups/settings-dictation.jpg" width="560" alt="Dictation settings">

**Shortcuts & Gestures**

<img src="docs/v3.4/mockups/settings-shortcuts.jpg" width="560" alt="Shortcuts & Gestures settings">

**Touchpad Gestures**

<img src="docs/v3.4/mockups/settings-touchpad.jpg" width="560" alt="Touchpad Gestures settings">

</details>

<details>
<summary><b>Windows System pages</b>: Network & Bluetooth, Devices, Notifications & Focus, Display & Sound, Personalization, Accessibility, Privacy & Security, Power & Battery, Storage & System, Keyboard, Mouse & Touchpad, Apps, Accounts, Time & Language, Windows Update, File Explorer, About This PC</summary>

**Network & Bluetooth**

<img src="docs/v3.4/mockups/settings-sys-network.jpg" width="560" alt="Network & Bluetooth settings">

**Devices**

<img src="docs/v3.4/mockups/settings-sys-devices.jpg" width="560" alt="Devices settings">

**Notifications & Focus**

<img src="docs/v3.4/mockups/settings-sys-notif.jpg" width="560" alt="Notifications & Focus settings">

**Display & Sound**

<img src="docs/v3.4/mockups/settings-sys-display.jpg" width="560" alt="Display & Sound settings">

**Personalization**

<img src="docs/v3.4/mockups/settings-sys-personal.jpg" width="560" alt="Personalization settings">

**Accessibility**

<img src="docs/v3.4/mockups/settings-sys-access.jpg" width="560" alt="Accessibility settings">

**Privacy & Security**

<img src="docs/v3.4/mockups/settings-sys-privacy.jpg" width="560" alt="Privacy & Security settings">

**Power & Battery**

<img src="docs/v3.4/mockups/settings-sys-power.jpg" width="560" alt="Power & Battery settings">

**Storage & System**

<img src="docs/v3.4/mockups/settings-sys-system.jpg" width="560" alt="Storage & System settings">

**Keyboard, Mouse & Touchpad**

<img src="docs/v3.4/mockups/settings-sys-input.jpg" width="560" alt="Keyboard, Mouse & Touchpad settings">

**Apps**

<img src="docs/v3.4/mockups/settings-sys-apps.jpg" width="560" alt="Apps settings">

**Accounts**

<img src="docs/v3.4/mockups/settings-sys-accounts.jpg" width="560" alt="Accounts settings">

**Time & Language**

<img src="docs/v3.4/mockups/settings-sys-time.jpg" width="560" alt="Time & Language settings">

**Windows Update**

<img src="docs/v3.4/mockups/settings-sys-update.jpg" width="560" alt="Windows Update settings">

**File Explorer**

<img src="docs/v3.4/mockups/settings-sys-files.jpg" width="560" alt="File Explorer settings">

**About This PC**

<img src="docs/v3.4/mockups/settings-sys-about.jpg" width="560" alt="About This PC settings">

</details>

## Addy AI Assistant (Gemini Live + Agentic Tools)
AddyOS replaces upstream local GGUF inference with **Addy**, a real-time conversational AI assistant powered by **Gemini Live** (`gemini-3.8-live` and `gemini-3.8-live-extended-thinking`):

- **Zero-Cost `"Hey Addy"` Wake Word:** Uses local Windows Speech Recognition (`AddyWake.cs`) locked to `"Hey <AssistantName>"`. Gemini Live stays disconnected with zero API usage until triggered.
- **Customizable Name & Persona:** Rename your assistant in **Settings > Addy** (`Addy` by default) and customize persistent Markdown files in `%APPDATA%\AddyOS\memory\`:
  - `PERSONA.md` — tone, personality, and behavior rules (`{ASSISTANT_NAME}` supported)
  - `USER.md` — your profile, preferences, and ongoing context
  - `MEMORY.md` — long-term facts updated automatically by Addy via `remember_fact` / `forget_fact`
- **20+ Agentic Desktop Tools (`AddyTools.cs`) + Google Search:** Control volume, brightness, Dark Mode, Do Not Disturb, Wi-Fi/Bluetooth, launch/close apps, inspect/snap windows, search local files, set Dynamic Island timers/reminders, read/write clipboard, inspect screen frames, and look up live facts via Google Search—using `NON_BLOCKING` async tool calls so voice audio never stutters.
- **Encrypted API Keys (DPAPI):** Add your **Gemini API Key** (free from [Google AI Studio](https://aistudio.google.com/apikey)) in **Settings > Addy** and optional **macosicons.com API Key** in **Settings > Icons**. Both keys include Show/Hide, Paste, Save, and live Test buttons, and are encrypted per-user via Windows DPAPI in `%APPDATA%\AddyOS\secrets.dat` (never committed to git).

## Installation guide
**Requirements:** Windows 11 (Windows 10 mostly works), x64, .NET Framework 4.x (already part of Windows). No admin rights and no SDK needed.

**Only one AddyOS install is supported.** Installing again, or installing a newer version, replaces the existing one in `%LOCALAPPDATA%\AddyOS`. Do not keep several copies or versions side by side. Install from File Explorer by double-clicking the installer; do not launch it from a sandboxed or packaged app's shell (such as a terminal inside another app), because per-user paths are redirected there and the install or restart can fail with a "path does not exist" popup.

### Single-file installer or Portable ZIP
1. Download `AddyOS-Setup.exe` or `AddyOS-v1.2.3-win64.zip` from the [Releases page](https://github.com/Adarsh-Singh07/AddyOS/releases/latest). Optionally verify checksums against `SHA256SUMS.txt` (`certutil -hashfile AddyOS-Setup.exe SHA256`).
2. Double-click `AddyOS-Setup.exe` (or extract the zip and run `AddyOS.exe` / `Install.bat`). If SmartScreen says "Windows protected your PC" for the unsigned binary, click **More info > Run anyway**.
3. Setup stops any running AddyOS, installs to `%LOCALAPPDATA%\AddyOS`, adds a Start Menu shortcut and a *Settings > Apps > Installed apps* entry, configures GPU preference, asks whether to start at sign-in, and launches AddyOS.
4. Silent install: `AddyOS-Setup.exe /S`.

### Updating
Download the newer `AddyOS-Setup.exe` and run it over the existing install; your pins, DPAPI secrets, `.md` memory, and settings in `%APPDATA%\AddyOS` are kept. **Check for Updates** downloads the release installer, verifies its SHA-256, and prompts before installing.

### Start, restart, quit
- **Start / restart:** open *AddyOS* from the Start Menu, or run `%LOCALAPPDATA%\AddyOS\AddyOS.exe`.
- **Quit:** quitting restores the Windows taskbar cleanly. Closing or force-closing other apps never quits AddyOS.
- **Taskbar / Desktop Recycle Bin stuck hidden** (if killed abnormally): run `AddyOS.exe /restore` (or `addy-os\restore-taskbar.bat` from the repo).

### Uninstall
- **Installed with `AddyOS-Setup.exe`:** *Settings > Apps > Installed apps > AddyOS > Uninstall*, or run `%LOCALAPPDATA%\AddyOS\Setup.exe /uninstall` (add `/S` to skip the prompt).
- **Portable install:** run `Uninstall.bat`.

Either way, the Windows taskbar and Desktop Recycle Bin icon are restored, AddyOS is stopped, the sign-in entry and Start Menu shortcut are removed, and the install folder is deleted. Your pins, `.md` memory, and settings in `%APPDATA%\AddyOS` are kept until you delete that folder.

## Why does Windows Defender flag unsigned WinForms shells?
Short version: **it is a false positive**, caused because the binary is unsigned and uses Win32 hooks, DWM window thumbnails, `SetWindowCompositionAttribute`, taskbar management, and shell tray integration.
- The source is 100% open in this repository. Build it yourself any time with `addy-os\build.bat`.
- AddyOS contains zero telemetry or analytics accounts. Network calls occur only for enabled features (Gemini Live when Addy is active, LocalSend/iPhone Share on LAN, update check, weather/online widgets, `macosicons.com` icon search).
## Memory use
Since v3.0 MacDock no longer trims its working set and keeps up to 150 MB resident, so Task Manager shows more than the older figures below.

Measured on the v1.5 build on Windows 11 (1920x1080) with the dock idle: **~7-43 MB working set** (about 24 MB average over a minute; Windows trims it), **~92-103 MB private bytes**, and a **peak working set of ~140 MB** since launch (start-up and opening Launchpad). Numbers vary with how many apps you pin and which icon packs you load.
## Build from source
Requires only Windows 10/11:

```
cd addy-os
build.bat
```

`build.bat` builds and deploys the live copy to `%LOCALAPPDATA%\AddyOS\AddyOS.exe` (flat folder); pass `-NoDeploy` to `addy-os\bi.ps1` for a local build at `addy-os\scratch\out\AddyOS.exe`. To package the installer, run `installer\build-setup.ps1 -Exe <path to a built AddyOS.exe>`. Run `addy-os\restore-taskbar.bat` if the taskbar stays hidden.

## Configuration & Secrets
Edit `%APPDATA%\AddyOS\dock.txt`. Lines starting with `#` are ignored; `Label | target` sets a custom name; `---` starts the right-hand section; `@hide-taskbar on|off` toggles the taskbar.
API keys (Gemini Live API key and optional `macosicons.com` API key) are entered in **AddyOS Settings** and stored encrypted per-user via Windows DPAPI (`%APPDATA%\AddyOS\secrets.dat`).

## Privacy
AddyOS has no account, analytics or telemetry. It contacts external services only for enabled features: Gemini Live (when Addy is activated); LocalSend and iPhone Share (your local network); update check (GitHub); weather and location (Open-Meteo, BigDataCloud, ipwho.is); stocks, rates, sports, news and other online widgets (Yahoo Finance, IBJA, ESPN, AMFI, CoinGecko, BBC, Google News, OpenStreetMap, Cloudflare); currency and translation (open.er-api.com, MyMemory); lyrics (LRCLIB); icons and favicons (macosicons.com, Google); wallpapers (Unsplash, Wikimedia Commons, Apple's video host); emoji GIFs (Wikimedia Commons). Each service's own privacy policy applies to those requests.

## Credits
- **Upstream Base:** Built on [MacDock](https://github.com/gadgetcue/MacDock) by **[@gadgetcue](https://github.com/gadgetcue)** ([YouTube](https://www.youtube.com/@gadgetcue) · [Instagram](https://www.instagram.com/gadgetcue)).
- **Icons & API:** [macOSicons](https://macosicons.com) for community macOS-style icons and search API.
- **Fonts & Assets:** Inter (SIL Open Font License), Noto Color Emoji, Tapback Memojis (MIT License, © 2024 Wes Wimell). Icons in `icons/` and `dark-icons/` belong to their respective authors.

