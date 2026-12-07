# Open Device Toolkit

**An evidence-first device diagnostics, recovery and hardware-probing workbench.**

Open Device Toolkit (ODT) investigates unfamiliar electronic devices with minimal
operator guidance. It is not a checklist runner: it records evidence, states what
is known and unknown, proposes next steps, and keeps every state-changing action
behind an explicit confirmation gate.

The long-term goal is an adaptable hardware investigator: connect a device, let
ODT map what is available, and give it a goal such as *"figure out how this
controller communicates."* ODT should then plan increasingly informed
investigations instead of requiring the operator to know every chip, protocol and
command in advance.

## What actually works today (v0.9)

ODT is an early but working workbench. Everything below is implemented and
covered by the automated test suite; anything not listed is **not** implemented,
and the application says so rather than pretending.

### Android (Windows and Linux)

- ADB device discovery (`adb devices`) with platform-aware tool discovery
  (workspace `Tools/`, `ANDROID_HOME` / `ANDROID_SDK_ROOT`, common SDK paths, `PATH`)
- Read-only inspection of manufacturer, model, build, security patch, boot state,
  verified-boot state, flash-lock state and active slot
- Deep read-only scan (boot, USB, partition and filesystem probes) with a written report
- Capability analysis and a conservative next-step plan; persistent writes are
  always reported as blocked
- Guarded reboots (system / bootloader / recovery) through `OperationGuard`
- Fastboot device listing, `getvar`, and guarded reboot
- Firmware artifact hashing (SHA-256), size and model validation with explicit
  `Verified` / `Unverified` / mismatch results
- Device reports and diagnostic reports written to the workspace

### USB and hardware

- USB inventory on **Windows** (WMI) and **Linux** (`/sys/bus/usb/devices`), with
  Android/RP2040 device detection
- RP2040 serial bridge support for the ODT firmware's real protocol
  (`HELLO`, `SAFE`, `VOLTAGE`, `SNIFF`, `CAPTURE`), on `COMx` or `/dev/ttyACM*`
- Guided read-only probe workflow: connection guidance, voltage and logic
  observations, evidence-based capability inference, and a pinout database for
  STM32F103, RP2040, ESP32, ATmega328P, Snapdragon 855, nRF52840, SAMD21,
  STM32F407, ESP8266 and CH32V003
- Logic capture model with per-sample timestamps (used by the Windows logic
  analyzer view and the CLI probe)

### Research and AI assist

- Offline research/fingerprinting (always available) and optional online sources
  (GitHub, XDA, Exploit-DB)
- AI assist router with provider fallback (local Ollama, or bring-your-own-key
  Mistral / OpenAI / OpenRouter), strict JSON validation, risk-envelope marking,
  and API keys encrypted at rest (DPAPI on Windows, AES-256-GCM with a user-only
  key file on Linux/macOS)
- AI output is **advisory only**. The router never executes anything.

### Voice and objective intake (no API key required)

- Offline speech-to-text with Whisper.net / whisper.cpp. One 75 MB model
  (`odt voice --setup`), then it works with no account, no key and no network.
- `odt ask "..."` turns your own words into a structured objective: goal kind,
  target hint, constraints, safety class, confidence and the questions still open.
  This parser is deterministic, so it works on old hardware with no model at all.
- `odt plan "..."` turns that objective into honest next steps. It refuses to plan
  around a device it has not identified.
- `odt ask --packet` writes a paste-ready packet for any AI chat you already use,
  and `odt ask --import` validates the reply with the same schema checks as a paid
  provider. Free, no account, nothing sent by ODT.
- `odt pico info|roles|flash` detects a Pico in BOOTSEL mode, verifies a UF2 and
  flashes it. Roles the firmware does not implement are reported as unavailable.

### Photos and a free web AI (no API key)

- `odt photo board-top.jpg board-bottom.jpg --ask "find the debug pads"` opens a
  separate Chrome/Edge/Brave profile that ODT owns, attaches the photos to a free
  web chat you are signed into (Google AI Studio, Gemini, ChatGPT, Copilot or
  Claude), waits for the answer, and saves it with the prompt as evidence.
