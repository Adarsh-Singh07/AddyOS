@echo off
rem Installs AddyOS for the current user (no admin needed) into %LOCALAPPDATA%\AddyOS and starts it.
setlocal
set "SRC=%~dp0"
set "DEST=%LOCALAPPDATA%\AddyOS"
if not exist "%SRC%bin\AddyOS.exe" (
    echo Run this from the unzipped release folder: bin\AddyOS.exe was not found.
    pause & exit /b 1
)
if exist "%DEST%\AddyOS.exe" (
    echo A developer install already exists in %DEST%. Update it with addy-os\bi.ps1 instead.
    pause & exit /b 1
)
echo Installing AddyOS (open source, per-user, no admin) to %DEST%
if exist "%DEST%\bin\AddyOS.exe" ( "%DEST%\bin\AddyOS.exe" --quit & timeout /t 4 /nobreak >nul )
schtasks /Delete /TN AddyOSGuard /F >nul 2>&1
mkdir "%DEST%" 2>nul
xcopy "%SRC%bin" "%DEST%\bin\" /E /I /Y /Q >nul
if errorlevel 1 (
    echo AddyOS files could not be copied. Quit AddyOS and run this again.
    pause & exit /b 1
)
if exist "%SRC%icons" xcopy "%SRC%icons" "%DEST%\icons\" /E /I /Y /Q >nul
if exist "%SRC%dark-icons" xcopy "%SRC%dark-icons" "%DEST%\dark-icons\" /E /I /Y /Q >nul
copy /Y "%SRC%Uninstall.bat" "%DEST%\Uninstall.bat" >nul 2>&1
echo Creating Start Menu shortcut...
"%DEST%\bin\AddyOS.exe" --shortcut
start "" "%DEST%\bin\AddyOS.exe"
echo AddyOS installed to %DEST% and started. To start it at sign-in, turn on Open AddyOS at login in Settings.
pause
