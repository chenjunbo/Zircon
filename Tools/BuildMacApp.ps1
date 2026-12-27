# P4-7: builds the macOS client as Zircon.app (Apple silicon and Intel) and packs each in a .tar.gz that keeps the
# Unix permissions (a zip made on Windows loses the executable bit). Runs on Windows or macOS with PowerShell 7.
#
#   pwsh Tools/BuildMacApp.ps1 [-Output artifacts/mac] [-Runtimes osx-arm64,osx-x64] [-Version 1.0.0]
#                              [-ClientData D:\client] [-Server 192.168.1.10[:7000]] [-PatchPort 7100]
#
# Launcher-<rid>.tar.gz holds only Launcher.app and FirstRun.command: unpacked into the folder of an earlier package it
# replaces the Launcher and keeps everything else (Launcher.ini included). -LauncherOnly builds just that file.
# Zircon-<rid>.tar.gz holds Zircon.app and Launcher.app (the Launcher updates the client from the server's patch).
# With -Server and -PatchPort it also holds a Launcher.ini whose MacHost is http://server:PatchPort/patch/<rid>/
# (the server's [Patch] PatchHttpPort and PatchPlatformFolders, with <rid>=artifacts/mac/<rid> as the platform folder).
# artifacts/mac/<rid> holds Zircon.app and a copy of Launcher.app, so the server's patch updates the Launcher too: it
# replaces its own files and starts again (Launcher.ini is the player's and is never in the patch).
#
# The game's data is not inside the app: Data, Map, Sound and Zircon.ini sit in the folder that holds Zircon.app
# (the client and the Launcher both use that folder; updating them does not break the app's signature).
# -ClientData also makes Zircon-<rid>-full.tar.gz: a ready-to-play folder "Zircon" with Zircon.app, the Data, Map and
# Sound folders taken from that client folder (plus -Extra folders laid over them, such as the fork patch made by
# Tools/BuildForkPatch.ps1: their Data/Map/Sound files are added, a file with the same name replaces the client's),
# and a Zircon.ini (windowed; with -Server, that server's address). Signing: see docs/ROADMAP_zh.md P4-7 (on the Mac, without an Apple
# developer ID: xattr -cr Zircon.app && codesign --force --deep --sign - Zircon.app).
param(
    [string]$Output = "artifacts/mac",
    [string[]]$Runtimes = @("osx-arm64", "osx-x64"),
    [string]$Configuration = "Release",
    [string]$Version = "1.0.0",
    [string]$ClientData = "",
    [string]$Server = "",
    [string[]]$Extra = @(),
    [int]$PatchPort = 0,
    [switch]$LauncherOnly
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$Output = if ([System.IO.Path]::IsPathRooted($Output)) { [System.IO.Path]::GetFullPath($Output) } else { [System.IO.Path]::GetFullPath((Join-Path $root $Output)) }
New-Item -ItemType Directory -Force $Output | Out-Null

function New-Icns([string]$icoPath, [string]$icnsPath) {
    # icns holding PNG images: 'ic08' 256x256 and 'ic09' 512x512, made from the largest image of the .ico.
    if (-not $IsWindows) { Write-Warning "No icon: making it needs System.Drawing (Windows)."; return $false }
    Add-Type -AssemblyName System.Drawing
    $icon = New-Object System.Drawing.Icon($icoPath, 512, 512)
    $source = $icon.ToBitmap()
    $chunks = New-Object System.Collections.Generic.List[byte[]]
    foreach ($entry in @(@("ic08", 256), @("ic09", 512))) {
        $bitmap = New-Object System.Drawing.Bitmap($entry[1], $entry[1])
        $g = [System.Drawing.Graphics]::FromImage($bitmap)
        $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        $g.DrawImage($source, 0, 0, $entry[1], $entry[1])
        $g.Dispose()
        $ms = New-Object System.IO.MemoryStream
        $bitmap.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
        $bitmap.Dispose()
        $png = $ms.ToArray()
        $chunk = New-Object byte[] (8 + $png.Length)
        [System.Text.Encoding]::ASCII.GetBytes($entry[0]).CopyTo($chunk, 0)
        $len = [System.BitConverter]::GetBytes([int](8 + $png.Length)); [Array]::Reverse($len); $len.CopyTo($chunk, 4)
        $png.CopyTo($chunk, 8)
        $chunks.Add($chunk)
    }
    $source.Dispose(); $icon.Dispose()
    $total = 8; foreach ($c in $chunks) { $total += $c.Length }
    $file = New-Object byte[] $total
    [System.Text.Encoding]::ASCII.GetBytes("icns").CopyTo($file, 0)
    $len = [System.BitConverter]::GetBytes([int]$total); [Array]::Reverse($len); $len.CopyTo($file, 4)
    $at = 8; foreach ($c in $chunks) { $c.CopyTo($file, $at); $at += $c.Length }
    [System.IO.File]::WriteAllBytes($icnsPath, $file)
    return $true
}

$exec = [System.IO.UnixFileMode]"UserRead, UserWrite, UserExecute, GroupRead, GroupExecute, OtherRead, OtherExecute"
$plain = [System.IO.UnixFileMode]"UserRead, UserWrite, GroupRead, OtherRead"

function Add-TarFolder($tar, [string]$folder, [string]$top, $skip = $null) {
    # Entries under "$top/", folders and programs 755 (.app/Contents/MacOS/Zircon, *.dylib), other files 644.
    # $skip: entry names (case-insensitive) left out, because another folder adds them.
    $base = (Get-Item $folder).FullName
    $items = @(Get-Item $folder) + @(Get-ChildItem $folder -Recurse | Sort-Object FullName)
    foreach ($item in $items) {
        $relative = [System.IO.Path]::GetRelativePath($base, $item.FullName).Replace('\', '/')
        $name = if ($relative -eq ".") { "$top/" } else { "$top/$relative" }
        if ($skip -and $skip.Contains($name.TrimEnd('/'))) { continue }
        if ($item.PSIsContainer) {
            $entry = [System.Formats.Tar.PaxTarEntry]::new([System.Formats.Tar.TarEntryType]::Directory, ($name.TrimEnd('/') + "/"))
            $entry.Mode = $exec
            $tar.WriteEntry($entry)
            continue
        }
        $entry = [System.Formats.Tar.PaxTarEntry]::new([System.Formats.Tar.TarEntryType]::RegularFile, $name)
        $isProgram = $name.EndsWith(".app/Contents/MacOS/Zircon") -or $name.EndsWith(".app/Contents/MacOS/Launcher") -or $name.EndsWith(".dylib")
        $entry.Mode = if ($isProgram) { $exec } else { $plain }
        $stream = [System.IO.File]::OpenRead($item.FullName)
        $entry.DataStream = $stream
        $tar.WriteEntry($entry)
        $stream.Dispose()
    }
}

function Add-TarText($tar, [string]$name, [string]$text, [bool]$executable = $false) {
    $entry = [System.Formats.Tar.PaxTarEntry]::new([System.Formats.Tar.TarEntryType]::RegularFile, $name)
    $entry.Mode = if ($executable) { $exec } else { $plain }
    $entry.DataStream = New-Object System.IO.MemoryStream(, [System.Text.Encoding]::UTF8.GetBytes($text))
    $tar.WriteEntry($entry)
}

function Write-Tar([string]$target, [System.IO.Compression.CompressionLevel]$level, [scriptblock]$fill) {
    $file = [System.IO.File]::Create($target)
    $gz = New-Object System.IO.Compression.GZipStream($file, $level)
    $tar = [System.Formats.Tar.TarWriter]::new($gz, [System.Formats.Tar.TarEntryFormat]::Pax, $false)
    try { & $fill $tar } finally { $tar.Dispose(); $gz.Dispose(); $file.Dispose() }
}

$fullData = @()
if ($ClientData) {
    $ClientData = [System.IO.Path]::GetFullPath($ClientData)
    foreach ($folder in @("Data", "Map", "Sound")) {
        $path = Join-Path $ClientData $folder
        if (-not (Test-Path $path -PathType Container)) { throw "$path is missing: -ClientData must be a client folder with Data, Map and Sound." }
        $fullData += , @($path, $folder)
    }
    # -Extra: each folder's Data/Map/Sound go over the client's (files only, under the same names).
    $extraData = @()
    $extraNames = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)
    foreach ($e in $Extra) {
        $e = [System.IO.Path]::GetFullPath($e)
        foreach ($folder in @("Data", "Map", "Sound")) {
            $path = Join-Path $e $folder
            if (-not (Test-Path $path -PathType Container)) { continue }
            foreach ($f in Get-ChildItem $path -Recurse -File) {
                $name = "Zircon/$folder/" + [System.IO.Path]::GetRelativePath($path, $f.FullName).Replace('\', '/')
                if ($extraNames.Add($name)) { $extraData += , @($f.FullName, $name) }
                else { throw "$name is in two -Extra folders" }
            }
        }
    }
    Write-Host "   -Extra: $($extraData.Count) files"
    $ini = "[Graphics]`nFullScreen=False`n"
    if ($Server) {
        $parts = $Server.Split(':')
        $ini = "[Network]`nUseNetworkConfig=True`nIPAddress=$($parts[0])`nPort=$(if ($parts.Length -gt 1) { $parts[1] } else { 7000 })`n" + $ini
    }
}

# Double-clicked once after unpacking: an app built on Windows has no signature, and an Apple silicon Mac does not run it.
# Takes off the download quarantine, signs both apps for this Mac (ad hoc, no Apple account), then opens the Launcher.
# (The Launcher signs Zircon.app again by itself after each update.)
$firstRun = @"
#!/bin/bash
cd "`$(dirname "`$0")" || exit 1
echo "Zircon: preparing the apps for this Mac..."
for app in Zircon.app Launcher.app; do
  if [ -d "`$app" ]; then
    xattr -cr "`$app"
    codesign --force --deep --sign - "`$app" && echo "  `$app ready" || echo "  `$app: signing failed"
  fi
done
chmod +x Zircon.app/Contents/MacOS/Zircon Launcher.app/Contents/MacOS/Launcher 2>/dev/null
[ -d Launcher.app ] && open Launcher.app
"@
$firstRun = $firstRun.Replace("`r`n", "`n")

# The program must be built for the Mac it is packed for (Mach-O 64-bit header: magic, then the CPU type).
function Assert-MachO([string]$file, [string]$rid) {
    $bytes = [System.IO.File]::ReadAllBytes($file)
    $magic = [System.BitConverter]::ToUInt32($bytes, 0)
    $cpu = [System.BitConverter]::ToUInt32($bytes, 4)
    $want = if ($rid -eq "osx-arm64") { 0x0100000C } else { 0x01000007 }
    # 4277009103 = 0xFEEDFACF (written as 0xFEEDFACF, PowerShell reads a negative Int32)
    if ($magic -ne [uint32]4277009103 -or $cpu -ne [uint32]$want) { throw ("{0} is not a {1} program (CPU type 0x{2:X8})" -f $file, $rid, $cpu) }
}

function New-MacApp([string]$project, [string]$rid, [string]$appPath, [string]$executable, [string]$displayName, [string]$identifier, [string]$extraKeys) {
    $publish = Join-Path $Output "publish-$executable-$rid"
    if (Test-Path $publish) { Remove-Item -Recurse -Force $publish }
    $framework = if ($project -like "*Client.csproj") { @("-f", "net10.0") } else { @() }
    # AppendRuntimeIdentifierToOutputPath: the Launcher project turns it off, so its obj folder (and the apphost in it)
    # was shared by every runtime and the osx-x64 Launcher got the osx-arm64 program. Each runtime builds apart.
    dotnet publish $project @framework -c $Configuration -r $rid --self-contained -o $publish -p:Version=$Version -p:AppendRuntimeIdentifierToOutputPath=true
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed for $project $rid" }
    Assert-MachO (Join-Path $publish $executable) $rid
    if (Test-Path $appPath) { Remove-Item -Recurse -Force $appPath }
    $macos = Join-Path $appPath "Contents/MacOS"
    $resources = Join-Path $appPath "Contents/Resources"
    New-Item -ItemType Directory -Force $macos, $resources | Out-Null
    Copy-Item -Recurse (Join-Path $publish "*") $macos
    Get-ChildItem $macos -Recurse -Filter *.pdb | Remove-Item
    Remove-Item -Recurse -Force $publish
    $hasIcon = New-Icns (Join-Path (Split-Path -Parent $project) "Zircon.ico") (Join-Path $resources "$executable.icns")
    $iconLine = if ($hasIcon) { "`n    <key>CFBundleIconFile</key>`n    <string>$executable</string>" } else { "" }
    $plist = @"
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
    <key>CFBundleName</key>
    <string>$executable</string>
    <key>CFBundleDisplayName</key>
    <string>$displayName</string>
    <key>CFBundleIdentifier</key>
    <string>$identifier</string>
    <key>CFBundleExecutable</key>
    <string>$executable</string>$iconLine
    <key>CFBundlePackageType</key>
    <string>APPL</string>
    <key>CFBundleShortVersionString</key>
    <string>$Version</string>
    <key>CFBundleVersion</key>
    <string>$Version</string>
    <key>LSMinimumSystemVersion</key>
    <string>13.0</string>
    <key>NSHighResolutionCapable</key>
    <true/>$extraKeys
</dict>
</plist>
"@
    [System.IO.File]::WriteAllText((Join-Path $appPath "Contents/Info.plist"), $plist.Replace("`r`n", "`n"), (New-Object System.Text.UTF8Encoding($false)))
    [xml]$check = Get-Content -Raw (Join-Path $appPath "Contents/Info.plist")   # fails here if the plist is not valid XML
}

foreach ($rid in $Runtimes) {
    Write-Host "== $rid"
    if (-not $LauncherOnly) {
    # Zircon.app in artifacts/mac/<rid>/ (that folder is the server's patch platform folder); the Launcher is copied there below.
    $app = Join-Path $Output "$rid/Zircon.app"
    New-MacApp (Join-Path $root "Client/Client.csproj") $rid $app "Zircon" "Legend of Mir 3" "org.zircon.client" @"

    <key>LSApplicationCategoryType</key>
    <string>public.app-category.role-playing-games</string>
    <key>NSLocalNetworkUsageDescription</key>
    <string>Connects to the game server on your local network.</string>
"@
    }
    $launcherApp = Join-Path $Output "launcher-$rid/Launcher.app"
    New-MacApp (Join-Path $root "Launcher/Launcher.csproj") $rid $launcherApp "Launcher" "Zircon Launcher" "org.zircon.launcher" @"

    <key>NSLocalNetworkUsageDescription</key>
    <string>Downloads game updates from the server on your local network.</string>
"@
    # A copy in the patch platform folder beside Zircon.app: the server's patch then updates the Launcher as well.
    $patchLauncher = Join-Path $Output "$rid/Launcher.app"
    if (Test-Path $patchLauncher) { Remove-Item -Recurse -Force $patchLauncher }
    New-Item -ItemType Directory -Force (Join-Path $Output $rid) | Out-Null
    Copy-Item -Recurse $launcherApp $patchLauncher
    $launcherTar = Join-Path $Output "Launcher-$rid.tar.gz"
    Write-Tar $launcherTar ([System.IO.Compression.CompressionLevel]::Optimal) {
        param($tar)
        Add-TarFolder $tar $launcherApp "Launcher.app"
        Add-TarText $tar "FirstRun.command" $firstRun $true
    }
    Write-Host "   $launcherTar"
    if ($LauncherOnly) { continue }

    $launcherIni = $null
    if ($Server -and $PatchPort -gt 0) {
        $launcherIni = "[Patcher]`nMacHost=http://$($Server.Split(':')[0]):$PatchPort/patch/$rid/`n[Launcher]`nCheckOnStart=True`n"
    }

    $tarPath = Join-Path $Output "Zircon-$rid.tar.gz"
    Write-Tar $tarPath ([System.IO.Compression.CompressionLevel]::Optimal) {
        param($tar)
        Add-TarFolder $tar $app "Zircon.app"
        Add-TarFolder $tar $launcherApp "Launcher.app"
        if ($launcherIni) { Add-TarText $tar "Launcher.ini" $launcherIni }
        Add-TarText $tar "FirstRun.command" $firstRun $true
    }
    Write-Host "   $app"
    Write-Host "   $tarPath"

    if ($fullData.Count -gt 0) {
        # The game's data is already compressed: pack it fast rather than small.
        $fullPath = Join-Path $Output "Zircon-$rid-full.tar.gz"
        Write-Host "   packing the game data from $ClientData (several GB, takes a few minutes)"
        Write-Tar $fullPath ([System.IO.Compression.CompressionLevel]::Fastest) {
            param($tar)
            Add-TarFolder $tar $app "Zircon/Zircon.app"
            Add-TarFolder $tar $launcherApp "Zircon/Launcher.app"
            if ($launcherIni) { Add-TarText $tar "Zircon/Launcher.ini" $launcherIni }
            Add-TarText $tar "Zircon/FirstRun.command" $firstRun $true
            foreach ($d in $fullData) { Add-TarFolder $tar $d[0] "Zircon/$($d[1])" $extraNames }
            foreach ($x in $extraData) {
                $entry = [System.Formats.Tar.PaxTarEntry]::new([System.Formats.Tar.TarEntryType]::RegularFile, $x[1])
                $entry.Mode = $plain
                $stream = [System.IO.File]::OpenRead($x[0]); $entry.DataStream = $stream; $tar.WriteEntry($entry); $stream.Dispose()
            }
            Add-TarText $tar "Zircon/Zircon.ini" $ini
        }
        Write-Host "   $fullPath"
    }
}
