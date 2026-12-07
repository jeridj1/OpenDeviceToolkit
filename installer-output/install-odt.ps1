<#
.SYNOPSIS
    Open Device Toolkit - Windows 10/11 installer.

.DESCRIPTION
    Installs the Open Device Toolkit desktop workbench (OpenDeviceToolkit.App.exe)
    from a published GitHub release.

    What this script does:
      1. Locates the latest release asset named OpenDeviceToolkit-*-win-x64.zip
         (or OpenDeviceToolkit-win-x64.zip).
      2. Extracts it into the install directory.
      3. Verifies that OpenDeviceToolkit.App.exe exists.
      4. Optionally creates Start Menu and Desktop shortcuts and an uninstaller.
      5. Optionally downloads the RP2040 bridge firmware sources.

    The published Windows build is self-contained: it does not need a separate
    .NET runtime installation. If no usable release asset exists, the script
    tells you how to build from source instead of guessing a URL.

.PARAMETER InstallPath
    Installation directory. Defaults to a per-user location so that the script
    does not require Administrator rights:
        %LOCALAPPDATA%\Programs\OpenDeviceToolkit
    Pass -InstallPath "C:\Program Files\OpenDeviceToolkit" to install system-wide
    (run PowerShell as Administrator in that case).

.PARAMETER Silent
    Do not prompt. Also creates the Desktop shortcut and removes the install
    directory on -Uninstall without asking.

.PARAMETER NoShortcuts
    Do not create Start Menu or Desktop shortcuts.

.PARAMETER IncludeFirmware
    Also download the RP2040 bridge firmware sources into the install folder.
    Firmware downloads are best-effort; a failure does not fail the install.

.PARAMETER SkipDotNet
    Accepted for compatibility. The published build is self-contained, so this
    script never installs a .NET runtime.

.PARAMETER Uninstall
    Remove shortcuts and (after confirmation) the install directory. Workspace
    data in your Documents folder is never deleted.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File .\install-odt.ps1

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File .\install-odt.ps1 -Silent -IncludeFirmware

.NOTES
    Version: 0.7
    Project: https://github.com/jeridj1/OpenDeviceToolkit
#>

