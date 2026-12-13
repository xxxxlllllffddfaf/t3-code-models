$ErrorActionPreference='Stop'
Set-Location -LiteralPath (Split-Path -Parent $PSScriptRoot)
. .\build.ps1
& $compiler @flags /target:exe /main:T3Models.Smoke /resource:Main.xaml,Main.xaml /resource:build\app.ico,app.ico /out:build\Smoke.exe Artwork.cs Catalog.cs Library.cs Main.cs Views.cs tests\Smoke.cs
if ($LASTEXITCODE) {throw 'Failed to build tests'}
& .\build\Smoke.exe @args
if ($LASTEXITCODE) {throw 'Tests failed'}
