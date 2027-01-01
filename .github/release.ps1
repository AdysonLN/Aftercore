# Puts a tested package up as the release of its version, with its listing (repo.json) next to it. The collection
# https://github.com/AdysonLN/angelsgarden reads that every hour and is what players add in the game.
# A version is released once. A push to main that doesn't raise <Version> in Aftercore.csproj releases nothing and says so.
param([Parameter(Mandatory)] $Package, [Parameter(Mandatory)] $Repository, [Parameter(Mandatory)] $Commit)
$ErrorActionPreference = 'Stop'

function Write-Summary($text) { $text; if ($env:GITHUB_STEP_SUMMARY) { $text | Out-File -Append -Encoding utf8 $env:GITHUB_STEP_SUMMARY } }

$work = Join-Path ([IO.Path]::GetTempPath()) "aftercore-release-$([Guid]::NewGuid())"
New-Item -ItemType Directory $work | Out-Null
Expand-Archive $Package (Join-Path $work 'files')
$plugin = Get-Content (Join-Path $work 'files/Aftercore.json') -Raw -Encoding utf8 | ConvertFrom-Json
$version = $plugin.AssemblyVersion -replace '\.0$'
$tag = "v$version"

$released = gh release list --repo $Repository --limit 1000 --json tagName --jq '.[].tagName'
if ($LASTEXITCODE -ne 0) { throw "Couldn't read the releases" }
if ($released -contains $tag) {
    Write-Summary "Nothing released: $tag is out already. Raise ``<Version>`` in Aftercore.csproj to release what changed since."
    return
}

$zip = Join-Path $work 'Aftercore.zip'
Copy-Item $Package $zip
$link = "https://github.com/$Repository/releases/download/$tag/Aftercore.zip"
foreach ($name in 'DownloadLinkInstall', 'DownloadLinkUpdate', 'DownloadLinkTesting') { $plugin | Add-Member $name $link }
$plugin | Add-Member LastUpdate ([DateTimeOffset]::UtcNow.ToUnixTimeSeconds())
$listing = Join-Path $work 'repo.json'
[IO.File]::WriteAllText($listing, (ConvertTo-Json -InputObject @($plugin) -Depth 5))

$notes = Join-Path $work 'notes.md'
$hash = (Get-FileHash $zip -Algorithm SHA256).Hash
[IO.File]::WriteAllText($notes, "Pre-release. Built and tested by GitHub from $Commit. How to install it: [README](https://github.com/$Repository#install).`n`nSHA-256 of Aftercore.zip: ``$hash```n")
gh release create $tag $zip $listing --repo $Repository --target $Commit --title "Aftercore $version (pre-release)" --notes-file $notes --generate-notes
if ($LASTEXITCODE -ne 0) { throw "The release of $tag failed" }
Write-Summary "Released $tag."
