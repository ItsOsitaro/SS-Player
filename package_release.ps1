<#
.SYNOPSIS
    Packages SS Player into a standalone self-contained release in dist\ and builds
    the Inno Setup installer in dist_installer\SS Player Setup.exe.
#>

$ErrorActionPreference = "Stop"
$projectRoot = $PSScriptRoot
if (-not $projectRoot) { $projectRoot = Get-Location }

Write-Host "═════════════════════════════════════════════════════════════════" -ForegroundColor Cyan
Write-Host "         SS Player — Packaging Self-Contained Release           " -ForegroundColor Cyan
Write-Host "═════════════════════════════════════════════════════════════════" -ForegroundColor Cyan

$distDir = Join-Path $projectRoot "dist"
$distInstallerDir = Join-Path $projectRoot "dist_installer"

# 1. Clean previous dist folders
if (Test-Path $distDir) {
    Write-Host "[1/6] Cleaning existing dist\ folder..." -ForegroundColor Yellow
    Remove-Item -Path $distDir -Recurse -Force
}
New-Item -ItemType Directory -Path $distDir -Force | Out-Null

if (-not (Test-Path $distInstallerDir)) {
    New-Item -ItemType Directory -Path $distInstallerDir -Force | Out-Null
}

# 2. Publish self-contained x64 release
Write-Host "[2/6] Publishing self-contained unpackaged Release (x64)..." -ForegroundColor Yellow
$projFile = Join-Path $projectRoot "SSPlayer.csproj"
& dotnet publish "`"$projFile`"" -c Release -r win-x64 -p:Platform=x64 --self-contained true -o "`"$distDir`""
if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed with exit code $LASTEXITCODE"
}

# 3. Ensure resources.pri and XBF files are in dist
Write-Host "[3/6] Ensuring resources.pri and XAML binary (XBF) files are properly packaged..." -ForegroundColor Yellow

$releaseBin = Join-Path $projectRoot "bin\x64\Release\net8.0-windows10.0.19041.0\win-x64"

