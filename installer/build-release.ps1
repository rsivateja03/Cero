param(
    [string]$SetVersion = "",
    [switch]$SkipInstaller
)

$ErrorActionPreference = "Stop"

$root = Split-Path -Parent $PSScriptRoot
$mediaExtFile = Join-Path $root "src\Cero.Core\Playback\MediaExtensions.cs"
$appCsproj = Join-Path $root "src\Cero.App\Cero.App.csproj"
$coreTestCsproj = Join-Path $root "tests\Cero.Core.Tests\Cero.Core.Tests.csproj"
$platformTestCsproj = Join-Path $root "tests\Cero.Platform.Tests\Cero.Platform.Tests.csproj"
$publishDir = Join-Path $root "publish\Cero"
$issFile = Join-Path $PSScriptRoot "Cero.iss"
$licenseFile = Join-Path $root "LICENSE"
$noticesFile = Join-Path $root "THIRD_PARTY_NOTICES.md"

# 1. Resolve version from -SetVersion or latest Git v* tag (matches MinVer and release.yml)
if ($SetVersion) {
    $version = $SetVersion.Trim().TrimStart('v')
} else {
    $tag = & git -C $root describe --tags --abbrev=0 --match "v*" 2>$null
    if ($LASTEXITCODE -ne 0 -or -not $tag) {
        throw "Could not resolve version from Git tags. Create a vX.Y.Z tag or pass -SetVersion."
    }
    $version = $tag.Trim().TrimStart('v')
}

if ($version -notmatch '^(?<base>\d+\.\d+\.\d+)(?:-[0-9A-Za-z.-]+)?$') {
    throw "Invalid version '$version'. Expected x.y.z or x.y.z-prerelease (e.g. 1.1.0 or 1.1.0-beta.1)."
}
$numericVersion = $Matches['base']

Write-Host "==> Cero version: $version (numeric: $numericVersion)" -ForegroundColor Cyan

# 2. Verify license files exist before building
foreach ($required in @($licenseFile, $noticesFile)) {
    if (-not (Test-Path $required)) {
        throw "Required license file missing: $required"
    }
}

# 3. Verify Cero.iss video extensions match MediaExtensions.Video exactly
$coreSource = Get-Content $mediaExtFile -Raw
$videoBlockMatch = [regex]::Match($coreSource, 'Video\s*\{\s*get;\s*\}\s*=\s*\[(?<items>[^\]]+)\]', [System.Text.RegularExpressions.RegexOptions]::Singleline)
if (-not $videoBlockMatch.Success) {
    throw "Could not parse Video extension list from $mediaExtFile"
}
$coreExts = [regex]::Matches($videoBlockMatch.Groups['items'].Value, '"(\.[a-z0-9]+)"') |
    ForEach-Object { $_.Groups[1].Value.ToLowerInvariant() } |
    Sort-Object -Unique

$issSource = Get-Content $issFile -Raw
$issExts = [regex]::Matches($issSource, 'Software\\Classes\\(\.[a-z0-9]+)\\OpenWithProgids') |
    ForEach-Object { $_.Groups[1].Value.ToLowerInvariant() } |
    Sort-Object -Unique

$diff = Compare-Object $coreExts $issExts
if ($diff) {
    $details = ($diff | ForEach-Object { "$($_.SideIndicator) $($_.InputObject)" }) -join ", "
    throw "Installer extension list does not match MediaExtensions.Video: $details"
}
Write-Host "==> Verified $($coreExts.Count) video extensions match MediaExtensions.Video" -ForegroundColor Green

# 4. Run Core and Platform unit tests (matches release.yml)
Write-Host "==> Running unit tests..." -ForegroundColor Cyan
& dotnet test $coreTestCsproj -c Release -p:Platform=x64
if ($LASTEXITCODE -ne 0) { throw "Core tests failed ($LASTEXITCODE)" }
& dotnet test $platformTestCsproj -c Release -p:Platform=x64
if ($LASTEXITCODE -ne 0) { throw "Platform tests failed ($LASTEXITCODE)" }

# 5. Clean publish output and build Release win-x64 Native AOT
if (Test-Path $publishDir) {
    Remove-Item -Recurse -Force $publishDir
}
Write-Host "==> Publishing Cero $version (Release win-x64 Native AOT)..." -ForegroundColor Cyan
& dotnet publish $appCsproj `
    -c Release -r win-x64 -p:Platform=x64 `
    -p:MinVerVersionOverride=$version `
    -p:IncludeSourceRevisionInInformationalVersion=false `
    -p:DebugType=None -p:DebugSymbols=false -p:StripSymbols=true `
    -o $publishDir
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed ($LASTEXITCODE)" }

foreach ($artifact in @("Cero.exe", "libmpv-2.dll", "LICENSE", "THIRD_PARTY_NOTICES.md")) {
    $artifactPath = Join-Path $publishDir $artifact
    if (-not (Test-Path $artifactPath)) {
        throw "Expected published file missing: $artifactPath"
    }
}

# 6. Compile Inno Setup installer (unless skipped)
if (-not $SkipInstaller) {
    $isccCmd = Get-Command ISCC.exe -ErrorAction SilentlyContinue
    $iscc = @(
        if ($isccCmd) { $isccCmd.Source }
        "$env:LOCALAPPDATA\Programs\Inno Setup 7\ISCC.exe"
        "${env:ProgramFiles(x86)}\Inno Setup 7\ISCC.exe"
        "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
        "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe"
    ) | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1

    if (-not $iscc) {
        throw "ISCC.exe not found. Install Inno Setup or pass -SkipInstaller."
    }

    Write-Host "==> Building installer with Inno Setup..." -ForegroundColor Cyan
    & $iscc "/DMyAppVersion=$version" "/DMyAppNumericVersion=$numericVersion" "/DRepoRoot=$root" "/DPublishDir=$publishDir" $issFile
    if ($LASTEXITCODE -ne 0) { throw "ISCC.exe failed ($LASTEXITCODE)" }

    $outExe = Join-Path $root "installer\out\Cero-Setup-$version-x64.exe"
    if (Test-Path $outExe) {
        $hash = (Get-FileHash $outExe -Algorithm SHA256).Hash
        "$hash  Cero-Setup-$version-x64.exe" | Set-Content "$outExe.sha256"
        Write-Host "==> SHA-256: $hash" -ForegroundColor Green
    }
}

if ($SkipInstaller) {
    Write-Host "==> Publish complete (installer skipped): $publishDir" -ForegroundColor Green
} else {
    Write-Host "==> Done: $root\installer\out\Cero-Setup-$version-x64.exe" -ForegroundColor Green
}
