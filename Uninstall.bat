@echo off
rem Removes AddyOS: stops it, restores the taskbar, removes the sign-in entry, the shortcut and the install folder.
set "DEST=%LOCALAPPDATA%\AddyOS"
schtasks /Delete /TN AddyOSGuard /F >nul 2>&1
for %%E in ("%DEST%\bin\AddyOS.exe" "%DEST%\AddyOS.exe") do if exist %%E ( %%E --quit & timeout /t 4 /nobreak >nul & %%E /restore )
taskkill /f /im AddyOS.exe >nul 2>&1
reg add "HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\HideDesktopIcons\NewStartPanel" /v "{645FF040-5081-101B-9F08-00AA002F954E}" /t REG_DWORD /d 0 /f >nul 2>&1
reg delete "HKCU\Software\Microsoft\Windows\CurrentVersion\Run" /v AddyOS /f >nul 2>&1
del "%APPDATA%\Microsoft\Windows\Start Menu\Programs\AddyOS.lnk" >nul 2>&1
if not exist "%APPDATA%\AddyOS" mkdir "%APPDATA%\AddyOS"
for %%F in (dock iconmap docksize fanstyle foldercolors itemnames launchpad-categories launchpad-folders launchpad-order launchpad-pins launchpad-sort) do (
    for %%D in ("%DEST%" "%DEST%\bin") do if exist "%%~D\%%F.txt" if not exist "%APPDATA%\AddyOS\%%F.txt" (
        copy "%%~D\%%F.txt" "%APPDATA%\AddyOS\" >nul || goto keepfail
    )
)
for %%D in ("%DEST%" "%DEST%\bin") do (
    call :keep "%%~D\online-wallpapers" "%APPDATA%\AddyOS\online-wallpapers" || goto keepfail
    call :keep "%%~D\Recordings" "%USERPROFILE%\Videos\AddyOS Recordings" || goto keepfail
    call :keep "%%~D\Screenshots" "%USERPROFILE%\Pictures\AddyOS Screenshots" || goto keepfail
)
start "" cmd /c "timeout /t 2 >nul & rmdir /s /q "%DEST%""
echo AddyOS removed. Your pins, settings, secrets, and memory remain in %APPDATA%\AddyOS.
pause
exit /b 0
:keepfail
echo AddyOS files were left in place: your files in "%DEST%" could not be copied out.
pause
exit /b 1
:keep
if not exist "%~1" exit /b 0
robocopy "%~1" "%~2" /E /XC /XN /XO >nul
if errorlevel 8 exit /b 1
exit /b 0
