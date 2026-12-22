# Builds dist\JumpShip.exe and dist\JumpShip-Setup.exe with the C# compiler that ships with Windows (.NET Framework 4.x).
# Usage: powershell -ExecutionPolicy Bypass -File build.ps1      (python tools\make_icon.py redraws the logo)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$csc  = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$out  = Join-Path $root 'dist'
New-Item -ItemType Directory -Force $out | Out-Null
$ico = Join-Path $root 'assets\jumpship.ico'
$art = "/resource:$ico,jumpship.ico", "/resource:$(Join-Path $root 'assets\jumpship.png'),jumpship.png"
$exe = Join-Path $out 'JumpShip.exe'
& $csc /nologo /target:winexe /optimize+ "/win32icon:$ico" "/win32manifest:$(Join-Path $root 'app.manifest')" "/out:$exe" `
  /r:System.Web.Extensions.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Management.dll /r:System.Security.dll $art `
  (Join-Path $root 'src\Core.cs') (Join-Path $root 'src\MainForm.cs')
if ($LASTEXITCODE) { throw 'app build failed' }
$setup = Join-Path $out 'JumpShip-Setup.exe'
& $csc /nologo /target:winexe /optimize+ "/win32icon:$ico" "/win32manifest:$(Join-Path $root 'installer\setup.manifest')" "/out:$setup" `
  /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:Microsoft.CSharp.dll $art "/resource:$exe,JumpShip.exe" "/resource:$(Join-Path $root 'LICENSE'),LICENSE.txt" `
  (Join-Path $root 'installer\Setup.cs')
if ($LASTEXITCODE) { throw 'setup build failed' }
Get-Item $exe, $setup | ForEach-Object { Write-Host "built $($_.Name) ($([math]::Round($_.Length/1KB)) KB)" }