#Requires -Version 5.1
[CmdletBinding()]
param(
    [string]$InstallPath = (Join-Path $env:LOCALAPPDATA 'Programs\OpenDeviceToolkit'),
    [switch]$Silent,
    [switch]$NoShortcuts,
    [switch]$IncludeFirmware,
    [switch]$SkipDotNet,
    [switch]$Uninstall
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2.0

$ScriptVersion = '0.7'
$RepoSlug = 'jeridj1/OpenDeviceToolkit'
$RepoUrl = "https://github.com/$RepoSlug"
$ReleaseApi = "https://api.github.com/repos/$RepoSlug/releases/latest"
$RawUrl = "https://raw.githubusercontent.com/$RepoSlug/main"
$ExeName = 'OpenDeviceToolkit.App.exe'

# Windows PowerShell 5.1 does not always enable TLS 1.2 by default.
try {
    [Net.ServicePointManager]::SecurityProtocol =
        [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
} catch {
    Write-Verbose "Could not adjust TLS settings: $($_.Exception.Message)"
}

function Write-Info { param([string]$Text) if (-not $Silent) { Write-Host "  $Text" } }
function Write-Warn { param([string]$Text) Write-Host "  WARNING: $Text" -ForegroundColor Yellow }
function Write-Fail { param([string]$Text) Write-Host "  ERROR: $Text" -ForegroundColor Red }
function Write-Section { param([string]$Text) if (-not $Silent) { Write-Host "`n--- $Text ---" -ForegroundColor Cyan } }

function Stop-WithError {
    param([string]$Message)
    Write-Fail $Message
    if (-not $Silent) { Read-Host 'Press ENTER to exit' | Out-Null }
    exit 1
}

function Get-ShortcutPath {
    param([string]$Kind)
    if ($Kind -eq 'Desktop') {
        return (Join-Path ([Environment]::GetFolderPath('Desktop')) 'Open Device Toolkit.lnk')
    }
    return (Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs\OpenDeviceToolkit\Open Device Toolkit.lnk')
}

function New-OdtShortcut {
    param([string]$LinkPath, [string]$TargetExe, [string]$WorkingDirectory)

    $parent = Split-Path -Parent $LinkPath
    if (-not (Test-Path -LiteralPath $parent)) {
        New-Item -ItemType Directory -Path $parent -Force | Out-Null
    }
    $shell = New-Object -ComObject WScript.Shell
    $shortcut = $shell.CreateShortcut($LinkPath)
    $shortcut.TargetPath = $TargetExe
    $shortcut.WorkingDirectory = $WorkingDirectory
    $shortcut.Description = 'Open Device Toolkit - hardware diagnostics workbench'
    $shortcut.IconLocation = "$TargetExe,0"
    $shortcut.Save()
    Write-Info "Shortcut: $LinkPath"
}

function Remove-OdtShortcuts {
    foreach ($kind in @('StartMenu', 'Desktop')) {
        $path = Get-ShortcutPath -Kind $kind
        if (Test-Path -LiteralPath $path) {
            Remove-Item -LiteralPath $path -Force
            Write-Info "Removed $path"
        }
    }
}

# ---------------------------------------------------------------------------
# Environment checks
# ---------------------------------------------------------------------------

if ([Environment]::OSVersion.Version.Major -lt 10) {
    Stop-WithError "This installer requires Windows 10 or Windows 11 (detected $([Environment]::OSVersion.VersionString))."
}

$IsAdmin = $false
try {
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    $principal = New-Object Security.Principal.WindowsPrincipal($identity)
    $IsAdmin = $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
} catch {
    $IsAdmin = $false
}

if (-not $Silent) {
    Write-Host ''
    Write-Host '  Open Device Toolkit - Windows installer' -ForegroundColor Cyan
    Write-Host "  Version $ScriptVersion" -ForegroundColor Cyan
    Write-Host "  OS: $([Environment]::OSVersion.VersionString)"
    Write-Host "  Install path: $InstallPath"
}

$exePath = Join-Path $InstallPath $ExeName

if ($Uninstall) {
    Write-Section 'Uninstalling'
    Remove-OdtShortcuts
    if (Test-Path -LiteralPath $InstallPath) {
        $answer = 'n'
        if ($Silent) {
            $answer = 'y'
        } else {
            $answer = Read-Host "Delete the program files in '$InstallPath'? Workspace reports and logs are kept. (y/N)"
        }
        if ($answer -match '^(y|yes)$') {
            Remove-Item -LiteralPath $InstallPath -Recurse -Force
            Write-Info "Removed $InstallPath"
        } else {
            Write-Info "Program files left in $InstallPath"
        }
    }
    Write-Info 'Uninstall finished. Your workspace (Documents\OpenDeviceToolkit by default) was not touched.'
    exit 0
}

if ($InstallPath -match '^[A-Za-z]:\\Program Files' -and -not $IsAdmin) {
    Stop-WithError "Installing to Program Files requires Administrator rights. Either re-run PowerShell as Administrator, or omit -InstallPath to use the per-user default."
}

# ---------------------------------------------------------------------------
# Find and download the release
# ---------------------------------------------------------------------------

Write-Section 'Locating the latest release'

$downloadUrl = $null
$releaseName = $null

try {
    $headers = @{
        'User-Agent' = 'ODT-Installer'
        'Accept'     = 'application/vnd.github+json'
    }
    $release = Invoke-RestMethod -Uri $ReleaseApi -Headers $headers -UseBasicParsing
    $assets = @($release.assets)
    $asset = $assets | Where-Object { $_.name -match '(?i)^OpenDeviceToolkit.*win.*x64.*\.zip$' } | Select-Object -First 1
    if ($null -eq $asset) {
        $asset = $assets | Where-Object { $_.name -match '(?i)win.*x64.*\.zip$' } | Select-Object -First 1
    }
    if ($null -ne $asset) {
        $downloadUrl = $asset.browser_download_url
        $releaseName = $release.name
        if ([string]::IsNullOrWhiteSpace($releaseName)) { $releaseName = $release.tag_name }
    } else {
        Write-Warn "Release '$($release.tag_name)' has no Windows x64 ZIP asset."
    }
} catch {
    Write-Warn "Could not query the GitHub releases API: $($_.Exception.Message)"
}

if ([string]::IsNullOrWhiteSpace($downloadUrl)) {
    Write-Fail 'No published Windows release ZIP was found.'
    Write-Host ''
    Write-Host '  Options:'
    Write-Host "    1. Download a build from: $RepoUrl/actions/workflows/build.yml"
    Write-Host "    2. Build it yourself (needs the .NET 8 SDK):"
    Write-Host "         git clone $RepoUrl.git"
    Write-Host '         cd OpenDeviceToolkit'
    Write-Host '         dotnet publish src/OpenDeviceToolkit.App/OpenDeviceToolkit.App.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o publish'
    Write-Host '         then copy the publish folder to this machine and run OpenDeviceToolkit.App.exe'
    Write-Host ''
    Write-Host '  This installer does not download source code and pretend to build it.'
    if (-not $Silent) { Read-Host 'Press ENTER to exit' | Out-Null }
    exit 1
}

$workDir = Join-Path ([System.IO.Path]::GetTempPath()) ("ODT_Install_" + [Guid]::NewGuid().ToString('N'))
$zipPath = Join-Path $workDir 'odt.zip'
New-Item -ItemType Directory -Path $workDir -Force | Out-Null

try {
    Write-Section 'Downloading'
    Write-Info "Release: $releaseName"
    Write-Info "Asset:   $downloadUrl"
    $ProgressPreference = 'SilentlyContinue'
    Invoke-WebRequest -Uri $downloadUrl -OutFile $zipPath -UseBasicParsing

    Write-Section 'Extracting'
    $extractDir = Join-Path $workDir 'extract'
    Expand-Archive -LiteralPath $zipPath -DestinationPath $extractDir -Force

    $foundExe = Get-ChildItem -LiteralPath $extractDir -Filter $ExeName -Recurse -File | Select-Object -First 1
    if ($null -eq $foundExe) {
        Stop-WithError "The downloaded ZIP does not contain $ExeName. Nothing was installed."
    }
    $sourceDir = $foundExe.Directory.FullName

    if (-not (Test-Path -LiteralPath $InstallPath)) {
        New-Item -ItemType Directory -Path $InstallPath -Force | Out-Null
    }

    Write-Section 'Installing files'
    Copy-Item -Path (Join-Path $sourceDir '*') -Destination $InstallPath -Recurse -Force
    Write-Info "Copied application files to $InstallPath"

    if (-not (Test-Path -LiteralPath $exePath)) {
        Stop-WithError "Installation failed: $exePath is missing after copying."
    }
    $exeSize = [math]::Round((Get-Item -LiteralPath $exePath).Length / 1MB, 1)
    Write-Info "Verified $ExeName ($exeSize MB)"

    # --- Optional firmware --------------------------------------------------
    if ($IncludeFirmware) {
        Write-Section 'RP2040 firmware (optional)'
        $firmwareDir = Join-Path $InstallPath 'RP2040-Firmware'
        New-Item -ItemType Directory -Path $firmwareDir -Force | Out-Null
        $firmwareFiles = @('main.c', 'logic_capture.c', 'logic_capture.pio', 'CMakeLists.txt', 'README.md')
        foreach ($file in $firmwareFiles) {
            $target = Join-Path $firmwareDir $file
            try {
                Invoke-WebRequest -Uri "$RawUrl/firmware/rp2040-bridge/$file" -OutFile $target -UseBasicParsing
                Write-Info "  $file"
            } catch {
                Write-Warn "  $file could not be downloaded (continuing)"
            }
        }
        $guide = @'
RP2040 BRIDGE FIRMWARE - QUICK FLASHING GUIDE
============================================

1. Install the Raspberry Pi Pico SDK and an ARM toolchain
   https://github.com/raspberrypi/pico-sdk
   https://developer.arm.com/downloads/-/arm-gnu-toolchain-downloads
2. Set PICO_SDK_PATH and PICO_TOOLCHAIN_PATH.
3. Build:  cmake -B build && cmake --build build
4. Hold BOOTSEL, plug the Pico into USB, release BOOTSEL (an RPI-RP2 drive appears).
5. Copy the generated .uf2 file onto the RPI-RP2 drive.

WARNING: RP2040 GPIO is NOT 5V tolerant. Check target voltages first.
'@
        Set-Content -Path (Join-Path $firmwareDir 'FLASH_ME.txt') -Value $guide -Encoding ASCII
    }

    # --- Shortcuts ----------------------------------------------------------
    if (-not $NoShortcuts) {
        Write-Section 'Shortcuts'
        try {
            New-OdtShortcut -LinkPath (Get-ShortcutPath -Kind 'StartMenu') -TargetExe $exePath -WorkingDirectory $InstallPath
        } catch {
            Write-Warn "Could not create the Start Menu shortcut: $($_.Exception.Message)"
        }

        $createDesktop = $true
        if (-not $Silent) {
            $answer = Read-Host 'Create a Desktop shortcut? (Y/n)'
            if ($answer -match '^(n|no)$') { $createDesktop = $false }
        }
        if ($createDesktop) {
            try {
                New-OdtShortcut -LinkPath (Get-ShortcutPath -Kind 'Desktop') -TargetExe $exePath -WorkingDirectory $InstallPath
            } catch {
                Write-Warn "Could not create the Desktop shortcut: $($_.Exception.Message)"
            }
        }
    }

    # --- Uninstaller and readme --------------------------------------------
    $uninstallBat = @"
@echo off
setlocal
echo Open Device Toolkit - uninstaller
echo ==================================
echo.
set SHORTCUT_DIR=%APPDATA%\Microsoft\Windows\Start Menu\Programs\OpenDeviceToolkit
if exist "%SHORTCUT_DIR%" (
    rmdir "%SHORTCUT_DIR%" /s /q
    echo Removed Start Menu shortcuts
)
set DESKTOP_LINK=%USERPROFILE%\Desktop\Open Device Toolkit.lnk
if exist "%DESKTOP_LINK%" (
    del "%DESKTOP_LINK%" /q
    echo Removed Desktop shortcut
)
echo.
set /p DELETE_FILES=Delete the program files in this folder too? (y/N):
if /i "%DELETE_FILES%"=="y" (
    cd /d "%TEMP%"
    rmdir "$InstallPath" /s /q
    echo Removed program files.
)
echo.
echo Workspace reports, logs, and firmware downloads in your Documents folder were kept.
pause
"@
    Set-Content -Path (Join-Path $InstallPath 'uninstall.bat') -Value $uninstallBat -Encoding ASCII

    $readme = @"
Open Device Toolkit $ScriptVersion
=================================

Installed to: $InstallPath

Start it from the Start Menu, the Desktop shortcut, or by running:
  $exePath

Workspace (reports, logs, backups) defaults to:
  $([Environment]::GetFolderPath('MyDocuments'))\OpenDeviceToolkit
Configuration is stored in:
  $env:APPDATA\OpenDeviceToolkit

Requirements
  - Windows 10 or Windows 11, 64-bit
  - Android tooling (optional): adb / fastboot on PATH or in the workspace Tools folder
  - RP2040 bridge (optional): firmware from the RP2040-Firmware folder or the repository

Uninstall
  Run uninstall.bat in this folder, or:
  powershell -ExecutionPolicy Bypass -File install-odt.ps1 -Uninstall

Project: $RepoUrl
"@
    Set-Content -Path (Join-Path $InstallPath 'README.txt') -Value $readme -Encoding ASCII

    Write-Section 'Verification'
    Write-Info "Executable: $exePath"
    Write-Info 'Installation complete.'
    if (-not $Silent) {
        Write-Host ''
        Write-Host '  Next steps:' -ForegroundColor Cyan
        Write-Host '    1. Start Open Device Toolkit from the Start Menu.'
        Write-Host '    2. Optional: put adb/fastboot on PATH for Android features.'
        Write-Host '    3. Optional: flash the RP2040 bridge firmware for hardware probing.'
        Write-Host ''
        Read-Host 'Press ENTER to exit' | Out-Null
    }
} finally {
    if (Test-Path -LiteralPath $workDir) {
        Remove-Item -LiteralPath $workDir -Recurse -Force -ErrorAction SilentlyContinue
    }
}

exit 0
