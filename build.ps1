param(
    [string]$OutputPath = (Join-Path $PSScriptRoot 'MCHostSwitcher.exe')
)

$ErrorActionPreference = 'Stop'
$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $csc)) {
    throw '.NET Framework 4.8 C# compiler not found.'
}

$sources = @()
$sources += Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'src\Core') -Filter '*.cs' -Recurse |
    Sort-Object FullName |
    ForEach-Object { $_.FullName }
$sources += Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'src\App') -Filter '*.cs' -Recurse |
    Sort-Object FullName |
    ForEach-Object { $_.FullName }

$manifestPath = Join-Path $PSScriptRoot 'src\App\app.manifest'
$iconPath = Join-Path $PSScriptRoot 'src\App\app.ico'
$cscArgs = @(
    '/nologo',
    '/codepage:65001',
    '/langversion:5',
    '/target:winexe',
    '/platform:anycpu',
    '/optimize+',
    "/out:$OutputPath",
    '/reference:System.dll',
    '/reference:System.Core.dll',
    '/reference:System.Windows.Forms.dll',
    '/reference:System.Drawing.dll',
    '/reference:System.IO.Compression.dll',
    '/reference:System.IO.Compression.FileSystem.dll'
)
if (Test-Path -LiteralPath $manifestPath) {
    $cscArgs += "/win32manifest:$manifestPath"
}
if (Test-Path -LiteralPath $iconPath) {
    $cscArgs += "/win32icon:$iconPath"
}
$cscArgs += $sources

& $csc $cscArgs

if ($LASTEXITCODE -ne 0) {
    throw "Build failed with exit code $LASTEXITCODE."
}

$size = (Get-Item -LiteralPath $OutputPath).Length
Write-Host ("Built: {0} ({1:N0} bytes)" -f $OutputPath, $size)
