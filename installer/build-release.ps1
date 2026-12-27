param(
    [ValidateSet("auto", "none")]
    [string]$Bump = "auto",
    [string]$SetVersion = "",
    [switch]$SkipInstaller
)

$ErrorActionPreference = "Stop"

$root = Split-Path -Parent $PSScriptRoot
$propsFile = Join-Path $root "Directory.Build.props"
$mediaExtFile = Join-Path $root "src\Cero.Core\Playback\MediaExtensions.cs"
$appCsproj = Join-Path $root "src\Cero.App\Cero.App.csproj"
$testCsproj = Join-Path $root "tests\Cero.Core.Tests\Cero.Core.Tests.csproj"
$publishDir = Join-Path $root "publish\Cero"
$issFile = Join-Path $PSScriptRoot "Cero.iss"

# 1. Read single source of truth version from Directory.Build.props and compute next version (0-9 rollover)
$propsRaw = Get-Content $propsFile -Raw
$versionMatch = [regex]::Match($propsRaw, '<Version>\s*(?<ver>[^<\s]+)\s*</Version>')
if (-not $versionMatch.Success) {
    throw "Could not read <Version> from $propsFile"
}
$currentVersion = $versionMatch.Groups['ver'].Value.Trim()

if ($SetVersion) {
    $nextVersion = $SetVersion.Trim()
    if ($nextVersion -notmatch '^[0-9]\.[0-9]\.[0-9]$') {
        throw "SetVersion must be a.b.c with each digit 0-9 (got '$nextVersion')."
    }
} elseif ($Bump -eq "none") {
    $nextVersion = $currentVersion
} else {
    if ($currentVersion -notmatch '^[0-9]\.[0-9]\.[0-9]$') {
        throw "Directory.Build.props <Version> must be a.b.c with each digit 0-9 for auto-bump (got '$currentVersion')."
    }

    $parts = $currentVersion.Split('.')
    $major = [int]$parts[0]
    $minor = [int]$parts[1]
    $patch = [int]$parts[2]

    $patch++
    if ($patch -gt 9) { $patch = 0; $minor++ }
    if ($minor -gt 9) { $minor = 0; $major++ }
    if ($major -gt 9) { throw "Version cap 9.9.9 reached." }

    $nextVersion = "$major.$minor.$patch"
}

Write-Host "==> Cero version: $currentVersion -> $nextVersion" -ForegroundColor Cyan

# 2. Verify Cero.iss video extensions match MediaExtensions.Video exactly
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

# 3. Verify Core unit tests pass
Write-Host "==> Running Cero.Core.Tests..." -ForegroundColor Cyan
& dotnet test $testCsproj -c Release
if ($LASTEXITCODE -ne 0) { throw "Core tests failed ($LASTEXITCODE)" }

# 4. Clean publish output and build Release win-x64 Native AOT
if (Test-Path $publishDir) {
    Remove-Item -Recurse -Force $publishDir
}
Write-Host "==> Publishing Cero $nextVersion (Release win-x64 Native AOT)..." -ForegroundColor Cyan
& dotnet publish $appCsproj `
    -c Release -r win-x64 -p:Platform=x64 `
    -p:Version=$nextVersion `
    -p:IncludeSourceRevisionInInformationalVersion=false `
    -p:DebugType=None -p:DebugSymbols=false -p:StripSymbols=true `
    -o $publishDir
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed ($LASTEXITCODE)" }

if (-not (Test-Path (Join-Path $publishDir "Cero.exe"))) {
    throw "Expected published binary missing: $publishDir\Cero.exe"
}
if (-not (Test-Path (Join-Path $publishDir "libmpv-2.dll"))) {
    throw "Expected libmpv-2.dll missing from $publishDir"
}

# 5. Compile Inno Setup installer (unless skipped)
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
    & $iscc "/DMyAppVersion=$nextVersion" "/DRepoRoot=$root" "/DPublishDir=$publishDir" $issFile
    if ($LASTEXITCODE -ne 0) { throw "ISCC.exe failed ($LASTEXITCODE)" }
}

# 6. Persist updated version to Directory.Build.props only after the entire pipeline succeeds
if ($nextVersion -ne $currentVersion) {
    $updatedProps = [regex]::Replace(
        $propsRaw,
        '<Version>\s*[^<\s]+\s*</Version>',
        "<Version>$nextVersion</Version>",
        1)
    Set-Content -Path $propsFile -Value $updatedProps -NoNewline
    Write-Host "==> Updated Directory.Build.props to version $nextVersion" -ForegroundColor Green
}

if ($SkipInstaller) {
    Write-Host "==> Publish complete (installer skipped): $publishDir" -ForegroundColor Green
} else {
    Write-Host "==> Done: $root\installer\out\Cero-Setup-$nextVersion-x64.exe" -ForegroundColor Green
}
