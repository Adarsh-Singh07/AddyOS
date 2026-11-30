MacDock 3.2.0: over 40 desktop widgets, a StandBy screensaver, wallpapers, a Siri-style assistant, a rebuilt Control Center and much more.

![MacDock](https://raw.githubusercontent.com/gadgetcue/MacDock/8c549647b96bfead30ccabf1aa8a8dada538d4ea/screenshots/v3.2/mockups/desktop.png)

## Dynamic Island
![Dynamic Island](https://raw.githubusercontent.com/gadgetcue/MacDock/8c549647b96bfead30ccabf1aa8a8dada538d4ea/docs/v3.2/island.gif)

## Genie effect
![Genie effect](https://raw.githubusercontent.com/gadgetcue/MacDock/8c549647b96bfead30ccabf1aa8a8dada538d4ea/docs/v3.2/genie.gif)

## Control Center
![Control Center](https://raw.githubusercontent.com/gadgetcue/MacDock/8c549647b96bfead30ccabf1aa8a8dada538d4ea/screenshots/v3.2/mockups/control-center.png)

## Launchpad
![Launchpad](https://raw.githubusercontent.com/gadgetcue/MacDock/8c549647b96bfead30ccabf1aa8a8dada538d4ea/screenshots/v3.2/mockups/launchpad.png)

## Desktop widgets
![Desktop widgets](https://raw.githubusercontent.com/gadgetcue/MacDock/8c549647b96bfead30ccabf1aa8a8dada538d4ea/screenshots/v3.2/mockups/widgets.png)

## Wallpapers
![Wallpapers](https://raw.githubusercontent.com/gadgetcue/MacDock/ce795899b96963dd8bb8db74ba3decf2226b62fc/screenshots/v3.2/mockups/wallpapers.png)

# Changes since v3.1
### Desktop widgets
- macOS-style widgets on the wallpaper, over 40 kinds: Clock, Digital Clock, Calendar, Up Next, Weather, Reminders, Notes, Battery, Music, System, World Clock, Calculator, Screen Time, Photos, Stickies, Timer, Quick Actions, Island Card, Apple Music, Stocks, Gold Rate, Cricket, Mutual Funds and more. Three sizes, drag and snap, and an Edit Widgets gallery.
- Click a widget to expand it; drag one onto another to stack them, with Smart Stack.
- Online widgets (stocks, gold, cricket, fund prices, news) are off until you turn them on.
### Wallpapers and screensaver
- Settings > Wallpaper: five original MacDock wallpapers with light and dark versions.
- Screensaver with an iPhone-style StandBy: full-screen clock faces, calendar, weather, now playing and photos, widget stacks and a night look; it can also play your own video.
### Dynamic Island
- Siri-style assistant: type or speak a request (Windows offline speech, only after a click). It acts on this PC; an optional on-device model, downloaded only when you press Download, answers other questions.
- Sliding tab pill, iOS-style Reminders card and list, and Quick Note with multiple notes.
### Region
- Holidays, units, currency, markets and weather units follow your region, detected from Windows or chosen in Settings > Widgets.
### Dock and Launchpad
- Lock one icon's position or the whole dock; grouped right-click menu.
- Rename apps on their Launchpad tile; redesigned Launchpad; icon jitter fixed.
### Control Center and displays
- Rebuilt Edit Controls, many new tiles, expandable Media and Sound cards, wireless display and external monitor brightness.
- Mouse-wheel brightness and volume.
### More
- Stage Manager, screen recorder, screenshot pop-up, touchpad gestures with three-finger drag (off by default), iPhone Share, World Clock, calendar.
- "What's New" screen after an update (also in Settings > About).
### Fixed
- Settings scrolling and the weather city.
- Setup removes the start-up task through the Task Scheduler API.
### Menu bar
- Drag status icons to reorder them, as on macOS; drag one down off the bar to remove it. Reset order is in Settings > Menu bar.
- Network speed is now its own item, separate from the CPU and memory readouts.
### Dark Mode
- Switching light and dark now cross-fades the dock, menu bar and Control Center instead of jumping.
- Control Center colours follow macOS: bright glass in light, smoked glass in dark, white toggle circles with blue icons, a white Dark Mode pill, and dark slider fills in light.
### Control Center Display panel
- Click the Display card's title to expand it: brightness per screen, Dark Mode, Night Light and its warmth, Display Settings.
### Island tab bar
- Settings > Dynamic Island > Tab bar: hide the bar, choose and reorder tabs, hide the selected label or the note button, pick the opening tab.
- New tabs: Playing, Weather, Calendar, Timers, Activity, Battery, Note, Controls.
### Task Manager widget
- Activity Monitor-style dock widget: live CPU (user and system), memory pressure, network and disk graphs in small and medium sizes on live glass, plus top processes with a confirmed End Process. Switch: Settings > Widgets > System.
### Blur style
- New Settings > General option "Blur style": Custom glass (default) or Native acrylic (live Windows blur behind the menu bar and menus).
### Weather
- Temperatures are Celsius unless Fahrenheit is picked (Settings > Dynamic Island > Weather).
- With no city chosen, the city now comes from the internet connection (ipwho.is) instead of the time zone; search still overrides it, and there is a Refresh row.
- The menu bar weather readout uses the same city and unit.
### Quick Note button
- A small note button beside the Alerts tab in the island opens the note box (Return or Done saves, Esc cancels). Switch: Settings > Dynamic Island > Tab bar.
### Screenshots and recording
- New Settings page "Screenshots & Recording": choose, open or reset the screenshot and screen recording folders.
- Screen recordings made with ffmpeg now save to Videos\Screen Recordings by default. Game Bar recordings stay in Videos\Captures.
- The island screenshot sheet has a "Choose folder" button.
- After a screenshot or recording, and when clicking a recent screenshot: Open, Folder, Share, Copy and Delete (two clicks, to the Recycle Bin).

### Now Playing
- Shuffle and repeat (off, all, one) buttons on the expanded card, for players that support them.
- iOS-style expanded card: large cover, lyrics switch beside the title, favourite (kept on this PC), system volume and a sound output picker.
- Expanded lyrics scroll by wheel, touchpad or drag (following resumes after 3 s), and the lyrics button animates between the two layouts.

### Lyrics
- Dynamic Island: the current lyric line in the playing pill, and scrolling highlighted lyrics in the expanded Now Playing card (plain lyrics when no timing exists). From lrclib.net (title, artist, album, length are sent), cached on this PC. Settings > Dynamic Island has separate switches for the expanded card and the playing pill; needs "Allow internet features".

### Weather, iOS style
- Island card, expanded view and a new dock widget popover: current conditions, 24 hours, 7 days with range bars, feels like, precipitation, wind, humidity, UV, air quality, sunrise and sunset on a sky that follows the weather and time of day.
- Settings: city search or automatic by time zone, °C/°F, km/h or mph, 12/24-hour. Needs "Allow internet features" and "Fetch weather" (both off by default); fetched only while on screen, at most every 15 minutes.

### Image and PDF tools for upload forms
- **Reduce File Size**: JPEG under a limit (20/50/100/200/500 KB or your own), optional exact pixel size (200×230, 35×45 mm at 300 dpi, 140×60, 300×300, custom) with fit or crop. It keeps as much quality as the limit allows (metadata removed first, lossless PNG where it fits, JPEG at the highest fitting quality, fewer pixels only as a last resort) and says when quality or resolution had to drop. PDFs are rewritten so selectable text stays selectable; only PDFs without text can become page pictures.
- Fixed: Settings pickers for size limit, pixel size and save folder are now real drop-downs (they only stepped to the next value and jumped the page to the top).
- **Convert File**: JPG, PNG, BMP, TIFF, GIF and PDF both ways; several files become one PDF (A4 or picture-sized pages). WebP is not supported.
- Both are dock widgets (drop files on the tile) and Dynamic Island cards with drop tiles, each off by default (Settings > Widgets, and Settings > Dynamic Island > Image and PDF tools). Originals are never changed.

### Windows Defender false positives
- The task guard is managed through the Task Scheduler API (no `schtasks.exe` calls) and now checks every 5 minutes instead of every minute (after a crash the dock returns within 5 minutes).
- Clipboard changes are received only while clipboard history is on. Uninstalling an app never goes through `cmd.exe`.
- Version information names GadgetCue; builds are deterministic when VS Build Tools are present, are signed when `MACDOCK_PFX` or `MACDOCK_CERT_THUMBPRINT` is set, and an identical build is not reinstalled.

### Fonts
Settings > Appearance > Font: San Francisco style presets (SF Pro if you installed it, else Inter), Rounded, System, Mono, Serif, Compact and Large sizes, every installed font with a preview, .ttf/.otf import, text size 90-130% and Reset. Restart MacDock to apply.

### Widgets
New dock widgets, each with its own switch in Settings > Widgets (the new ones are off by default). **Productivity**: Focus Timer, Task List, Quick Note, Next Meeting, Habit Tracker. **System**: Clock, Calendar, Battery, System Monitor, Quick Actions, Drives and Trash, Top Apps, Wi-Fi, Display, Startup Apps, Printers. **Media and fun**: Dice and Coin, Photo Frame, Now Playing, Screen Time, Wallpaper Changer, Quote and Word of the Day. **Utilities**: Screenshot, Password Generator, Color Picker, Clipboard History, Calculator and Converter, Folder Stack, Text Snippets, Emoji Picker, Meeting Planner, Screen Ruler, QR Generator, Search Launcher, Link Tile. **Information** (Air Quality, Crypto and News go online only while on, as does Weather): Weather, Sun and Moon, Air Quality and UV, Crypto Ticker (delayed prices), News. **Not included** (they need keys or logins, keyboard hooks, or risky APIs, or have no reliable free source): stocks, sports, QR scanning, VPN toggle, mic and camera switches, Do Not Disturb scheduler, lyrics, podcast or YouTube player, GPU temperature or usage, speed test, OCR and voice capture, typing speed, package and flight tracking.


## Install
Download **MacDock-Setup.exe** and run it (per user, no admin). It is not code-signed, so SmartScreen may warn: choose **More info > Run anyway**. To update from an earlier version, run the installer; the in-app update check cannot install this release.

SHA256: `cf639695129ff773bd4942f25cef4b4d2b828ea23ba6cfe6a4887ba6a084c94b`