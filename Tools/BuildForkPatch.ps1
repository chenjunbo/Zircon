# Builds the fork patch: what a client needs on top of the official client to show the Chinese fork's (zircon-legend)
# content. See docs/FORK_ASSETS_zh.md for where every file comes from and why.
#
#   pwsh Tools/BuildForkPatch.ps1 -ForkClient D:\code\ZirconTestData\fork-client -OfficialClient D:\code\ZirconTestData\client-latest -Out D:\code\ZirconTestData\fork-patch
#
# The output folder is laid out like the client folder: copy it over a client (or into the patch folder) as is.
param(
    [Parameter(Mandatory)] [string] $ForkClient,
    [Parameter(Mandatory)] [string] $OfficialClient,
    [Parameter(Mandatory)] [string] $Out
)
$ErrorActionPreference = 'Stop'

if ((Test-Path $Out) -and (Get-ChildItem $Out -Force | Select-Object -First 1)) { throw "Output folder $Out is not empty" }
New-Item -ItemType Directory -Force (Join-Path $Out 'Data'), (Join-Path $Out 'Map') | Out-Null

# 1. The fork's own monster libraries. Official Mon-57/59/60 hold other monsters and Mon-63 is a name official may take,
#    so they are renamed ForkMon-NN (LibraryFile.ForkMon_NN in LibraryCore/Libraries.cs).
foreach ($n in 57, 59, 60, 63) {
    Copy-Item (Join-Path $ForkClient "Data\Mon-$n.Zl") (Join-Path $Out "Data\ForkMon-$n.Zl")
}

# 2. Fallback libraries: the fork's copy of an official library, named ForkX.Zl next to X.Zl. The client draws from it only
#    the images the official X lacks (MirLibrary.Fallback): fork equipment and ground images, minimaps, interface, effects.
foreach ($name in 'Equip', 'Ground', 'MiniMap', 'GameInter', 'CBIcons', 'MonMagicEx26') {
    Copy-Item (Join-Path $ForkClient "Data\$name.Zl") (Join-Path $Out "Data\Fork$name.Zl")
}

# 3. 月河穿山甲 (Yuehe06): no client ever had its art (Mon-31 shape 6); Tools/PangolinArt draws it into ForkMon-31.Zl, the
#    official Mon-31's fallback.
dotnet run --project (Join-Path $PSScriptRoot 'PangolinArt') -- (Join-Path $Out 'Data\ForkMon-31.Zl')
if ($LASTEXITCODE -ne 0) { throw "Tools/PangolinArt failed" }

# 4. Maps the official client does not have, and the fork's changed 15.map (it replaces the official one: the fork
#    database's NPCs and spawns on map 15 are placed for it).
$official = @{}
Get-ChildItem (Join-Path $OfficialClient 'Map') -File | ForEach-Object { $official[$_.Name.ToLowerInvariant()] = $true }
$maps = 0
Get-ChildItem (Join-Path $ForkClient 'Map') -File | Where-Object { -not $official[$_.Name.ToLowerInvariant()] -or $_.Name -ieq '15.map' } | ForEach-Object {
    Copy-Item $_.FullName (Join-Path $Out "Map\$($_.Name)")
    $maps++
}

$size = (Get-ChildItem $Out -Recurse -File | Measure-Object Length -Sum).Sum / 1MB
Write-Output ("Fork patch in {0}: 4 monster libraries, 6 fallback libraries, the drawn pangolin, {1} maps, {2:N0} MB" -f $Out, $maps, $size)
