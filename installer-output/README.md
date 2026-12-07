# Open Device Toolkit - Packaging and Installers

This folder holds the legacy Windows PowerShell installer and packaging notes.

**The primary installer is now the one-click setup program** built by
`scripts/build-installer.sh` into `artifacts/dist/`. It runs on Linux and Windows,
embeds the application payload, adds `odt` to PATH, creates shortcuts, registers an
uninstaller and downloads the speech model. Users only download one ZIP and run one
file inside it. See [`docs/INSTALL.md`](../docs/INSTALL.md).

## Real files in this repository

| File | Purpose |
| --- | --- |
| `scripts/build-release.sh` | Builds the products (`artifacts/linux-x64/odt`, `artifacts/win-x64/OpenDeviceToolkit.App.exe`, `artifacts/win-cli-x64/odt.exe`) and both one-click installers. |
| `scripts/build-installer.sh` | Assembles a payload, embeds it in `OpenDeviceToolkit.Setup`, and writes `artifacts/dist/OpenDeviceToolkit-<version>-<platform>-Setup.zip`. |
| `scripts/install-linux.sh` | Manual/source install of the published CLI into `~/.local` (or `--prefix`), links `odt`, adds a launcher, optional udev rules. |
| `installer-output/install-odt.ps1` | Legacy Windows installer: downloads a release ZIP, extracts, verifies, creates shortcuts and an uninstaller. |
| `docs/INSTALL.md` | User-facing install guide for Debian/Ubuntu and Windows 11. |

## Windows

```powershell
# From the repository root, with the .NET 8 SDK installed:
dotnet publish src\OpenDeviceToolkit.App\OpenDeviceToolkit.App.csproj `
    -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o artifacts\win-x64

# Or install a published release:
powershell -ExecutionPolicy Bypass -File .\installer-output\install-odt.ps1
```

The published Windows build is self-contained; no separate .NET runtime is needed.
The installer refuses to claim success if no release asset exists - it points at
GitHub Actions artifacts or a local build instead.

## Linux

```bash
./scripts/build-release.sh --skip-windows
./scripts/install-linux.sh
sudo ./scripts/install-linux.sh --udev   # USB access for Android / RP2040
```

The desktop GUI is Windows-only; Linux uses the `odt` CLI built from the same
Core/Android/Hardware libraries.

## RP2040 bridge firmware

Firmware sources live in `firmware/rp2040-bridge/`. They are **not** prebuilt in
this repository. Build them with the Raspberry Pi Pico SDK:

```bash
git clone https://github.com/raspberrypi/pico-sdk
export PICO_SDK_PATH="$PWD/pico-sdk"
cmake -S firmware/rp2040-bridge -B firmware/rp2040-bridge/build
cmake --build firmware/rp2040-bridge/build
```

Then hold BOOTSEL, plug the Pico in, and copy the generated `.uf2` onto the
`RPI-RP2` drive.

## Notes

- The GUI is unsigned, so Windows SmartScreen may warn. Verify the download source.
- RP2040 GPIO is **not** 5V tolerant. Check target voltages before connecting anything.
- E-Waste Mode permits irreversible operations and requires repeated confirmation.
