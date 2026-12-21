# Builds the Nazure installer: installer\out\Nazure-Setup-<version>.msi
#   powershell -ExecutionPolicy Bypass -File installer\build.ps1
# Needs: .NET 10 SDK, WiX 5 (dotnet tool install -g wix), with the UI and Util extensions
# (wix extension add -g WixToolset.UI.wixext/5.0.2 WixToolset.Util.wixext/5.0.2), Python with Pillow.
$ErrorActionPreference = "Stop"
$here = $PSScriptRoot
$root = Split-Path $here -Parent
$proj = Join-Path $root "src\Nazure\Nazure.csproj"
$version = ([xml](Get-Content $proj)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
$publish = Join-Path $here "obj\publish"
$art = Join-Path $here "obj"
$out = Join-Path $here "out"

# The program as one file with .NET inside, so nothing else has to be installed first.
if (Test-Path $publish) { Remove-Item $publish -Recurse -Force }
dotnet publish $proj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -o $publish
if ($LASTEXITCODE -ne 0) { throw "publish failed" }
# The letter model for people who have not practised (learned from synthetic letters only).
Copy-Item (Join-Path $here "default-letter-model.json") (Join-Path $publish "letter-model.json") -Force

python (Join-Path $here "make_art.py") $art
if ($LASTEXITCODE -ne 0) { throw "pictures failed" }

New-Item -ItemType Directory -Force $out | Out-Null
$msi = Join-Path $out "Nazure-Setup-$version.msi"
wix build (Join-Path $here "Nazure.wxs") -arch x64 -culture ja-JP `
    -ext WixToolset.UI.wixext -ext WixToolset.Util.wixext `
    -d "Version=$version" -d "PublishDir=$publish" -d "ArtDir=$art" -d "IconFile=$(Join-Path $root 'src\Nazure\app.ico')" `
    -o $msi
if ($LASTEXITCODE -ne 0) { throw "wix build failed" }
Get-Item $msi | Select-Object Name, Length
