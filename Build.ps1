$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot
$compiler = Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (!(Test-Path $compiler)) { throw '64-bit .NET Framework compiler not found.' }
New-Item -Path dist -ItemType Directory -Force | Out-Null
& $compiler /nologo /target:winexe /optimize+ /debug- /platform:x64 /win32icon:src\tray.ico /out:dist\NetworkShareTray.exe src\Program.cs
if ($LASTEXITCODE) { throw 'Build failed.' }
Copy-Item -Path Install.cmd,Uninstall.cmd,Setup.ps1,README.md,USAGE.md -Destination dist -Force
$files = 'NetworkShareTray.exe','Install.cmd','Uninstall.cmd','Setup.ps1','README.md','USAGE.md' | ForEach-Object { Join-Path 'dist' $_ }
Compress-Archive -LiteralPath $files -DestinationPath dist\NetworkShareTray-win-x64.zip -Force
Get-FileHash dist\NetworkShareTray-win-x64.zip | Format-List Hash
