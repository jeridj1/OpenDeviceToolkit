# Installing Open Device Toolkit

Open Device Toolkit (ODT) runs on two kinds of machine:

| Platform | Program | Interface |
| --- | --- | --- |
| **Windows 10/11 (x64)** | `OpenDeviceToolkit.App.exe` | Desktop GUI (WinForms workbench, dark dashboard, AI Assist) |
| **Debian / Ubuntu (x64)** | `odt` | Command line (`odt --help`) |

The desktop GUI is **Windows-only**. On Linux the fully supported interface is the `odt` CLI, which uses the same Core / Android / Hardware libraries as the GUI: device inspection, deep read-only scans, reports, fastboot, firmware validation, pinouts, research, AI assist and RP2040 probing all work there.

## One-click installer (recommended)

Both platforms get the same guided setup. It installs for the current user, so no
administrator password is needed.

1. Download the ZIP for your machine:
   * `OpenDeviceToolkit-<version>-windows-x64-Setup.zip`
   * `OpenDeviceToolkit-<version>-linux-x64-Setup.zip`

   These are produced by `./scripts/build-release.sh` in `artifacts/dist`, or
   attached to a release / the CI artifact `OpenDeviceToolkit-installers`.
2. Unzip it. Inside is the setup program, a launcher and a short README.
3. Run it from a terminal:
   * Windows: double-click `OpenDeviceToolkitSetup.exe`
   * Linux: `bash install.sh` (or `chmod +x OpenDeviceToolkitSetup && ./OpenDeviceToolkitSetup`)

   On Linux the setup is a console program: a double-click opens no window, so it
   looks like nothing happened. `install.sh` also restores the executable bit,
   which some archive tools drop when extracting a ZIP.

The wizard:

* copies the programs to `%LOCALAPPDATA%\Programs\OpenDeviceToolkit` (Windows) or
  `~/.local/opt/opendevicektoolkit` (Linux)
* puts `odt` on your PATH (`~/.local/bin/odt` on Linux)
* installs the desktop app to `<install>/desktop` — one Avalonia window for both
  platforms with Photo analysis, Voice & intake, Devices, Reports and Settings
* creates a Start Menu shortcut (Windows) or an application launcher (Linux)
  that starts that desktop app; `odt` stays available for scripting
* registers an uninstaller (Settings → Apps on Windows)
* downloads the 75 MB `tiny.en` speech model with the installed `odt voice --setup`
* creates the workspace and verifies `odt --version` before reporting success

Non-interactive use:

```bash
./OpenDeviceToolkitSetup --silent                    # accept every default
./OpenDeviceToolkitSetup --silent --dir /opt/odt     # custom location (must be writable)
./OpenDeviceToolkitSetup --no-model                  # skip the model download
./OpenDeviceToolkitSetup --no-path --no-shortcuts    # files only
./OpenDeviceToolkitSetup --uninstall                 # remove the program files
./OpenDeviceToolkitSetup --uninstall --purge         # also delete config, models and the default workspace
```

If the model download fails (offline machine), the install still succeeds and prints
the one command to finish later: `odt voice --setup`.

Windows and Linux share the same on-disk behaviour:

* **Workspace** (reports, logs, backups, firmware, tools):
  * Windows: `D:\OpenDeviceToolkit` if `D:` exists, otherwise `%USERPROFILE%\Documents\OpenDeviceToolkit`.
  * Linux: `~/OpenDeviceToolkit`.
* **Configuration** (`appsettings.json` overrides):
  * Windows: `%APPDATA%\OpenDeviceToolkit\appsettings.json`.
  * Linux: `$XDG_CONFIG_HOME/opendevicektoolkit/appsettings.json` (defaults to `~/.config/opendevicektoolkit/appsettings.json`).
  * A file next to the executable is read as a fallback, and the `ODT_CONFIG` environment variable can point at an explicit file.

---

## Manual install: Debian 12 / Ubuntu 22.04+ — `odt` CLI

### 1. Prerequisites

