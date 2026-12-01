# Installs MacDock to the ONE live location, %LOCALAPPDATA%\MacDock (flat, no bin folder), and (re)starts it.
# -Source <exe> deploys that build and deletes it afterwards; without -Source it only restarts the live dock.
# A packaged app's shell (Claude) has a virtualised %LOCALAPPDATA%, so the script then re-runs itself outside it through WMI.
param([string]$Source, [string]$Backup, [string]$Log)
$ErrorActionPreference = 'Stop'
$live = Join-Path $env:LOCALAPPDATA 'MacDock'
New-Item -ItemType Directory -Force $live | Out-Null
if (-not $Log) {
    $probe = "probe-$PID.tmp"
    Set-Content "$live\$probe" x
    $virtual = Test-Path "$env:LOCALAPPDATA\Packages\*\LocalCache\Local\MacDock\$probe"
    Remove-Item "$live\$probe"
    if ($virtual) {
        New-Item -ItemType Directory -Force "$PSScriptRoot\scratch" | Out-Null
        $out = "$PSScriptRoot\scratch\deploy.log"; Remove-Item $out -ea 0
        $cmd = "powershell.exe -NoProfile -File `"$PSCommandPath`" -Log `"$out`""
        if ($Source) { $cmd += " -Source `"$((Resolve-Path -LiteralPath $Source).Path)`"" }
        if ($Backup) { $cmd += " -Backup `"$Backup`"" }
        $r = Invoke-CimMethod -ClassName Win32_Process -MethodName Create -Arguments @{ CommandLine = $cmd; CurrentDirectory = $PSScriptRoot }
        if ($r.ReturnValue -ne 0) { throw "could not start deploy outside the package ($($r.ReturnValue))" }
        Wait-Process -Id $r.ProcessId -Timeout 180 -ea 0
        $text = Get-Content $out; $text
        if (-not ($text -match '^OK ')) { throw 'deploy failed' }
        return
    }
}
function Say($m) { if ($Log) { Add-Content -LiteralPath $Log $m } else { $m } }
try {
    $exe = "$live\MacDock.exe"; $root = Split-Path $PSScriptRoot
    if (-not $Source -and -not (Test-Path $exe)) { throw 'no live install and no -Source' }
    if ($Source -and (Test-Path $exe) -and (Get-FileHash -LiteralPath $Source).Hash -eq (Get-FileHash -LiteralPath $exe).Hash) {
        Say 'installed exe is identical: not copied'; Remove-Item -LiteralPath $Source; $Source = ''
    }
    if ($Source) {
        Copy-Item -LiteralPath $Source "$exe.tmp" -Force
        if ($Backup -and (Test-Path $exe)) { Copy-Item $exe $Backup -Force }
    }
    # Stop: remove the 5-minute task older versions used, ask the dock to quit (restores the taskbar), end only MacDock if it does not.
    if (Get-ScheduledTask -TaskName MacDockGuard -ea SilentlyContinue) { Unregister-ScheduledTask -TaskName MacDockGuard -Confirm:$false }
    & {
        $p = @(Get-Process MacDock -ea 0)
        if ($p) {
            Start-Process $p[0].Path -ArgumentList '--quit' -Wait
            $p | Wait-Process -Timeout 20 -ea 0
            Get-Process MacDock -ea 0 | Stop-Process -Force
            for ($i = 0; $i -lt 40 -and (Get-Process MacDock -ea 0); $i++) { Start-Sleep -Milliseconds 500 }
        }
        # Wallpaper photos are loose files: copied even when the exe is unchanged.
        New-Item -ItemType Directory -Force "$live\photos" | Out-Null
        Copy-Item "$PSScriptRoot\photos\*" "$live\photos" -Recurse -Force
        if ($Source) {
            for ($i = 0; ; $i++) { try { Move-Item "$exe.tmp" $exe -Force; break } catch { if ($i -ge 20) { throw }; Start-Sleep 1 } }
            # Files the dock reads next to its exe.
            foreach ($d in 'fonts', 'icons', 'icons-dark', 'icons-theme', 'photos', 'scratch') { New-Item -ItemType Directory -Force "$live\$d" | Out-Null }
            foreach ($d in 'fonts', 'icons', 'icons-dark', 'photos') { Copy-Item "$PSScriptRoot\$d\*" "$live\$d" -Recurse -Force }
            foreach ($d in 'icons', 'dark-icons') { Copy-Item "$root\$d\*" "$live\icons-theme" -Force }
            Copy-Item "$PSScriptRoot\macdock.ico" $live -Force
        }
        # Sign-in entry: only an existing one is pointed at the exe. Whether it exists is the user's choice (installer or
        # the Settings switch); a deploy never adds or removes it.
        $run = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
        if ((Get-ItemProperty $run -ea SilentlyContinue).MacDock) { Set-ItemProperty $run MacDock "`"$exe`"" }
        # The GPU preference follows the exe.
        $gpu = 'HKCU:\Software\Microsoft\DirectX\UserGpuPreferences'
        # Integrated GPU unless a choice is already stored (Settings > General > Graphics processor, or Windows).
        if ((Test-Path $gpu) -and $null -eq (Get-ItemProperty $gpu -Name $exe -ea SilentlyContinue)) { Set-ItemProperty $gpu $exe 'GpuPreference=1;' }
        $send = 'HKCU:\Software\Classes\Directory\shell\MacDockLocalSend\command'
        if (Test-Path -LiteralPath $send) { Set-ItemProperty -LiteralPath $send '(default)' "`"$exe`" --send `"%1`"" }
        if (Test-Path $gpu) { Remove-ItemProperty $gpu "$PSScriptRoot\MacDock.exe" -ea SilentlyContinue }
    }
    # Started through WMI so it is outside this shell's process tree and any job it belongs to; the dock detaches itself.
    $r = Invoke-CimMethod -ClassName Win32_Process -MethodName Create -Arguments @{ CommandLine = "`"$exe`""; CurrentDirectory = $live }
    if ($r.ReturnValue -ne 0) { throw "could not start the dock ($($r.ReturnValue))" }
    for ($i = 0; $i -lt 120 -and -not (Get-Process MacDock -ea 0); $i++) { Start-Sleep -Milliseconds 500 }
    Start-Sleep 5
    $now = @(Get-Process MacDock -ea 0)
    if (-not $now -or $now[0].Path -ne $exe) { throw "dock not running from $exe (found: $($now.Path))" }
    if ($Source) { Remove-Item -LiteralPath $Source }
    Say "OK pid=$($now[0].Id) $($now[0].Path)"
}
catch { Say "FAILED: $($_.Exception.Message) (line $($_.InvocationInfo.ScriptLineNumber))"; if (-not $Log) { throw } }
