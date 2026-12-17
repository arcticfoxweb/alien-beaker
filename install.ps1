# Alien Browser Installer for Windows (x64)
# Usage: irm https://raw.githubusercontent.com/arcticfoxweb/alien-browser/main/install.ps1 | iex
# Optional env: $env:ALIEN_BROWSER_VERSION = "v0.2.0"
$ErrorActionPreference = "Stop"

$Repo = "arcticfoxweb/alien-browser"
$SignerId = "release@alien-beaker"
$SignNamespace = "alien-beaker-release"
$PinnedPubKey = "release@alien-beaker ssh-ed25519 AAAAC3NzaC1lZDI1NTE5AAAAICluZO6gQVosjhHyltSH49l+uy5MDYyuOh/XtuNC1R1B"
$Asset = "alien-browser-win-x64.zip"

$Version = if ($env:ALIEN_BROWSER_VERSION) { $env:ALIEN_BROWSER_VERSION } else { "latest" }
$BaseUrl = if ($Version -eq "latest") {
    "https://github.com/$Repo/releases/latest/download"
} else {
    "https://github.com/$Repo/releases/download/$Version"
}

$InstallDir = if ($env:ALIEN_BROWSER_INSTALL_DIR) {
    $env:ALIEN_BROWSER_INSTALL_DIR
} else {
    Join-Path $env:LOCALAPPDATA "AlienBrowser"
}
$ShimDir = Join-Path $InstallDir "shims"

