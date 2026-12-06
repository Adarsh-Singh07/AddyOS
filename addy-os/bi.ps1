param([switch]$NoDeploy, [string]$Backup)
$ErrorActionPreference = 'Continue'
Set-Location $PSScriptRoot
$w = $env:WINDIR; $g = "$w\Microsoft.NET\assembly\GAC_MSIL"
# Output keeps the name AddyOS.exe so the version resource's OriginalFilename is right.
$new = "$PSScriptRoot\scratch\out\AddyOS.exe"; New-Item -ItemType Directory -Force (Split-Path $new) | Out-Null
Remove-Item -LiteralPath $new -ea 0
# Roslyn (VS Build Tools) gives deterministic output: unchanged source = unchanged file hash.
$csc = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\2022\BuildTools\MSBuild\Current\Bin\Roslyn\csc.exe"; $det = '/deterministic+', '/langversion:5'
$vsw = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
if (-not (Test-Path $csc) -and (Test-Path $vsw)) { $found = & $vsw -latest -products * -find 'MSBuild\**\Roslyn\csc.exe' | Select-Object -First 1; if ($found) { $csc = $found } }
if (-not (Test-Path $csc)) { $csc = "$w\Microsoft.NET\Framework64\v4.0.30319\csc.exe"; $det = @() }
# WinRT metadata for the live blur (Windows.UI.Composition, see LiveBlur.cs).
$f = "$w\Microsoft.NET\Framework64\v4.0.30319"; $m = "$w\System32\WinMetadata"
$winrt = "/r:$f\System.Runtime.dll", "/r:$f\System.Runtime.InteropServices.WindowsRuntime.dll", '/r:System.Numerics.dll', '/r:System.Net.Http.dll', "/r:$g\System.Numerics.Vectors\v4.0_4.0.0.0__b03f5f7f11d50a3a\System.Numerics.Vectors.dll", "/r:$m\Windows.Foundation.winmd", "/r:$m\Windows.UI.winmd", "/r:$m\Windows.Graphics.winmd", "/r:$m\Windows.Media.winmd", "/r:$m\Windows.Storage.winmd", "/r:$m\Windows.Devices.winmd", "/r:$m\Windows.ApplicationModel.winmd", "/r:$m\Windows.Management.winmd", "/r:$m\Windows.Networking.winmd", "/r:$m\Windows.System.winmd"
$out = & $csc /nologo @det @winrt /target:winexe /optimize+ /win32icon:addyos.ico /win32manifest:app.manifest /unsafe /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Data.dll /r:Microsoft.VisualBasic.dll /r:System.Web.Extensions.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll /r:System.Management.dll /r:System.Security.dll /r:System.Xaml.dll "/r:$w\Microsoft.NET\assembly\GAC_64\PresentationCore\v4.0_4.0.0.0__31bf3856ad364e35\PresentationCore.dll" "/r:pf=$g\PresentationFramework\v4.0_4.0.0.0__31bf3856ad364e35\PresentationFramework.dll" "/r:$g\System.Speech\v4.0_4.0.0.0__31bf3856ad364e35\System.Speech.dll" "/r:$g\WindowsBase\v4.0_4.0.0.0__31bf3856ad364e35\WindowsBase.dll" "/r:$g\UIAutomationClient\v4.0_4.0.0.0__31bf3856ad364e35\UIAutomationClient.dll" "/r:$g\UIAutomationTypes\v4.0_4.0.0.0__31bf3856ad364e35\UIAutomationTypes.dll" /resource:localsend.png,localsend.png /resource:assets\addy-icon.png,addy-icon.png /resource:assets\addy-logo.png,addy-logo.png /resource:assets\addy-logo-dark.png,addy-logo-dark.png /resource:aerial_catalog.txt,aerial_catalog.txt /resource:emoji\NotoColorEmoji.ttf,emoji.ttf /resource:emoji\emoji-test.txt,emoji.txt /resource:emoji\LICENSE-NotoColorEmoji.txt,emoji-license.txt /resource:memoji\memoji.zip,memoji.zip /resource:memoji\LICENSE-Tapback-Memojis.txt,memoji-license.txt /out:$new *.cs 2>&1
$errors = $out | Select-String "error"
if ($errors) { $errors; "ABORTED: build failed"; exit 1 }
if (-not (Test-Path -LiteralPath $new)) { $out; "ABORTED: build failed"; exit 1 }
& "$PSScriptRoot\check-icon.ps1" $new; if ($LASTEXITCODE -ne 0) { Remove-Item -LiteralPath $new; "ABORTED: no icon"; exit 1 }
if ($env:ADDYOS_PFX -or $env:ADDYOS_CERT_THUMBPRINT -or $env:ADDYOS_AZURE_DLIB -or $env:SIGNPATH_API_TOKEN) { try { & "$PSScriptRoot\..\installer\sign.ps1" $new } catch { "ABORTED: $_"; exit 1 } }
if ($NoDeploy) { "BUILD OK: $new"; exit 0 }
# Single install: %LOCALAPPDATA%\AddyOS\AddyOS.exe (never a bin subfolder).
& "$PSScriptRoot\deploy-live.ps1" -Source $new -Backup "$Backup"
