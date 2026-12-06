$ErrorActionPreference = 'Continue'
Set-Location $PSScriptRoot
$w = $env:WINDIR; $g = "$w\Microsoft.NET\assembly\GAC_MSIL"
& "$w\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /optimize+ /win32icon:addyos.ico /win32manifest:app.manifest /unsafe /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Data.dll /r:Microsoft.VisualBasic.dll /r:System.Web.Extensions.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll /r:System.Management.dll /r:System.Security.dll "/r:$g\WindowsBase\v4.0_4.0.0.0__31bf3856ad364e35\WindowsBase.dll" "/r:$g\UIAutomationClient\v4.0_4.0.0.0__31bf3856ad364e35\UIAutomationClient.dll" "/r:$g\UIAutomationTypes\v4.0_4.0.0.0__31bf3856ad364e35\UIAutomationTypes.dll" /resource:localsend.png,localsend.png /out:..\build-v2.0\bin\AddyOS.exe *.cs
"csc exit: $LASTEXITCODE"
