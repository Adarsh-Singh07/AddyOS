@echo off
rem Installs MacDock for the current user (no admin needed) into %LOCALAPPDATA%\MacDock and starts it.
setlocal
set "SRC=%~dp0"
set "DEST=%LOCALAPPDATA%\MacDock"
if not exist "%SRC%bin\MacDock.exe" (
    echo Run this from the unzipped release folder: bin\MacDock.exe was not found.
    pause & exit /b 1
)
if exist "%DEST%\MacDock.exe" (
    echo A developer install already exists in %DEST%. Update it with mac-dock\bi.ps1 instead.
    pause & exit /b 1
)
echo Installing MacDock (open source, per-user, no admin) to %DEST%
rem Ask a running dock to quit (it restores the taskbar), and remove the 5-minute task older versions used.
if exist "%DEST%\bin\MacDock.exe" ( "%DEST%\bin\MacDock.exe" --quit & timeout /t 4 /nobreak >nul )
schtasks /Delete /TN MacDockGuard /F >nul 2>&1
mkdir "%DEST%" 2>nul
xcopy "%SRC%bin" "%DEST%\bin\" /E /I /Y /Q >nul
if errorlevel 1 (
    echo MacDock files could not be copied. Quit MacDock and run this again.
    pause & exit /b 1
)
if exist "%SRC%icons" xcopy "%SRC%icons" "%DEST%\icons\" /E /I /Y /Q >nul
if exist "%SRC%dark-icons" xcopy "%SRC%dark-icons" "%DEST%\dark-icons\" /E /I /Y /Q >nul
copy /Y "%SRC%Uninstall.bat" "%DEST%\Uninstall.bat" >nul 2>&1
echo Creating Start Menu shortcut...
"%DEST%\bin\MacDock.exe" --shortcut
start "" "%DEST%\bin\MacDock.exe"
echo MacDock installed to %DEST% and started. To start it at sign-in, turn on Open MacDock at login in Settings.
pause