- Sign in once with `odt webai login --site gemini`. ODT never sees or stores the
  password; it reuses the session stored in its own browser profile.
- No browser, or no account? `odt photo ... --manual` writes a paste-ready packet,
  and `odt photo --import reply.txt` brings the answer back into the report.
- It finds the message box, the Send/Attach controls and the reply through two
  independent routes: per-site CSS selectors first, then Chrome's accessibility
  tree (the roles and names a screen reader uses). A restyle that renames classes
  usually keeps working; a changed flow or an anti-automation check can still stop
  it, and the manual packet is always the fallback.

See [docs/VOICE_AND_FREE_AI.md](docs/VOICE_AND_FREE_AI.md) for model sizes, the
free-AI options and what each one can and cannot do.

### Interfaces

| Platform | Interface | Notes |
| --- | --- | --- |
| Windows 10/11 | `OpenDeviceToolkit.App.exe` | WinForms dashboard, workbench, AI assist, logic analyzer, optional speech |
| Debian / Ubuntu Linux | `odt` | Full command-line workbench (the desktop GUI is Windows-only) |
| Windows | `odt.exe` | Same CLI, useful for scripting and headless use |

Voice input is part of the `odt` CLI on both platforms; typing always works and is
the default. The Windows GUI additionally offers its original keyword-based
speech commands.

## Install

### One-click installer (recommended, both platforms)

1. Download `OpenDeviceToolkit-<version>-linux-x64-Setup.zip` or
   `OpenDeviceToolkit-<version>-windows-x64-Setup.zip` (from `artifacts/dist`, a
   release, or GitHub Actions → `OpenDeviceToolkit-installers`).
2. Unzip it and run the single program inside:
   - Windows: double-click `OpenDeviceToolkitSetup.exe`
   - Linux: `bash install.sh` in a terminal opened in that folder (it is a
     console program, so double-clicking it opens no window at all). If you
     prefer the program directly: `chmod +x OpenDeviceToolkitSetup &&
     ./OpenDeviceToolkitSetup`
3. The wizard installs for the current user, adds `odt` to your PATH, creates
   shortcuts, and downloads the 75 MB speech model. It runs the installed
   `odt --version` before saying it succeeded.
4. Start **Open Device Toolkit** from your applications menu (Linux) or the
   Start Menu (Windows): one window with Photo analysis, Voice & intake,
   Devices, Reports and Settings. The `odt` command remains for scripting.

No administrator rights, API key or paid account is needed. Useful options:
`--silent`, `--dir DIR`, `--no-model`, `--no-path`, `--no-shortcuts`,
`--uninstall`. Everything it changes is recorded and can be removed again.

The sections below are the manual/source-build routes.

### Debian / Ubuntu

```bash
# 1. Prerequisites (Android tools are optional but needed for phone work)
sudo apt update && sudo apt install -y curl unzip adb fastboot

# 2. Get a build (or build it yourself, see below)
./scripts/install-linux.sh --publish-dir ./artifacts/linux-x64

# 3. Run
odt env
odt usb
odt scan
```

`scripts/install-linux.sh` installs into `~/.local`, links `~/.local/bin/odt`,
and can install udev rules for Android/RP2040 access (`--udev`, needs sudo).
See [docs/INSTALL.md](docs/INSTALL.md) for details, including USB permission
troubleshooting.

### Windows 11

```powershell
# Portable: run the published executable
.\OpenDeviceToolkit.App.exe

# Or install with Start Menu / Desktop shortcuts
powershell -ExecutionPolicy Bypass -File .\installer-output\install-odt.ps1
```

The self-contained publish needs no .NET runtime on the target machine. See
[docs/INSTALL.md](docs/INSTALL.md).

## Build from source

Requires the .NET 8 SDK.

```bash
dotnet build OpenDeviceToolkit.sln --configuration Release
dotnet test tests/OpenDeviceToolkit.Tests/OpenDeviceToolkit.Tests.csproj --configuration Release
```

