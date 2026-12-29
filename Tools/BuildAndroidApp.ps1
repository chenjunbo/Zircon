# Phase 10: builds the Android client and puts it where the server's patch takes it from (PatchPlatformFolders: android=<Output>).
# Needs the .NET "android" workload and a JDK 17 or 21 (Visual Studio's is used when JAVA_HOME is not set).
#   Tools\BuildAndroidApp.ps1                 the package for phones (arm64)
#   Tools\BuildAndroidApp.ps1 -Abi android-x64   for an emulator on a PC
param([string]$Output = "$PSScriptRoot\..\artifacts\android", [string]$Abi = 'android-arm64')
$ErrorActionPreference = 'Stop'
if (-not $env:JAVA_HOME) {
    $jdk = Get-ChildItem 'C:\Program Files\Android\openjdk' -Directory -ErrorAction SilentlyContinue | Sort-Object Name -Descending | Select-Object -First 1
    if ($jdk) { $env:JAVA_HOME = $jdk.FullName }
}
$project = Join-Path $PSScriptRoot '..\ClientAndroid\ClientAndroid.csproj'
dotnet build $project -c Release -nologo -v q "-p:PhoneAbi=$Abi"
if ($LASTEXITCODE -ne 0) { throw "The Android build failed." }
$apk = Join-Path $PSScriptRoot '..\ClientAndroid\bin\Release\net10.0-android\org.zircon.client-Signed.apk'
New-Item -ItemType Directory -Force $Output | Out-Null
$name = if ($Abi -eq 'android-arm64') { 'Zircon.apk' } else { "Zircon-$Abi.apk" }
Copy-Item $apk (Join-Path $Output $name) -Force
Get-Item (Join-Path $Output $name) | Select-Object FullName, Length
