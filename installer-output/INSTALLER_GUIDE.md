# Open Device Toolkit - Installer Guide

The authoritative, user-facing instructions live in [`docs/INSTALL.md`](../docs/INSTALL.md).
This page is the short packaging guide for maintainers.

## Products

| Product | Project | Runtime | Output |
| --- | --- | --- | --- |
| Windows GUI | `src/OpenDeviceToolkit.App` | `net8.0-windows` (WinForms) | `OpenDeviceToolkit.App.exe` |
| Linux CLI | `src/OpenDeviceToolkit.Cli` | `net8.0` | `odt` |
| One-click setup | `src/OpenDeviceToolkit.Setup` | `net8.0` | `OpenDeviceToolkitSetup(.exe)` with the payload embedded |
| Shared libraries | `Core`, `Android`, `Hardware`, `Voice` | `net8.0` | class libraries |

Both products are published self-contained, so end users do not need the .NET
runtime installed. The setup program is also self-contained: the ZIP in
`artifacts/dist` contains one executable and a README.

## Build both packages

```bash
./scripts/build-release.sh
```

This produces:

```text
artifacts/
├── linux-x64/     odt                     (self-contained single file)
└── win-x64/       OpenDeviceToolkit.App.exe (self-contained single file)
```

Options:

* `--framework-dependent` - smaller output, but the target machine needs .NET 8.
* `--skip-windows` / `--skip-linux` - build only one product.

The Windows GUI can be published from Linux or macOS because the script sets
`-p:EnableWindowsTargeting=true`.

## Installing

### Debian / Ubuntu

```bash
./scripts/install-linux.sh              # ~/.local
./scripts/install-linux.sh --prefix /opt/odt
sudo ./scripts/install-linux.sh --udev  # udev rules only
./scripts/install-linux.sh --uninstall
```

The script copies the publish output, links `odt` into `<prefix>/bin`, writes a
desktop launcher, and verifies that the installed binary runs. It never installs
system packages on its own; missing prerequisites are printed as commands for
the user to run.

### Windows 10/11

```powershell
powershell -ExecutionPolicy Bypass -File .\installer-output\install-odt.ps1
```

The installer:

1. queries the GitHub releases API for a Windows x64 ZIP asset,
2. extracts it into the install directory (per-user by default),
3. verifies `OpenDeviceToolkit.App.exe` exists,
4. optionally creates Start Menu/Desktop shortcuts and downloads RP2040 firmware sources,
5. writes `uninstall.bat` and fails loudly (non-zero exit) when no release asset exists.

`-InstallPath "C:\Program Files\OpenDeviceToolkit"` installs system-wide and
requires an elevated PowerShell session.

## CI

`.github/workflows/build.yml` runs two jobs:

* **linux** - builds Core/Android/Hardware/CLI, runs the test suite, publishes
  `artifacts/linux-x64/odt`, smoke-tests `odt --version`, uploads the artifact.
* **windows** - builds the full solution (including the WinForms GUI), runs the
  tests, publishes and verifies `OpenDeviceToolkit.App.exe`, uploads the artifact.

`build-installer.yml` and `build-full-installer.yml` remain the Windows-only
installer/bundled-ADB packaging workflows. Both consume the same projects.

## Firmware

The RP2040 bridge firmware is source-only in this repository. Build it with the
Pico SDK; see `firmware/rp2040-bridge/README.md`. Prebuilt `.uf2` files are not
committed and the installers do not pretend to provide one.

## Safety

* RP2040 GPIO is not 5V tolerant.
* E-Waste Mode allows irreversible operations and requires repeated confirmation.
* Every state-changing device operation passes through `OperationGuard`.