```bash
sudo apt update
sudo apt install -y curl unzip                 # only needed for the download steps you choose
sudo apt install -y adb fastboot               # Android device support (optional but recommended)
```

If `adb`/`fastboot` are not packaged on your release, download Google's platform-tools:

```bash
mkdir -p ~/.local/opt
curl -fsSL https://dl.google.com/android/repository/platform-tools-latest-linux.zip -o /tmp/platform-tools.zip
unzip -q /tmp/platform-tools.zip -d ~/.local/opt
export PATH="$HOME/.local/opt/platform-tools:$PATH"   # add to ~/.bashrc to keep it
adb version
```

ODT also finds tools in `<workspace>/Tools`, `ANDROID_HOME`, `ANDROID_SDK_ROOT`, common SDK locations, and `PATH`.

The .NET 8 runtime is only required for framework-dependent builds. The release build published by `scripts/build-release.sh` is self-contained.

### 2. Build or unpack the program

From a checkout of this repository (needs the .NET 8 SDK):

```bash
./scripts/build-release.sh --skip-windows     # produces artifacts/linux-x64/odt
```

Or use the prebuilt `OpenDeviceToolkit-linux-x64` ZIP from GitHub Actions / a release and unpack it into `artifacts/linux-x64`:

```bash
mkdir -p artifacts/linux-x64
unzip -q OpenDeviceToolkit-linux-x64.zip -d artifacts/linux-x64
```

### 3. Install for the current user

```bash
./scripts/install-linux.sh
```

What it does:

* copies the published files into `~/.local/lib/opendevicektoolkit`
* links `~/.local/bin/odt`
* adds a launcher entry (`~/.local/share/applications/opendevicektoolkit.desktop`) that opens a terminal running `odt --help`
* runs `odt --version` and reports clearly if a runtime is missing
* prints the remaining manual steps (it never installs system packages silently)

Useful options:

```bash
./scripts/install-linux.sh --prefix /opt/odt        # custom prefix
./scripts/install-linux.sh --publish-dir /tmp/odt   # custom publish folder
./scripts/install-linux.sh --no-desktop             # skip the launcher entry
./scripts/install-linux.sh --uninstall              # remove the user install
```

