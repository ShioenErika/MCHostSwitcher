param(
    [string]$Version = '1.0.0'
)

$ErrorActionPreference = 'Stop'

$cleanVersion = $Version.TrimStart('v', 'V')
if ([string]::IsNullOrWhiteSpace($cleanVersion)) {
    throw 'Version cannot be empty.'
}

$buildScript = Join-Path $PSScriptRoot 'build.ps1'
$exePath = Join-Path $PSScriptRoot 'MCHostSwitcher.exe'
$readmePath = Join-Path $PSScriptRoot 'README.md'
$licensePath = Join-Path $PSScriptRoot 'LICENSE'
$releaseDir = Join-Path $PSScriptRoot 'release'

Write-Host '=== Building MCHostSwitcher.exe ==='
& $buildScript -OutputPath $exePath
if ($LASTEXITCODE -ne 0) {
    throw "Build failed with exit code $LASTEXITCODE."
}

New-Item -ItemType Directory -Force -Path $releaseDir | Out-Null

$zipName = "MCHostSwitcher-v$cleanVersion-win-anycpu.zip"
$zipPath = Join-Path $releaseDir $zipName
$sumsPath = Join-Path $releaseDir 'SHA256SUMS.txt'

$stageDir = Join-Path ([System.IO.Path]::GetTempPath()) ("MCHostSwitcherRelease_" + [Guid]::NewGuid().ToString('N'))
try {
    New-Item -ItemType Directory -Force -Path $stageDir | Out-Null
    Copy-Item -LiteralPath $exePath -Destination (Join-Path $stageDir 'MCHostSwitcher.exe') -Force
    Copy-Item -LiteralPath $readmePath -Destination (Join-Path $stageDir 'README.md') -Force
    Copy-Item -LiteralPath $licensePath -Destination (Join-Path $stageDir 'LICENSE') -Force

    if (Test-Path -LiteralPath $zipPath) {
        Remove-Item -LiteralPath $zipPath -Force
    }
    Compress-Archive -Path (Join-Path $stageDir '*') -DestinationPath $zipPath -CompressionLevel Optimal
}
finally {
    if (Test-Path -LiteralPath $stageDir) {
        Remove-Item -LiteralPath $stageDir -Recurse -Force
    }
}

$exeHash = (Get-FileHash -LiteralPath $exePath -Algorithm SHA256).Hash.ToLowerInvariant()
$zipHash = (Get-FileHash -LiteralPath $zipPath -Algorithm SHA256).Hash.ToLowerInvariant()
$sumsContent = "$exeHash  MCHostSwitcher.exe`r`n$zipHash  $zipName`r`n"
[System.IO.File]::WriteAllText($sumsPath, $sumsContent, (New-Object System.Text.UTF8Encoding($false)))

$exeSize = (Get-Item -LiteralPath $exePath).Length
$zipSize = (Get-Item -LiteralPath $zipPath).Length

Write-Host ''
Write-Host '=== Release Artifacts Ready ==='
Write-Host ("EXE: {0} ({1:N0} bytes)  SHA256={2}" -f $exePath, $exeSize, $exeHash)
Write-Host ("ZIP: {0} ({1:N0} bytes)  SHA256={2}" -f $zipPath, $zipSize, $zipHash)
Write-Host ("SUM: {0}" -f $sumsPath)