$TmpDir = Join-Path ([System.IO.Path]::GetTempPath()) ("alien-browser-install-" + [Guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Path $TmpDir -Force | Out-Null

try {
    $ZipPath = Join-Path $TmpDir $Asset
    $SumsPath = Join-Path $TmpDir "SHA256SUMS.txt"
    $SigPath = Join-Path $TmpDir "SHA256SUMS.txt.sig"

    Write-Host "[alien-browser] Downloading $Asset ($Version)..." -ForegroundColor Cyan
    Invoke-WebRequest -Uri "$BaseUrl/$Asset" -OutFile $ZipPath -UseBasicParsing
    Invoke-WebRequest -Uri "$BaseUrl/SHA256SUMS.txt" -OutFile $SumsPath -UseBasicParsing
    Invoke-WebRequest -Uri "$BaseUrl/SHA256SUMS.txt.sig" -OutFile $SigPath -UseBasicParsing

    # 1. Verify Ed25519 signature over SHA256SUMS.txt against pinned key (Windows built-in OpenSSH)
    $SshKeygen = Get-Command ssh-keygen.exe -ErrorAction SilentlyContinue
    if ($SshKeygen) {
        $AllowedSigners = Join-Path $TmpDir "allowed_signers"
        [System.IO.File]::WriteAllText($AllowedSigners, "$PinnedPubKey`n", [System.Text.UTF8Encoding]::new($false))
        Write-Host "[alien-browser] Verifying Ed25519 release signature..." -ForegroundColor Cyan
        $psi = New-Object System.Diagnostics.ProcessStartInfo
        $psi.FileName = $SshKeygen.Source
        $psi.Arguments = "-Y verify -f `"$AllowedSigners`" -I `"$SignerId`" -n `"$SignNamespace`" -s `"$SigPath`""
        $psi.RedirectStandardInput = $true
        $psi.RedirectStandardOutput = $true
        $psi.RedirectStandardError = $true
        $psi.UseShellExecute = $false
        $proc = [System.Diagnostics.Process]::Start($psi)
        $rawSums = [System.IO.File]::ReadAllBytes($SumsPath)
        $proc.StandardInput.BaseStream.Write($rawSums, 0, $rawSums.Length)
        $proc.StandardInput.Close()
        $proc.WaitForExit()
        if ($proc.ExitCode -ne 0) {
            $err = $proc.StandardError.ReadToEnd()
            throw "[FAIL] Ed25519 signature verification FAILED for SHA256SUMS.txt! $err"
        }
        Write-Host "[OK] Ed25519 signature verified ($SignerId)." -ForegroundColor Green
    } else {
        Write-Warning "ssh-keygen.exe not found; skipping Ed25519 check (verifying SHA-256 digest only)."
    }

    # 2. Verify SHA-256 digest fail-closed
    $ExpectedSha = $null
    foreach ($line in Get-Content $SumsPath) {
        if ($line -match '^\s*([0-9a-fA-F]{64})\s+\*?(.+?)\s*$') {
            if ($Matches[2] -eq $Asset) {
                $ExpectedSha = $Matches[1].ToLowerInvariant()
                break
            }
        }
    }
    if (-not $ExpectedSha) {
        throw "[FAIL] $Asset missing from SHA256SUMS.txt! Aborting."
    }

    $ActualSha = (Get-FileHash -Path $ZipPath -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($ActualSha -ne $ExpectedSha) {
        throw "[FAIL] SHA-256 mismatch for $Asset! expected=$ExpectedSha actual=$ActualSha"
    }
    Write-Host "[OK] SHA-256 verified ($ActualSha)." -ForegroundColor Green

    # 3. Extract cleanly into %LOCALAPPDATA%\AlienBrowser
    if (Test-Path $InstallDir) {
        Remove-Item -Recurse -Force $InstallDir
    }
    New-Item -ItemType Directory -Path $InstallDir -Force | Out-Null
    Expand-Archive -Path $ZipPath -DestinationPath $InstallDir -Force

    New-Item -ItemType Directory -Path $ShimDir -Force | Out-Null
    Set-Content -Path (Join-Path $ShimDir "alien-browser.cmd") -Encoding ASCII -Value @"
@echo off
set "ALIEN_BROWSER_ROOT=$InstallDir"
start "" "$InstallDir\AlienBrowser.exe" %*
"@
    Set-Content -Path (Join-Path $ShimDir "alien-browser-mcp.cmd") -Encoding ASCII -Value @"
@echo off
pushd "$InstallDir"
"$InstallDir\alien-browser-mcp.exe" --call xa-cli-main %*
popd
"@

    # Add shim dir to User PATH idempotently
    $UserPath = [Environment]::GetEnvironmentVariable("Path", "User")
    if (-not $UserPath) { $UserPath = "" }
    $Parts = $UserPath.Split(';', [System.StringSplitOptions]::RemoveEmptyEntries)
    if ($Parts -notcontains $ShimDir) {
        $NewPath = if ($UserPath.Length -gt 0) { "$UserPath;$ShimDir" } else { $ShimDir }
        [Environment]::SetEnvironmentVariable("Path", $NewPath, "User")
        $env:Path = "$env:Path;$ShimDir"
    }

    # Install portable Agent Skill Pack for local AI agents (%USERPROFILE%\.agents\skills\alien-browser)
    $SkillSrc = Join-Path $InstallDir "skills\alien-browser"
    $SkillDst = Join-Path $env:USERPROFILE ".agents\skills\alien-browser"
    if (Test-Path $SkillSrc) {
        if (Test-Path $SkillDst) { Remove-Item -Recurse -Force $SkillDst }
        New-Item -ItemType Directory -Path (Split-Path $SkillDst -Parent) -Force | Out-Null
        Copy-Item -Recurse -Force $SkillSrc $SkillDst
    }

    Write-Host ""
    Write-Host "[OK] Alien Browser installed to: $InstallDir" -ForegroundColor Green
    Write-Host "     Launch GUI:  alien-browser" -ForegroundColor White
    Write-Host "     MCP Server:  alien-browser-mcp" -ForegroundColor White
    Write-Host "     Agent Skill: $SkillDst\SKILL.md" -ForegroundColor White
    Write-Host "     Note: For live in-app wasm32 compilation on Windows, WSL2 is auto-detected via bin\alien-wasm.cmd." -ForegroundColor DarkGray
}
finally {
    if (Test-Path $TmpDir) {
        Remove-Item -Recurse -Force $TmpDir -ErrorAction SilentlyContinue
    }
}