Make sure `~/.local/bin` is on `PATH` (Debian's default `~/.profile` does this when the directory exists):

```bash
export PATH="$HOME/.local/bin:$PATH"
odt --version
```

### 4. USB permissions (udev)

Without udev rules, a normal user cannot open Android devices or an RP2040 serial port.

```bash
sudo ./scripts/install-linux.sh --udev
```

This writes `/etc/udev/rules.d/60-opendevicektoolkit.rules` for common Android vendor IDs and for Raspberry Pi Pico / RP2040 (`2e8a`), then reloads udev. Re-plug the device afterwards. If access still fails, add yourself to `plugdev` and log back in:

```bash
sudo usermod -aG plugdev "$USER"
```

Note: on Debian 12, packages such as `adb` normally install their own udev rules; the ODT rule mainly helps RP2040 boards and vendor-specific Android interfaces.

### 5. First run

```bash
odt workspace --create     # create ~/OpenDeviceToolkit
odt env                    # check OS, workspace, adb, fastboot, USB access
odt usb                    # list USB devices (reads /sys/bus/usb)
odt scan                   # adb devices + inspect the first connected phone
odt pinout                 # chip pinouts and wiring instructions
odt --help                 # authoritative command list for your build
```

Photos, with no API key:

```bash
odt webai login --site gemini           # sign in once in ODT's own browser profile
odt photo board-top.jpg board-bottom.jpg --ask "find the debug pads"
odt photo board.jpg --manual            # no browser/account: write a paste-ready packet
odt photo --import reply.txt            # store an answer you pasted back
```

`odt --help` is the authoritative list for the build you installed; option names in
the examples below match the current CLI.

Typical Android flow:

```bash
odt scan                   # identify the device
odt inspect                # full property dump
odt deep-scan --report     # read-only probes + saved report
odt report                 # write a report into the workspace Reports folder
```

Firmware validation (device-independent):

```bash
odt firmware validate update.zip --sha256 <expected-sha256> --size <bytes> --model <model>
```

Hardware probing:

```bash
odt probe --mock                  # guided probe workflow without hardware
odt probe --port /dev/ttyACM0     # RP2040 bridge over USB serial
```

### 6. Voice and AI (both optional, both free)

```bash
odt voice --setup                 # one 75 MB offline speech model, no account
odt voice --seconds 8 --ask       # speak a goal, get a structured objective
odt ask "repurpose an old controller to drive a mower"   # typing always works
odt ask --packet "identify this board"                   # paste into any AI chat
odt ask --import reply.json                              # validate the reply back
```

Nothing here needs an API key. A local Ollama model is optional. See
[VOICE_AND_FREE_AI.md](VOICE_AND_FREE_AI.md) for model sizes and the trade-offs
on older CPU-only machines.

### 7. Troubleshooting

| Symptom | Cause and fix |
| --- | --- |
| `odt: command not found` | `~/.local/bin` is not on `PATH`; export it or install with `--prefix /usr/local` (as root). |
| `You do not have permission to access /dev/bus/usb/...` | Install the udev rules (`sudo ./scripts/install-linux.sh --udev`), re-plug the device, and check `plugdev` membership. |
| `adb: no permissions (user in plugdev group; are your udev rules wrong?)` | Same as above; also install the distro `adb` package's own rules. |
| `adb devices` lists the phone as `unauthorized` | Unlock the phone and accept the "Allow USB debugging" prompt. |
| `error while loading shared libraries: libicu` | Install ICU: `sudo apt install -y libicu-dev libssl-dev`. |
| `You must install .NET to run this application` | You used a framework-dependent build. Install the runtime: `sudo apt install -y dotnet-runtime-8.0`, or rebuild self-contained. |
| Permission denied opening `/dev/ttyACM0` | udev rules again, or `sudo usermod -aG dialout "$USER"` and log back in. |
| AI assist says no provider configured | Install Ollama locally (no key), or use `odt ask --packet` and paste the reply back, or set an encrypted key with `odt ai key set mistral`. |
| Voice says no speech model | Run `odt voice --setup` once (75 MB), or copy a `ggml-*.bin` into `~/.local/share/opendevicektoolkit/models`. |
| `odt photo` finds no browser | Install Chrome, Chromium, Edge or Brave; or pass `--browser <path>`; or use `--manual`. |
| `odt photo` says the profile is not signed in | Run `odt webai login --site gemini`, sign in once, and retry. The profile is separate from your normal browser. |
| `odt photo` types the prompt but gets no reply | The site changed its layout. Use `--manual` and paste the packet in by hand. |
| `odt voice --seconds` cannot record | Install `alsa-utils` (arecord) on Linux; on Windows install ffmpeg and pass `--device "<microphone name>"`, or use `--file`. |
| Speech model is too slow | Use `tiny.en` (default). `base` is ~2x slower; avoid `small` on old CPUs. |

---

## Manual install: Windows 11 — desktop GUI

### Option A: portable ZIP

1. Download `OpenDeviceToolkit-win-x64.zip` (release or GitHub Actions → `Build` → `OpenDeviceToolkit-win-x64`).
2. Extract it to a folder, e.g. `%LOCALAPPDATA%\Programs\OpenDeviceToolkit`.
3. Run `OpenDeviceToolkit.App.exe`.

The Windows build is self-contained: no .NET runtime installation is required.

### Option B: `install-odt.ps1`

```powershell
# from the downloaded folder
powershell -ExecutionPolicy Bypass -File .\install-odt.ps1
```

Useful parameters:

```powershell
# per-user install (default), no prompts, with optional firmware sources
.\install-odt.ps1 -Silent -IncludeFirmware

# system-wide install (run PowerShell as Administrator)
.\install-odt.ps1 -InstallPath "C:\Program Files\OpenDeviceToolkit"

# remove shortcuts; optionally delete program files
.\install-odt.ps1 -Uninstall
```

### Option C: CLI with offline voice (`win-cli-x64`)

The WinForms GUI keeps its original Windows speech commands. For the same offline
Whisper voice intake Linux gets, use the CLI build:

```powershell
# from a checkout, or copy artifacts\win-cli-x64 from a release build
.\scripts\build-release.sh --skip-linux      # in bash / Git Bash
cd artifacts\win-cli-x64
.\odt.exe voice --setup          # one 75 MB model, no account, no key
.\odt.exe voice --seconds 8 --ask
.\odt.exe ask "identify the chip on this board"
.\odt.exe pico info
```

Recording uses ffmpeg if it is installed (pass `--device "<microphone name>"`), or
`--file` with an existing 16 kHz mono WAV.

The installer:

* asks the GitHub releases API for the latest Windows x64 ZIP and installs it
* verifies `OpenDeviceToolkit.App.exe` actually exists before claiming success
* creates Start Menu and (optionally) Desktop shortcuts and an `uninstall.bat`
* exits non-zero with instructions to build from source when no release asset exists — it does not download source and pretend to build it

**SmartScreen:** the executable is unsigned, so Windows may show "Windows protected your PC". Choose **More info → Run anyway** after verifying where the file came from. On a corporate machine, ask IT before bypassing.

### Building from source on Windows

```powershell
git clone https://github.com/jeridj1/OpenDeviceToolkit.git
cd OpenDeviceToolkit
dotnet build
dotnet test
dotnet publish src\OpenDeviceToolkit.App\OpenDeviceToolkit.App.csproj `
    -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o publish
```

Copy the `publish` folder to the target machine and run `OpenDeviceToolkit.App.exe`.

### Android tooling on Windows

Install Google platform-tools and either:

* add the folder to `PATH`, or
* copy `adb.exe` / `fastboot.exe` into `<workspace>\Tools\platform-tools`, or
* set `adb.customPath` in `%APPDATA%\OpenDeviceToolkit\appsettings.json`.

Enable **USB debugging** on the phone and accept the authorization prompt. Windows may need the vendor USB driver for the device to appear to `adb`.

### Windows troubleshooting

| Symptom | Fix |
| --- | --- |
| App does not start, no message | Run it from PowerShell to see the error: `& "$env:LOCALAPPDATA\Programs\OpenDeviceToolkit\OpenDeviceToolkit.App.exe"`. |
| "ADB was not found" | Install platform-tools and put them on `PATH`, or use the workspace `Tools\platform-tools` folder. |
| Phone shows `unauthorized` | Accept the USB debugging prompt on the phone; revoke and re-authorize USB debugging if needed. |
| Reports/logs location unclear | Open the Workspace card in the dashboard, or check `%USERPROFILE%\Documents\OpenDeviceToolkit\Reports`. |
| Voice mode unavailable | Speech recognition needs a Windows desktop session with an installed speech recognizer; the rest of the app works without it. |
| SmartScreen blocks the app | More info → Run anyway (unsigned build), after confirming the source. |

---

## What works where

| Capability | Windows GUI | Linux `odt` |
| --- | --- | --- |
| ADB discovery, inspection, deep read-only scan | yes | yes |
| Reports / diagnostics written to workspace | yes | yes |
| Fastboot devices and guarded operations | yes | yes |
| Firmware hashing and validation | yes | yes |
| Pinout lookup and wiring instructions | yes | yes |
| Research (GitHub, XDA, Exploit-DB, offline) | yes | yes |
| AI assist (Ollama or bring-your-own-key) | yes | yes |
| RP2040 bridge over USB serial | yes | yes |
| USB inventory via WMI | yes | n/a (reads sysfs instead) |
| Voice intake (Whisper) | no (Windows speech commands only) | yes |
| Photo analysis through a free web AI (no key) | yes | yes |
| Logic analyzer window | yes | no (capture only via CLI) |
