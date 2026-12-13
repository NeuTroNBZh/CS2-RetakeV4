param([Parameter(Mandatory = $true)][string]$Version, [switch]$Portable)
$ErrorActionPreference = "Stop"

$root = Split-Path -Parent $PSScriptRoot
& (Join-Path $PSScriptRoot "package-dev.ps1") -Configuration Release -Portable:$Portable
if ($LASTEXITCODE -ne 0) { throw "Packaging failed" }

$staging = Join-Path $root "artifacts/dev"
$release = Join-Path $root "artifacts/release"
if (!$Portable -and (Test-Path $release)) {
    Remove-Item $release -Recurse -Force
}

$suffix = if ($Portable) { "-portable" } else { "" }
New-Item -ItemType Directory -Force $release | Out-Null

$noConfigs = Join-Path $release "RetakeV4-$Version$suffix-no-configs.zip"
Compress-Archive -Path (Join-Path $staging "*") -DestinationPath $noConfigs -Force

$configDir = Join-Path $staging "addons/counterstrikesharp/configs/plugins/RetakeV4"
dotnet run --project (Join-Path $root "tools/RetakeV4.ConfigExporter") -c Release -- $configDir
if ($LASTEXITCODE -ne 0) { throw "Config export failed" }
$full = Join-Path $release "RetakeV4-$Version$suffix.zip"
Compress-Archive -Path (Join-Path $staging "*") -DestinationPath $full -Force

Add-Type -AssemblyName System.IO.Compression.FileSystem
$noConfigEntries = [System.IO.Compression.ZipFile]::OpenRead($noConfigs).Entries.FullName -replace '\\', '/'
$fullEntries = [System.IO.Compression.ZipFile]::OpenRead($full).Entries.FullName -replace '\\', '/'
if ($noConfigEntries | Where-Object { $_ -like "addons/counterstrikesharp/configs/*" }) { throw "The no-configs zip contains configs" }
if (-not ($fullEntries -contains "addons/counterstrikesharp/configs/plugins/RetakeV4/core.json")) { throw "The full zip has no configs" }
if (-not ($fullEntries -contains "addons/counterstrikesharp/shared/RetakeV4.Contracts/RetakeV4.Contracts.dll")) { throw "The zip has no RetakeV4.Contracts" }
if (-not ($fullEntries -contains "addons/counterstrikesharp/plugins/RetakeV4/MaxMind.Db.dll")) { throw "The zip has no MaxMind.Db.dll" }

foreach ($file in @("RetakeV4.dll", "RetakeV4.Domain.dll")) {
    $stream = [System.IO.File]::OpenRead((Join-Path $staging "addons/counterstrikesharp/plugins/RetakeV4/$file"))
    try {
        $headers = [System.Reflection.PortableExecutable.PEReader]::new($stream).PEHeaders
        $nativeSize = $headers.CorHeader.ManagedNativeHeaderDirectory.Size
        if ($Portable) {
            if ($nativeSize -ne 0) {
                throw "$file contains unexpected ReadyToRun code"
            }
            if ($headers.CoffHeader.Machine -ne [System.Reflection.PortableExecutable.Machine]::I386 -or
                ($headers.CorHeader.Flags -band [System.Reflection.PortableExecutable.CorFlags]::Requires32Bit) -or
                -not ($headers.CorHeader.Flags -band [System.Reflection.PortableExecutable.CorFlags]::ILOnly)) {
                throw "$file is not a portable AnyCPU assembly"
            }
        }
        elseif ($nativeSize -le 0) {
            throw "$file is not ReadyToRun compiled"
        }
        Write-Host "PASS Assembly format: $file (Portable=$Portable, NativeHeaderSize=$nativeSize)"
    }
    finally { $stream.Dispose() }
}

$sqlite = Join-Path $staging "addons/counterstrikesharp/plugins/RetakeV4/runtimes/linux-x64/native/libe_sqlite3.so"
$glibc = [regex]::Matches([System.Text.Encoding]::ASCII.GetString([System.IO.File]::ReadAllBytes($sqlite)), "GLIBC_2\.(\d+)") |
    ForEach-Object { [int]$_.Groups[1].Value } | Measure-Object -Maximum
if ($glibc.Maximum -gt 31) { throw "libe_sqlite3.so needs GLIBC_2.$($glibc.Maximum): game hosts with glibc 2.31 could not load it" }

if (!$Portable) {
    $checkDir = Join-Path $root "artifacts/configcheck"
    if (Test-Path $checkDir) { Remove-Item $checkDir -Recurse -Force }
    dotnet publish (Join-Path $root "tools/RetakeV4.ConfigCheck") -c Release -o $checkDir --nologo
    if ($LASTEXITCODE -ne 0) { throw "ConfigCheck publish failed" }
    if (-not (Test-Path (Join-Path $checkDir "lang/fr.json"))) { throw "ConfigCheck has no lang files" }
    Compress-Archive -Path (Join-Path $checkDir "*") -DestinationPath (Join-Path $release "RetakeV4-$Version-configcheck.zip")
}

Write-Host "Release ready: $full, $noConfigs"


# Preserve the existing Linux release and additionally publish portable archives.
if (!$Portable) {
    & $PSCommandPath -Version $Version -Portable
}
