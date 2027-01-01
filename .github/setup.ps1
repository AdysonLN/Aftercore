# What the build and the tests need from Dalamud, for a PC without it (GitHub's, or yours before the game's first start with
# XIVLauncher). It only adds what's missing and never touches a Dalamud that is there.
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$root = Join-Path $env:APPDATA 'XIVLauncher'

function Get-File($url, $to) {
    curl.exe -fsSL --retry 4 --retry-all-errors --max-time 300 -o $to $url
    if ($LASTEXITCODE -ne 0) { throw "Couldn't get $url" }
}

$dev = Join-Path $root 'addon\Hooks\dev'
if (Test-Path (Join-Path $dev 'Dalamud.dll')) { 'Dev files: already there' }
else {
    $zip = Join-Path ([IO.Path]::GetTempPath()) 'aftercore-dalamud.zip'
    Get-File 'https://goatcorp.github.io/dalamud-distrib/latest.zip' $zip
    Expand-Archive $zip $dev -Force
    Remove-Item $zip
    'Dev files: ' + (Get-Item (Join-Path $dev 'Dalamud.dll')).VersionInfo.FileVersion
}

# The window tests draw with Dalamud's own fonts, so that they measure what the game shows.
$fonts = 'UIRes/NotoSansCJKjp-Medium.otf', 'UIRes/FontAwesome710FreeSolid.otf'
if (Get-ChildItem (Join-Path $root 'dalamudAssets\*\UIRes\NotoSansCJKjp-Medium.otf') -ErrorAction SilentlyContinue) { 'Fonts: already there' }
else {
    $list = Join-Path ([IO.Path]::GetTempPath()) 'aftercore-assets.json'
    Get-File 'https://kamori.goats.dev/Dalamud/Asset/Meta' $list
    $meta = Get-Content $list -Raw | ConvertFrom-Json
    Remove-Item $list
    foreach ($name in $fonts) {
        $asset = $meta.assets | Where-Object fileName -eq $name
        if (!$asset) { throw "$name is no longer one of Dalamud's assets" }
        $to = Join-Path $root "dalamudAssets\$($meta.version)\$name"
        New-Item -ItemType Directory -Force (Split-Path $to) | Out-Null
        Get-File $asset.url $to
        if ((Get-FileHash $to -Algorithm SHA1).Hash -ne $asset.hash) { Remove-Item $to; throw "$name isn't what Dalamud's list says it is" }
    }
    "Fonts: assets $($meta.version)"
}
