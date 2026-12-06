# Builds the ONE installer: ..\release\AddyOS-Setup.exe (C# v3.2 dock, icon embedded). Payload is gathered from the live addy-os folder.
param([string]$Exe = "$env:LOCALAPPDATA\AddyOS\AddyOS.exe")
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$root = (Resolve-Path "$PSScriptRoot\..").Path; $md = "$root\addy-os"
& "$md\check-icon.ps1" $Exe; if ($LASTEXITCODE -ne 0) { throw "no icon" }
$out = "$root\release"; New-Item -ItemType Directory -Force $out | Out-Null
$tmp = "$PSScriptRoot\payload.zip"; Remove-Item $tmp -ea 0
$z = [IO.Compression.ZipFile]::Open($tmp, 'Create')
function Add($file, $name) { [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($z, $file, $name, 'Optimal') }
Add (Resolve-Path $Exe).Path 'bin/AddyOS.exe'
Add "$md\addyos.ico" 'bin/addyos.ico'
foreach ($f in Get-ChildItem "$md\fonts" -File) { Add $f.FullName "bin/fonts/$($f.Name)" }
foreach ($f in Get-ChildItem "$md\icons" -File) { Add $f.FullName "bin/icons/$($f.Name)" }
foreach ($f in Get-ChildItem "$md\icons-dark" -File) { Add $f.FullName "bin/icons-dark/$($f.Name)" }
# Wallpaper photographs are downloaded by the user; only their list and tiny previews ship.
foreach ($n in 'catalog.tsv', 'CREDITS.txt') { Add "$md\photos\$n" "bin/photos/$n" }
foreach ($f in Get-ChildItem "$md\photos\thumbs" -File) { Add $f.FullName "bin/photos/thumbs/$($f.Name)" }
foreach ($d in 'icons','dark-icons') { foreach ($f in Get-ChildItem "$root\$d" -File) { Add $f.FullName "$d/$($f.Name)" } }
$z.Dispose()
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /optimize+ "/win32icon:$md\addyos.ico" "/win32manifest:$PSScriptRoot\setup.manifest" /r:System.Windows.Forms.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll "/resource:$tmp,payload.zip" "/out:$out\AddyOS-Setup.exe" "$PSScriptRoot\Setup.cs"
Remove-Item $tmp
& "$md\check-icon.ps1" "$out\AddyOS-Setup.exe"
"{0} MB -> $out\AddyOS-Setup.exe" -f [math]::Round((Get-Item "$out\AddyOS-Setup.exe").Length/1MB,1)
& "$PSScriptRoot\sign.ps1" "$out\AddyOS-Setup.exe"