Building the Windows GUI on Linux/macOS requires `-p:EnableWindowsTargeting=true`;
`scripts/build-release.sh` does that and produces both release artifacts:

```bash
./scripts/build-release.sh          # artifacts/linux-x64/odt + artifacts/win-x64/OpenDeviceToolkit.App.exe
```

## Repository layout

```text
src/
  OpenDeviceToolkit.App/       Windows UI (WinForms) + speech
  OpenDeviceToolkit.Cli/       Cross-platform `odt` command-line workbench
  OpenDeviceToolkit.Core/      Config, workspace, tools, USB, firmware, research, AI, camera-free photo bridge
  OpenDeviceToolkit.Android/   ADB/Fastboot providers, operation guard, recovery workflow
  OpenDeviceToolkit.Hardware/  RP2040 bridge, probe workflow, pinout database
  OpenDeviceToolkit.Voice/     Offline speech-to-text (Whisper.net / whisper.cpp)
  OpenDeviceToolkit.Setup/     One-click installer for Linux and Windows
tests/                         xUnit suite (runs on Linux and Windows)
docs/                          Install guide and design notes
firmware/rp2040-bridge/        RP2040 bridge firmware (Pico SDK / CMake)
```

Documentation: [ARCHITECTURE.md](ARCHITECTURE.md), [ROADMAP.md](ROADMAP.md),
[HANDOFF.md](HANDOFF.md), [CHANGELOG.md](CHANGELOG.md),
[docs/INSTALL.md](docs/INSTALL.md).

## Configuration and workspace

- Config file: `%APPDATA%\OpenDeviceToolkit\appsettings.json` (Windows) or
  `$XDG_CONFIG_HOME/opendevicektoolkit/appsettings.json`
  (`~/.config/opendevicektoolkit/appsettings.json`) on Linux. A file shipped next
  to the executable is read as a default but never overwritten.
- Workspace: `D:\OpenDeviceToolkit` when that drive exists on Windows, otherwise
  `Documents\OpenDeviceToolkit`; `~/OpenDeviceToolkit` on Linux. Override with
  `odt config --set-workspace <path>`.

## Known limits (stated, not hidden)

- **The GUI is Windows-only.** Linux support is the `odt` CLI; there is no
  cross-platform desktop UI yet.
- **Web-chat automation is best-effort.** `odt photo` drives a free web UI you are
  signed into. It falls back from CSS selectors to the accessibility tree, so a
  restyle usually survives, but a changed flow or anti-automation check can still
  break it; the manual packet path is the fallback. It is not an API and it does
  not bypass logins or paywalls.
- **No language model is required or bundled.** On a 3–4 GB machine, `tiny.en`
  handles speech and the free web chat handles the heavy reasoning. A local Ollama
  model is optional; sub-1B models are the only sensible choice at that RAM size.
- **The RP2040 firmware implements only** high-impedance GPIO observation, one
  channel of ADC voltage measurement (GPIO26), pin sniffing and PIO logic
  capture. UART/SPI/I2C/SWD/JTAG/CMSIS-DAP/CAN engines are roadmap items; the
  bridge reports them as unavailable rather than faking success.
- **USB-HID transport is not implemented**; the bridge is reached over its USB
  CDC serial port.
- **PCB-level work needs physical connections.** Software cannot discover
  arbitrary wire-to-test-point mappings without fixture hardware.
- **Backups are not automatic.** The recovery workflow states when no backup
  provider is bound instead of claiming a backup exists.
- **The AI assist panel approves and audit-logs recommendations but does not yet
  execute them** on the bridge.

## Safety boundary

ODT is read-only by default. Every state-changing operation passes through
`OperationGuard`, requires an identified target and explicit confirmation, and is
logged. Persistent writes additionally require a verified artifact. E-Waste Mode
is an explicit, double-confirmed authorization for irreversible experiments on
hardware you own and accept losing.

Use ODT only on devices and systems you own or are explicitly authorized to
assess.

## License

License selection is deferred until the project owner chooses one.
