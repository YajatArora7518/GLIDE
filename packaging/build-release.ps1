#requires -Version 5.1
[CmdletBinding()]
param(
    [string]$Version
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Find-InnoCompiler {
    $programFilesX86 = [Environment]::GetEnvironmentVariable('ProgramFiles(x86)')
    $programFiles64 = [Environment]::GetEnvironmentVariable('ProgramW6432')
    $localAppData = [Environment]::GetFolderPath(
        [Environment+SpecialFolder]::LocalApplicationData
    )

    $installRoots = @(
        $programFilesX86
        $programFiles64
        $env:ProgramFiles
        (Join-Path $localAppData 'Programs')
        $localAppData
    )

    foreach ($root in $installRoots) {
        if ([string]::IsNullOrWhiteSpace($root)) {
            continue
        }

        $candidate = Join-Path $root 'Inno Setup 6\ISCC.exe'
        if (Test-Path -LiteralPath $candidate -PathType Leaf) {
            return $candidate
        }
    }

    $compiler = Get-Command -Name 'ISCC.exe' -CommandType Application `
        -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($null -ne $compiler) {
        return $compiler.Source
    }

    return $null
}

$repoRoot = Split-Path -Parent $PSScriptRoot
$projectPath = Join-Path $repoRoot 'GLIDE\Glide.Windows.csproj'
$skinSource = Join-Path $repoRoot 'GLIDE\Resources\skins'
$iconPath = Join-Path $repoRoot 'GLIDE\Resources\AppIcon.ico'
$installerScript = Join-Path $PSScriptRoot 'Glide.iss'
$artifacts = Join-Path $repoRoot 'artifacts'
$publishDir = Join-Path $artifacts 'staging\win-x64'

if ([string]::IsNullOrWhiteSpace($Version)) {
    [xml]$project = Get-Content -LiteralPath $projectPath -Raw
    $versionNodes = $project.SelectNodes('/Project/PropertyGroup/Version')
    if ($versionNodes.Count -ne 1) {
        throw 'Expected exactly one Version element in Glide.Windows.csproj.'
    }
    $Version = $versionNodes.Item(0).InnerText.Trim()
} else {
    $Version = $Version.Trim().TrimStart('v')
}

if ($Version -notmatch '^[0-9]+(?:\.[0-9]+){2,3}(?:-[0-9A-Za-z.-]+)?(?:\+[0-9A-Za-z.-]+)?$') {
    throw "Unsupported project version: $Version"
}

$zipPath = Join-Path $artifacts "Glide-v$Version-win-x64-portable.zip"
$setupPath = Join-Path $artifacts "Glide-Setup-v$Version-win-x64.exe"
$checksumPath = Join-Path $artifacts 'SHA256SUMS.txt'
$dotnet = Get-Command -Name 'dotnet.exe' -CommandType Application |
    Select-Object -First 1
$iscc = Find-InnoCompiler

if (-not (Test-Path -LiteralPath $iconPath -PathType Leaf)) {
    throw "Missing application icon: $iconPath"
}
if ($null -ne $iscc -and -not (Test-Path -LiteralPath $installerScript -PathType Leaf)) {
    throw "Missing installer script: $installerScript"
}

$skinFiles = @(Get-ChildItem -LiteralPath $skinSource -File -Recurse -Force)
if ($skinFiles.Count -eq 0) {
    throw "No skin files found in $skinSource"
}

New-Item -ItemType Directory -Path $artifacts -Force | Out-Null

# Clear only the dedicated publish directory and this release's outputs.
if (Test-Path -LiteralPath $publishDir) {
    Remove-Item -LiteralPath $publishDir -Recurse -Force
}
foreach ($path in @($zipPath, $setupPath, $checksumPath)) {
    if (Test-Path -LiteralPath $path -PathType Leaf) {
        Remove-Item -LiteralPath $path -Force
    }
}

$publishArgs = @(
    'publish'
    $projectPath
    '--configuration', 'Release'
    '--runtime', 'win-x64'
    '--self-contained', 'true'
    '--output', $publishDir
    "-p:Version=$Version"
    '-p:PublishSingleFile=false'
    '-p:PublishTrimmed=false'
)

Write-Host "Publishing Glide $Version for win-x64"
& $dotnet.Source @publishArgs
if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed with exit code $LASTEXITCODE."
}

$publishedExe = Join-Path $publishDir 'Glide.exe'
if (-not (Test-Path -LiteralPath $publishedExe -PathType Leaf)) {
    throw "Missing published executable: $publishedExe"
}

$publishedSkins = Join-Path $publishDir 'Resources\skins'
foreach ($skin in $skinFiles) {
    $relativePath = $skin.FullName.Substring($skinSource.Length + 1)
    $publishedSkin = Join-Path $publishedSkins $relativePath
    if (-not (Test-Path -LiteralPath $publishedSkin -PathType Leaf)) {
        throw "Missing published skin: $relativePath"
    }

    $sourceHash = (Get-FileHash -LiteralPath $skin.FullName -Algorithm SHA256).Hash
    $publishedHash = (Get-FileHash -LiteralPath $publishedSkin -Algorithm SHA256).Hash
    if ($sourceHash -ne $publishedHash) {
        throw "Published skin differs from source: $relativePath"
    }
}

Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

Write-Host "Creating $zipPath"
[System.IO.Compression.ZipFile]::CreateFromDirectory(
    $publishDir,
    $zipPath,
    [System.IO.Compression.CompressionLevel]::Optimal,
    $false
)

$generatedFiles = @($zipPath)
if ($null -ne $iscc) {
    Write-Host "Compiling installer with $iscc"
    $compilerArgs = @(
        "/DAppVersion=$Version"
        "/O$artifacts"
        $installerScript
    )
    & $iscc @compilerArgs
    if ($LASTEXITCODE -ne 0) {
        throw "ISCC.exe failed with exit code $LASTEXITCODE."
    }
    if (-not (Test-Path -LiteralPath $setupPath -PathType Leaf)) {
        throw "Missing compiled installer: $setupPath"
    }

    $generatedFiles += $setupPath
} else {
    Write-Warning 'Inno Setup 6 ISCC.exe was not found. Created the portable ZIP only.'
}

$checksumLines = foreach ($file in $generatedFiles) {
    $hash = (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash
    '{0}  {1}' -f $hash.ToLowerInvariant(), [System.IO.Path]::GetFileName($file)
}

Set-Content -LiteralPath $checksumPath -Value $checksumLines -Encoding Ascii
Write-Host "Checksums written to $checksumPath"
