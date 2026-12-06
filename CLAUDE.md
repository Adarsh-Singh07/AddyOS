# AddyOS project rules

- AddyOS must NEVER quit when the user closes/force-closes any app. Force quit kills only the target app's PIDs, never AddyOS's own.
- Every build/release must embed the logo icon (`/win32icon:addyos.ico`); `addy-os\check-icon.ps1` must pass. Never leave an icon empty; fall back to the logo.
- Restart/update starts the new exe directly (`Program.Relaunch`, never a cmd.exe chain); Sign-in start is the HKCU Run value plus the logon-only task `AddyOSLogon`; AddyOS restarts itself after crashes. Never add any other task, a repeat trigger or a repeating relaunch.
- Build and deploy with `addy-os\bi.ps1` (supports `-NoDeploy` for build-only verification); always use `$PSScriptRoot`-relative paths (never hardcoded drive paths).
- LIVE INSTALL: `%LOCALAPPDATA%\AddyOS\AddyOS.exe` (flat folder). Real log: `%LOCALAPPDATA%\AddyOS\dock.log`.
- Settings, DPAPI-encrypted `secrets.dat`, `icon-cache/`, and `memory/` (`PERSONA.md`, `USER.md`, `MEMORY.md`) live in `%APPDATA%\AddyOS\`.
- Compiler constraint: C# 5 (`/langversion:5` on .NET Framework 4.x `csc.exe`). Do not introduce C# 6+ syntax (`?.`, `$""`, `nameof`, expression-bodied members) or NuGet packages.
- Never create a GDI+ `Font`/`FontFamily` by name directly (slow font lookup on large font collections). Use `Typography.Text/Copy/SystemFont/SystemFamily`, and pass odd UI text through `Typography.Safe` + `Typography.FontFor`.
- WinForms `Control.DefaultFont` is pre-warmed on a background thread at startup.
