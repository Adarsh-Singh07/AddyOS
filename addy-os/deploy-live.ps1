# Installs AddyOS to %LOCALAPPDATA%\AddyOS (flat, no bin folder), and (re)starts it.
# -Source <exe> deploys that build and deletes it afterwards; without -Source it only restarts the live AddyOS.
param([string]$Source, [string]$Backup, [string]$Log)
$ErrorActionPreference = 'Stop'
$live = Join-Path $env:LOCALAPPDATA 'AddyOS'
New-Item -ItemType Directory -Force $live | Out-Null
if (-not $Log) {
    $probe = "probe-$PID.tmp"
    Set-Content "$live\$probe" x
    $virtual = Test-Path "$env:LOCALAPPDATA\Packages\*\LocalCache\Local\AddyOS\$probe"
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
    $exe = "$live\AddyOS.exe"; $root = Split-Path $PSScriptRoot
    if (-not $Source -and -not (Test-Path $exe)) { throw 'no live install and no -Source' }
    if ($Source -and (Test-Path $exe) -and (Get-FileHash -LiteralPath $Source).Hash -eq (Get-FileHash -LiteralPath $exe).Hash) {
        Say 'installed exe is identical: not copied'; Remove-Item -LiteralPath $Source; $Source = ''
    }
    if ($Source) {
        Copy-Item -LiteralPath $Source "$exe.tmp" -Force
        if ($Backup -and (Test-Path $exe)) { Copy-Item $exe $Backup -Force }
    }
    if (Get-ScheduledTask -TaskName AddyOSGuard -ea SilentlyContinue) { Unregister-ScheduledTask -TaskName AddyOSGuard -Confirm:$false }
    & {
        $p = @(Get-Process AddyOS -ea 0)
        if ($p) {
            Start-Process $p[0].Path -ArgumentList '--quit' -Wait
            $p | Wait-Process -Timeout 20 -ea 0
            Get-Process AddyOS -ea 0 | Stop-Process -Force
            for ($i = 0; $i -lt 40 -and (Get-Process AddyOS -ea 0); $i++) { Start-Sleep -Milliseconds 500 }
        }
        # Wallpaper photos are loose files: copied even when the exe is unchanged.
        New-Item -ItemType Directory -Force "$live\photos" | Out-Null
        Copy-Item "$PSScriptRoot\photos\*" "$live\photos" -Recurse -Force
        if ($Source) {
            for ($i = 0; ; $i++) { try { Move-Item "$exe.tmp" $exe -Force; break } catch { if ($i -ge 20) { throw }; Start-Sleep 1 } }
            foreach ($d in 'fonts', 'icons', 'icons-dark', 'icons-theme', 'photos', 'scratch') { New-Item -ItemType Directory -Force "$live\$d" | Out-Null }
            foreach ($d in 'fonts', 'icons', 'icons-dark', 'photos') { Copy-Item "$PSScriptRoot\$d\*" "$live\$d" -Recurse -Force }
            foreach ($d in 'icons', 'dark-icons') { Copy-Item "$root\$d\*" "$live\icons-theme" -Force }
            Copy-Item "$PSScriptRoot\addyos.ico" $live -Force
        }
        $run = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
        if ((Get-ItemProperty $run -ea SilentlyContinue).AddyOS) { Set-ItemProperty $run AddyOS "`"$exe`"" }
        $gpu = 'HKCU:\Software\Microsoft\DirectX\UserGpuPreferences'
        if ((Test-Path $gpu) -and $null -eq (Get-ItemProperty $gpu -Name $exe -ea SilentlyContinue)) { Set-ItemProperty $gpu $exe 'GpuPreference=1;' }
        $send = 'HKCU:\Software\Classes\Directory\shell\AddyOSLocalSend\command'
        if (Test-Path -LiteralPath $send) { Set-ItemProperty -LiteralPath $send '(default)' "`"$exe`" --send `"%1`"" }
        if (Test-Path $gpu) { Remove-ItemProperty $gpu "$PSScriptRoot\AddyOS.exe" -ea SilentlyContinue }
    }
    $r = Invoke-CimMethod -ClassName Win32_Process -MethodName Create -Arguments @{ CommandLine = "`"$exe`""; CurrentDirectory = $live }
    if ($r.ReturnValue -ne 0) { throw "could not start AddyOS ($($r.ReturnValue))" }
    for ($i = 0; $i -lt 120 -and -not (Get-Process AddyOS -ea 0); $i++) { Start-Sleep -Milliseconds 500 }
    Start-Sleep 5
    $now = @(Get-Process AddyOS -ea 0)
    if (-not $now -or $now[0].Path -ne $exe) { throw "AddyOS not running from $exe (found: $($now.Path))" }
    if ($Source) { Remove-Item -LiteralPath $Source }
    Say "OK pid=$($now[0].Id) $($now[0].Path)"
}
catch { Say "FAILED: $($_.Exception.Message) (line $($_.InvocationInfo.ScriptLineNumber))"; if (-not $Log) { throw } }
