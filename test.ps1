param(
    [string]$FixturePath = ''
)

$ErrorActionPreference = 'Stop'
$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $csc)) {
    throw '.NET Framework 4.8 C# compiler not found.'
}

$testOutput = Join-Path $PSScriptRoot 'artifacts\tests'
New-Item -ItemType Directory -Force -Path $testOutput | Out-Null

$core = Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'src\Core') -Filter '*.cs' |
    ForEach-Object { $_.FullName }

Write-Host '=== Compiling UnifiedTests ==='
& $csc /nologo /codepage:65001 /target:exe /platform:anycpu `
    "/out:$testOutput\UnifiedTests.exe" `
    /reference:System.dll `
    /reference:System.Core.dll `
    /reference:System.IO.Compression.dll `
    /reference:System.IO.Compression.FileSystem.dll `
    $core `
    (Join-Path $PSScriptRoot 'tests\UnifiedTests.cs')
if ($LASTEXITCODE -ne 0) {
    throw "UnifiedTests build failed with exit code $LASTEXITCODE."
}

Write-Host '=== Running UnifiedTests ==='
& "$testOutput\UnifiedTests.exe"
if ($LASTEXITCODE -ne 0) {
    throw "UnifiedTests failed with exit code $LASTEXITCODE."
}

if ([string]::IsNullOrWhiteSpace($FixturePath)) {
    Write-Host ''
    Write-Host 'SKIP: 未指定 -FixturePath，已跳过可选真实整合包集成测试'
    exit 0
}

if (-not (Test-Path -LiteralPath $FixturePath)) {
    throw "FixturePath does not exist: $FixturePath"
}

Write-Host ''
Write-Host '=== Compiling FixtureIntegrationTests ==='
& $csc /nologo /codepage:65001 /target:exe /platform:anycpu `
    "/out:$testOutput\FixtureIntegrationTests.exe" `
    /reference:System.dll `
    /reference:System.Core.dll `
    /reference:System.IO.Compression.dll `
    /reference:System.IO.Compression.FileSystem.dll `
    $core `
    (Join-Path $PSScriptRoot 'tests\FixtureIntegrationTests.cs')
if ($LASTEXITCODE -ne 0) {
    throw "FixtureIntegrationTests build failed with exit code $LASTEXITCODE."
}

Write-Host '=== Running FixtureIntegrationTests (Read-Only Fixture + Temp Copy) ==='
& "$testOutput\FixtureIntegrationTests.exe" $FixturePath
if ($LASTEXITCODE -ne 0) {
    throw "FixtureIntegrationTests failed with exit code $LASTEXITCODE."
}
