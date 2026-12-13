$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$compiler = Join-Path $framework 'csc.exe'
$flags = @('/nologo','/optimize+','/platform:x64','/codepage:65001','/langversion:5','/warnaserror+',
  "/lib:$framework\WPF",'/r:PresentationCore.dll','/r:PresentationFramework.dll',
  '/r:WindowsBase.dll','/r:System.Xaml.dll','/r:System.Web.Extensions.dll')
New-Item -ItemType Directory -Force -Path 'build' | Out-Null
& $compiler @flags /target:exe /out:build\IconBuilder.exe Artwork.cs tools\IconBuilder.cs
if ($LASTEXITCODE) {throw 'Failed to build icon generator'}
& .\build\IconBuilder.exe
if ($LASTEXITCODE) {throw 'Failed to render icon'}
& $compiler @flags /target:winexe /win32manifest:app.manifest /win32icon:build\app.ico /resource:Main.xaml,Main.xaml /resource:build\app.ico,app.ico /out:build\T3CodeModels.exe Artwork.cs Catalog.cs Library.cs Main.cs Views.cs
if ($LASTEXITCODE) {throw 'Failed to compile T3 Code Models'}
Get-Item -LiteralPath .\build\T3CodeModels.exe | Select-Object Name,Length
