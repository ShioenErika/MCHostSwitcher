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
& $csc /nologo /codepage:65001 /langversion:5 /target:exe /platform:anycpu `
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

$app = Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'src\App') -Filter '*.cs' |
    Sort-Object FullName |
    ForEach-Object { $_.FullName }

Write-Host ''
Write-Host '=== Compiling V101RegressionTests ==='
& $csc /nologo /codepage:65001 /langversion:5 /target:exe /platform:anycpu /main:V101RegressionTests `
    "/out:$testOutput\V101RegressionTests.exe" `
    /reference:System.dll `
    /reference:System.Core.dll `
    /reference:System.Windows.Forms.dll `
    /reference:System.Drawing.dll `
    /reference:System.IO.Compression.dll `
    /reference:System.IO.Compression.FileSystem.dll `
    $core `
    $app `
    (Join-Path $PSScriptRoot 'tests\V101RegressionTests.cs') `
    (Join-Path $PSScriptRoot 'tests\V110RegressionTests.cs')
if ($LASTEXITCODE -ne 0) {
    throw "V101RegressionTests build failed with exit code $LASTEXITCODE."
}

Write-Host '=== Running V101RegressionTests ==='
& "$testOutput\V101RegressionTests.exe"
if ($LASTEXITCODE -ne 0) {
    throw "V101RegressionTests failed with exit code $LASTEXITCODE."
}

Write-Host ''
Write-Host '=== Compiling Phase1RegressionTests ==='
& $csc /nologo /codepage:65001 /langversion:5 /target:exe /platform:anycpu /main:Phase1RegressionTests `
    "/out:$testOutput\Phase1RegressionTests.exe" `
    /reference:System.dll /reference:System.Core.dll /reference:System.Windows.Forms.dll `
    /reference:System.Drawing.dll /reference:System.IO.Compression.dll /reference:System.IO.Compression.FileSystem.dll `
    $core $app (Join-Path $PSScriptRoot 'tests\Phase1RegressionTests.cs')
if ($LASTEXITCODE -ne 0) { throw "Phase1RegressionTests build failed: $LASTEXITCODE." }

Write-Host '=== Running Phase1RegressionTests ==='
$phaseFixtures = Join-Path (Split-Path -Parent $PSScriptRoot) 'xaero兼容\fixtures'
& "$testOutput\Phase1RegressionTests.exe" $phaseFixtures
if ($LASTEXITCODE -ne 0) { throw "Phase1RegressionTests failed: $LASTEXITCODE." }

Write-Host ''
Write-Host '=== Compiling Phase2RegressionTests ==='
& $csc /nologo /codepage:65001 /langversion:5 /target:exe /platform:anycpu /main:Phase2RegressionTests `
    "/out:$testOutput\Phase2RegressionTests.exe" `
    /reference:System.dll /reference:System.Core.dll /reference:System.Windows.Forms.dll `
    /reference:System.Drawing.dll /reference:System.IO.Compression.dll /reference:System.IO.Compression.FileSystem.dll `
    $core $app (Join-Path $PSScriptRoot 'tests\Phase1RegressionTests.cs') `
    (Join-Path $PSScriptRoot 'tests\Phase2RegressionTests.cs')
if ($LASTEXITCODE -ne 0) { throw "Phase2RegressionTests build failed: $LASTEXITCODE." }

Write-Host '=== Running Phase2RegressionTests ==='
& "$testOutput\Phase2RegressionTests.exe" $phaseFixtures
if ($LASTEXITCODE -ne 0) { throw "Phase2RegressionTests failed: $LASTEXITCODE." }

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
& $csc /nologo /codepage:65001 /langversion:5 /target:exe /platform:anycpu `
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