# Copy all .xbf files (App.xbf, MainWindow.xbf, Themes\AnitaleTheme.xbf, etc.) preserving relative subfolder paths
Get-ChildItem -Path $releaseBin -Filter "*.xbf" -Recurse | ForEach-Object {
    $relPath = $_.FullName.Substring($releaseBin.Length).TrimStart('\', '/')
    $targetPath = Join-Path $distDir $relPath
    $targetDir = Split-Path -Path $targetPath -Parent
    if (-not (Test-Path $targetDir)) { New-Item -ItemType Directory -Path $targetDir -Force | Out-Null }
    Copy-Item -Path $_.FullName -Destination $targetPath -Force
    Write-Host "  -> Packaged XBF: $relPath" -ForegroundColor Green
}

# Copy all resources*.pri files
Get-ChildItem -Path $releaseBin -Filter "resources*.pri" | ForEach-Object {
    $targetPath = Join-Path $distDir $_.Name
    Copy-Item -Path $_.FullName -Destination $targetPath -Force
}

$priDest = Join-Path $distDir "resources.pri"
if (-not (Test-Path $priDest)) {
    # Generate with makepri.exe if somehow missing
    $makepri = "$env:USERPROFILE\.nuget\packages\microsoft.windows.sdk.buildtools\10.0.26100.1742\bin\10.0.26100.0\x64\makepri.exe"
    if (Test-Path $makepri) {
        $configPath = Join-Path $distDir "priconfig.xml"
        & $makepri createconfig /cf $configPath /dq en-US /o | Out-Null
        & $makepri new /pr $distDir /cf $configPath /of $priDest /in SSPlayer /o | Out-Null
        if (Test-Path $configPath) { Remove-Item $configPath -Force }
        Write-Host "  -> Generated resources.pri via makepri.exe" -ForegroundColor Green
    }
}
if (-not (Test-Path $priDest)) {
    throw "resources.pri missing in dist folder!"
}

# Remove dev debug symbols and createdump.exe from dist to reduce installer size
Get-ChildItem -Path $distDir -Filter "*.pdb" -Recurse | Remove-Item -Force -ErrorAction SilentlyContinue
$createDump = Join-Path $distDir "createdump.exe"
if (Test-Path $createDump) { Remove-Item -Path $createDump -Force -ErrorAction SilentlyContinue }

# Trim unused Windows App SDK localization (.mui) folders to reduce dist and installer size
$keepLocales = @("en-us", "en", "fa-ir", "fa")
$trimmedLocales = 0
Get-ChildItem -Path $distDir -Directory | Where-Object {
    $_.Name -match "^[a-z]{2,3}(-[A-Za-z]{2,4})?(-[A-Za-z]{2})?$" -and ($keepLocales -notcontains $_.Name.ToLowerInvariant())
} | ForEach-Object {
    if (Get-ChildItem -Path $_.FullName -Filter "*.mui" -ErrorAction SilentlyContinue) {
        Remove-Item -Path $_.FullName -Recurse -Force -ErrorAction SilentlyContinue
        $trimmedLocales++
    }
}
if ($trimmedLocales -gt 0) {
    Write-Host "  -> Trimmed $trimmedLocales unused locale directories to slim installer." -ForegroundColor Green
}

# 4. Ensure native dependencies and assets are present
Write-Host "[4/6] Verifying native dependencies & assets in dist\..." -ForegroundColor Yellow
$libmpvSrc = Join-Path $projectRoot "libmpv-2.dll"
$libmpvDest = Join-Path $distDir "libmpv-2.dll"
if (-not (Test-Path $libmpvDest) -and (Test-Path $libmpvSrc)) {
    Copy-Item -Path $libmpvSrc -Destination $libmpvDest -Force
}

$ytdlpSrc = Join-Path $projectRoot "yt-dlp.exe"
$ytdlpDest = Join-Path $distDir "yt-dlp.exe"
if (-not (Test-Path $ytdlpDest) -and (Test-Path $ytdlpSrc)) {
    Copy-Item -Path $ytdlpSrc -Destination $ytdlpDest -Force
}

# Bundle vulkan-1.dll (required by libmpv-2.dll on laptops without Vulkan GPU runtime preinstalled)
$vulkanDest = Join-Path $distDir "vulkan-1.dll"
$vulkanSys = Join-Path $env:SystemRoot "System32\vulkan-1.dll"
if (-not (Test-Path $vulkanDest) -and (Test-Path $vulkanSys)) {
    Copy-Item -Path $vulkanSys -Destination $vulkanDest -Force
    Write-Host "  -> Bundled vulkan-1.dll for libmpv compatibility on clean Windows PCs." -ForegroundColor Green
}

$assetsSrc = Join-Path $projectRoot "assets"
$assetsDest = Join-Path $distDir "assets"
if (-not (Test-Path $assetsDest) -and (Test-Path $assetsSrc)) {
    Copy-Item -Path $assetsSrc -Destination $assetsDest -Recurse -Force
}

# Rename executable to "SS Player.exe" (avoid duplicate exe in dist)
$origExe = Join-Path $distDir "SSPlayer.exe"
$namedExe = Join-Path $distDir "SS Player.exe"
if (Test-Path $origExe) {
    Move-Item -Path $origExe -Destination $namedExe -Force
}

# Clean any stale startup_error.log in dist before sanity check
$distErrorLog = Join-Path $distDir "startup_error.log"
if (Test-Path $distErrorLog) { Remove-Item $distErrorLog -Force }

# Sanity check: Launch SS Player.exe and verify valid HWND
Write-Host "  -> Verifying binary startup and UI handle..." -ForegroundColor Cyan
$testProc = Start-Process -FilePath $namedExe -PassThru
Start-Sleep -Seconds 2
$testHwnd = (Get-Process -Id $testProc.Id).MainWindowHandle
$testFailed = $testProc.HasExited -or ($testHwnd -eq 0) -or (Test-Path $distErrorLog)
Stop-Process -Id $testProc.Id -Force

if ($testFailed) {
    if (Test-Path $distErrorLog) {
        $errText = Get-Content $distErrorLog -Raw
        throw "Binary sanity verification failed with startup error: $errText"
    } else {
        throw "Binary sanity verification failed: Process exited or MainWindowHandle was 0."
    }
}
Write-Host "  -> Verification passed: MainWindowHandle = $testHwnd, 0 errors." -ForegroundColor Green

# 5. Locate Inno Setup Compiler (ISCC.exe)
Write-Host "[5/6] Locating Inno Setup Compiler (ISCC.exe)..." -ForegroundColor Yellow
$isccCandidates = @(
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe",
    "$env:ProgramFiles\Inno Setup 6\ISCC.exe",
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "C:\Program Files\Inno Setup 6\ISCC.exe",
    "C:\Program Files (x86)\Inno Setup 6\ISCC.exe"
)
$isccPath = $isccCandidates | Where-Object { Test-Path $_ } | Select-Object -First 1

if (-not $isccPath) {
    $whereIscc = Get-Command "iscc.exe" -ErrorAction SilentlyContinue
    if ($whereIscc) { $isccPath = $whereIscc.Source }
}

if (-not $isccPath) {
    Write-Warning "ISCC.exe not found! Self-contained dist\ was created, but installer was skipped."
    return
}
Write-Host "  -> Found ISCC at: $isccPath" -ForegroundColor Green

# 6. Compile Inno Setup Script
Write-Host "[6/6] Compiling installer (installer.iss)..." -ForegroundColor Yellow
$issPath = Join-Path $projectRoot "installer.iss"
$isccProc = Start-Process -FilePath $isccPath -ArgumentList "`"$issPath`"" -NoNewWindow -PassThru -Wait
if ($isccProc.ExitCode -ne 0) {
    throw "Inno Setup compilation failed with exit code $($isccProc.ExitCode)"
}

$setupFile = Join-Path $distInstallerDir "SS Player Setup.exe"
if (Test-Path $setupFile) {
    $sizeMb = [math]::Round((Get-Item $setupFile).Length / 1MB, 2)
    Write-Host "`n✔ SUCCESS: Installer created at:" -ForegroundColor Green
    Write-Host "  $setupFile ($sizeMb MB)`n" -ForegroundColor Cyan
} else {
    throw "Expected setup file was not found at $setupFile"
}
