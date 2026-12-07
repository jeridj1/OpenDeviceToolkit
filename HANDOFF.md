# Open Device Toolkit Handoff Guide

**Last Updated**: December 2026  
**Branch**: `main`  
**Status**: 0.9 - One-click installers (Windows 11 + Debian/Ubuntu), offline voice intake, photo analysis through a free signed-in web AI, Pico flashing; AI assist and dashboard retained

---

## What This Project Is

**Open Device Toolkit (ODT)** is a Windows-based device diagnostics, firmware, recovery, and electronics workbench. The project has evolved from a simple Android reconnaissance tool into a **comprehensive hardware research platform** with:

- **Automated device discovery and inspection**
- **Online research capabilities** (GitHub, forums, exploit databases)
- **Offline autonomous research** (protocol probing, hypothesis testing)
- **RP2040-based hardware bridge** (universal programmer + logic analyzer)
- **Voice interaction** (hands-free operation)
- **Experimental research engine** (for unknown device access)

---

## 0.7 cross-platform baseline (read this first)

- **Two shells, one core.** `src/OpenDeviceToolkit.App` (WinForms, Windows-only) and `src/OpenDeviceToolkit.Cli` (`odt`, Linux/Windows/macOS) both call Core/Android/Hardware. Add features to the libraries, then expose them in both shells.
- **No Windows assumptions in shared code.** `PlatformPaths` owns config/data directories, workspace default, executable naming and Unix execute bits. `UsbDeviceEnumerator` has a WMI backend (Windows) and a `/sys/bus/usb/devices` backend (Linux). `ToolLocator` understands `ANDROID_HOME`/`ANDROID_SDK_ROOT`, Debian/Ubuntu and macOS SDK locations.
- **Secrets.** AI provider keys use `SecretProtector`: DPAPI on Windows (existing files still decrypt), AES-256-GCM with a 0600 key file under the config directory on Unix. Keys never go in `appsettings.json`, logs, the repository or the CLI command line (`odt ai key set` reads stdin).
- **Configuration.** Loaded from the per-user config directory, then a file next to the executable; saved only to the per-user directory. `ODT_CONFIG` overrides the path.
- **Speech.** Confined to the App project; `SpeechService.IsAvailable` is false when no engine exists and all calls become no-ops.
- **Tests run on Linux and Windows.** `dotnet test tests/OpenDeviceToolkit.Tests/OpenDeviceToolkit.Tests.csproj` (net8.0). Keep them platform-neutral.
- **Release.** `./scripts/build-release.sh` publishes `artifacts/linux-x64/odt` and `artifacts/win-x64/OpenDeviceToolkit.App.exe`; `scripts/install-linux.sh` installs the CLI (plus optional udev rules); `installer-output/install-odt.ps1` installs the GUI on Windows. See `docs/INSTALL.md`.

### Honest capability limits (do not regress these into fake success)

- The RP2040 firmware implements `HELLO`, `SAFE`, `VOLTAGE` (GPIO26 only), `SNIFF` and single-channel `CAPTURE` (1024 words). Protocol engines (UART/SPI/I2C/SWD/JTAG/CMSIS-DAP/1-Wire/CAN) are not in the firmware and must be reported unavailable.
- USB-HID transport is not implemented; the bridge is reached over USB CDC serial.
- Firmware validation with no expectation returns `Unverified`, never `Verified`.
- The recovery workflow has no backup provider bound by default and says so.
- AI approvals are audit-logged only; they do not execute on hardware yet.

## 0.9 additions (read this second)

- **Installer.** `src/OpenDeviceToolkit.Setup` is the only install path users need: one self-contained program per platform, payload embedded, `install.json` records every external change. `scripts/build-installer.sh` assembles payload + setup; `scripts/build-release.sh` builds both by default. The setup downloads the speech model by running the installed `odt voice --setup`, so there is one model catalog (`SpeechModelCatalog`) and it is not duplicated.
- **Voice.** `src/OpenDeviceToolkit.Voice` (Whisper.net, CPU runtime) is referenced by the CLI only. Models are never bundled; `tiny.en` is 75 MB and verified on a modest Linux VM. The Windows GUI keeps its older Windows-only speech commands.
- **Intake.** `Core/Intake/ObjectiveParser` is deterministic and needs no model; `ManualAiBridge` is the paste-back path. Both are covered by tests.
- **Photos.** `Core/Ai/Web` drives the operator's own signed-in free web chat through CDP: `BrowserCatalog`, `BrowserSession` (dedicated profile + DevTools port), `CdpClient`, `WebAiBridge`, `PhotoPrompt`. CLI: `odt photo` and `odt webai`. The manual packet path is always available.
- **Honest boundary for the bridge.** It is browser automation of a free UI, not an API and not a credential store. It does not bypass logins or quotas, selectors can break, and every failure must say so rather than claim a result.
- **Pico.** `odt pico info|roles|flash` discovers a BOOTSEL volume, validates UF2 magic/alignment, copies and re-verifies. Firmware still implements only `HELLO/SAFE/VOLTAGE/SNIFF/CAPTURE`; protocol roles remain roadmap items.
- **Verification commands.** `dotnet test tests/OpenDeviceToolkit.Tests/OpenDeviceToolkit.Tests.csproj -c Release`; `./scripts/build-release.sh`; Linux install/uninstall smoke test is in `.github/workflows/build.yml` under the `installers` job.

---

## Current Implementation State

### Fully Implemented (Alpha 0.1 + 0.2 + Partial 0.6)

#### Core Infrastructure
- **Configuration System**: `AppConfig.cs` with JSON-based settings
  - Workspace paths, ADB configuration, logging, voice, research settings
  - `Config.Current` provides global access
- **Workspace Management**: Configurable root directory, auto-creates subdirectories
- **Tool Discovery**: Enhanced `ToolLocator` with SDK path detection
- **USB Enumeration**: Full WMI-based device detection with driver info
- **Logging**: Structured, timestamped logs with configurable retention

#### Android Reconnaissance
- **ADB Discovery**: Detects connected Android devices
- **Device Inspection**: Reads all device properties via `adb shell getprop`
- **Environment Diagnostics**: Checks ADB, Fastboot, .NET, workspace, USB inventory
- **Deep Read-Only Scan**: Boot, USB, partition, filesystem diagnostics
- **Capability Analysis**: Determines available operations for device
- **Operation Planning**: Generates safe workflows with risk assessment

#### Research Engine
- **Risk Level System**: 5-tier risk classification with confirmation gates
  - `ReadOnly`, `Reversible`, `PersistentWrite`, `PotentialBrick`, `EWasteMode`
  - Extension methods for descriptions, colors, and confirmation requirements
- **Research Sessions**: Tracks hypotheses, tests, results, and progress
- **Research Plans**: Structured workflows for testing hypotheses
- **GitHub Search**: Online exploit/datasheet/code search with confidence scoring
- **XDA Forums Search**: Online forum search for device-specific guides
- **Offline Researcher**: USB VID/PID-based fingerprinting when offline
- **Hypothesis Generation**: Creates testable hypotheses from search results
- **Plan Execution**: Step-by-step testing with user confirmation

#### Voice Interaction
- **Speech Service**: Windows.Speech-based STT and TTS
- **Voice Intent Detector**: 4-layer intent detection (keyword, fuzzy, context, free-form)
- **Command Parser**: Natural language -> structured commands
- **Supported Commands**: ScanDevice, GainAccess, GenerateReport, RebootDevice, Help, Exit, CustomObjective
- **Voice Mode**: Toggle on/off, visual feedback, text fallback
- **Synonym Database**: 100+ synonyms for natural language understanding
- **Clarification Dialog**: Asks "Did you mean?" when uncertain
- **Voice Context**: Remembers device, objective, last action across conversations

#### RP2040 Hardware Bridge
- **Controller Interface**: `IRp2040Controller` with 10 protocol modes (GPIO, UART, SPI, I2C, SWD, JTAG, CMSIS-DAP, LogicAnalyzer, 1-Wire, CAN)
- **Pinout Database**: 10+ known chip configurations (STM32F103, RP2040, ESP32, ESP8266, ATmega328P, Snapdragon 855, nRF52840, SAMD21, STM32F407, CH32V003)
- **Mock Implementation**: For testing without hardware
- **Serial/USB stubs**: Ready for hardware integration (TODOs remain for actual implementation)
- **Factory Pattern**: Automatic controller selection
- **Logic Capture**: Signal capture model with timestamped samples
- **Wiring Instructions**: Step-by-step connection guides for known chips

#### Operation Guard & Safety
- **OperationGuard**: Centralized safety gate for all state-changing operations
- **OperationRisk**: ReadOnly, StateChange, PersistentWrite classification
- **PlannedOperation**: Captures operation details, risk, readiness, preconditions
- **OperationBlockedException**: Thrown when safety preconditions unmet
- **Android Operation Wiring**: Reboot operations funnel through OperationGuard

#### Fastboot Support
- **FastbootManager**: Drives fastboot CLI via CommandRunner
- **FastbootOperationService**: getvar/oem (ReadOnly), reboot (StateChange), flash/erase (PersistentWrite)
- **All operations gated by OperationGuard**

#### Recovery Workflow
- **RecoveryWorkflow**: 6-phase orchestration (identify, detect, validate, backup, guarded operation, verify)
- **IRecoveryOperation**: Injectable interface for mock-testable operations
- **Full UI integration** with phase-by-phase status display

#### Firmware Handling
- **FirmwareArtifactService**: Device-independent firmware acquisition, SHA-256 hashing, validation
- **FirmwareArtifact/FirmwareArtifactSpec**: Artifact model with checksum, size, model match verification
- **ValidationStatus**: Verified, HashMismatch, SizeMismatch, ModelMismatch, Missing

#### Probe Workflow
- **ProbeWorkflow**: Guided connection, observation capture (voltage, logic activity, controller mode)
- **InferCapabilities**: Static method inferring safe operations from observed voltage and known chip pinouts
- **6 unit tests** using MockRp2040Controller (no hardware needed)

#### User Interface
- **MainForm**: Windows Forms with all features integrated
- **Voice Panel**: Hidden by default, appears when voice mode enabled
- **Research Button**: Initiates research workflow
- **RP2040 Button**: Runs guided ProbeWorkflow with connection guidance, observations, capability inference
- **Firmware Button**: Validates firmware artifacts (SHA-256, size, model)
- **Fastboot Button**: Lists devices in fastboot mode via FastbootManager
- **Recovery Workflow Button**: Runs 6-phase end-to-end recovery workflow
- **E-Waste Mode**: Checkbox with visual indicator (red when enabled)
- **Pinout Lookup Dialog**: Search and display chip pinouts from database
- **Logic Analyzer Form**: Graphical waveform display for RP2040 logic capture

---

#### AI Assist Router (Core.Ai)
- **AiRouter**: single analysis entry point (AnalyzeAsync) with provider priority fallback, built from AppConfig.Ai.ProviderPriority
- **Providers**: IAiProvider abstraction; OllamaProvider (local, no key, default http://localhost:11434) and OpenAiCompatibleProvider (BYO-key chat completions for Mistral, OpenAI, OpenRouter)
- **Validation**: AiPrompts builds safety-first prompts with a strict JSON schema; ParseRecommendation rejects unknown modes and risk levels as Malformed and preserves the raw response
- **Envelope**: ApplyEnvelope marks proposed actions above the operator's authorized risk level as BlockedByEnvelope
- **Key storage**: AiKeyStore encrypts provider keys with DPAPI (CurrentUser scope) under %APPDATA%\OpenDeviceToolkit\ai-keys.bin; keys never appear in config files or the repository
- **Deliberate boundary**: no scraping of free web AI tiers; local model or bring-your-own-key only
- **Location**: src/OpenDeviceToolkit.Core/Ai/ with tests under tests/OpenDeviceToolkit.Tests/Ai/

#### Dashboard Shell and Theme (App)
- **DashboardShell**: new dark-mode entry point (Program.cs now runs DashboardShell) with sidebar navigation (Dashboard, AI Assist, Workbench); MainForm remains the Workbench, launched from the sidebar
- **Ui.Theme**: shared dark palette (WindowBack, CardBack, Accent, Success, Warning, Danger), CreateCard factory, and Style helpers for buttons, text boxes, combo boxes, and grids
- **AiAssistPanel**: provider combo, masked key entry stored via DPAPI, model/URL configuration saved through Config.Current, priority reorder, objective and evidence input, envelope combo with double confirmation for E-Waste, risk-colored result cards, Approve writes an audit entry to Reports/ai-assist-audit.log
- **Not yet wired**: Approve does not yet execute anything on the RP2040; that lands with the AI-to-hardware controller milestone

---

## Current Test Device Context

Known from user-provided ADB output:
- Model: LM-V450 (LG V50 ThinQ)
- Carrier variant: LM-V450VM / Verizon
- Android: 12
- Software: V450VM40a
- Kernel: 4.14.190-perf+
- Platform: msmnile (Qualcomm Snapdragon 855 family)
- Hardware: flashlm
- Security patch: 2022-05-01
- A/B slots: yes; active slot previously observed as `_a`
- `ro.boot.flash.locked`: `1`
- `ro.boot.verifiedbootstate`: `green`
- `ro.boot.vbmeta.device_state`: `locked`
- `sys.oem_unlock_allowed`: `0`
- `adb reboot edl`: rebooted normally rather than exposing Qualcomm 9008
- `adb reboot bootloader`: rebooted normally
- `/dev/block/by-name` is readable without root and showed A/B boot-chain partitions

---

## Immediate Implementation Target

### Next Steps (Priority Order)

0. **Port the workbench UI to a cross-platform desktop framework (Avalonia) or add richer CLI workflows**
   - Current Linux support is the `odt` CLI; the GUI is Windows-only. This is the largest remaining gap for Linux users.

1. **Wire approved AI actions to the RP2040 through OperationGuard**
   - Map AiProposedAction.Mode to Rp2040Mode
   - Per-action confirmation dialog; double confirmation for PotentialBrick and above
   - Execute through IRp2040Controller (Mock controller first, then Serial/USB)
   - Full audit logging alongside the existing ai-assist-audit.log

2. **Complete RP2040 hardware communication**
   - SerialRp2040Controller: serial connection, mode switching, pin configuration
   - UsbRp2040Controller: USB HID transport
   - Voltage measurement and complete LogicCapture implementation

3. **Theme the Workbench and migrate features into the dashboard**
   - Apply Ui.Theme to MainForm
   - Move Android, Research, and Voice features into DashboardShell panels

4. **Boot pin-activity monitor and offline protocol decode**
   - Rebuild on LogicCapture (ProtocolDetector was removed in the hardware cleanup)
   - Offline UART, SPI, and JTAG decoding from captured waveforms

5. **Verify the single-file installer output**
   - Confirm build-installer.yml produces a working single-file executable on a clean Windows machine

6. **Update ROADMAP.md**
   - Record the 0.7 milestone entry covering the AI assist router and dashboard shell

---

## Important Constraints (Still Apply)

DO:
- Keep read-only by default
- Require explicit user confirmation for writes
- Log all operations with evidence
- Make evidence traceable
- Use explicit `Unknown` state when uncertain
- Escalate from safe to experimental methods

DO NOT:
- Silently modify devices
- Flash partitions without confirmation
- Assume bootloader unlock paths exist
- Invent firmware compatibility
- Guess when evidence is insufficient
- Perform destructive actions without explicit authorization

Experimental Mode:
- Only enabled when user explicitly checks "E-Waste Mode"
- Requires double confirmation for irreversible actions
- Clearly warns about bricking risk
- Logs all experimental actions
- User accepts full responsibility

---

## Long-Term Ideas (From User Requirements)

### Now Implemented
- **Automatic online search**: GitHub search for exploits/datasheets
- **Voice interaction**: Hands-free operation with speech recognition
- **RP2040 universal programmer**: Interface abstraction with multiple modes
- **E-Waste mode**: Explicit authorization for irreversible experiments
- **Research engine**: Coordinates device investigation

### Next to Implement
- **Offline autonomous research**: When online search fails or is disabled
  - Protocol hypothesis generation
  - Signal analysis and pattern detection
  - Brute-force testing (with user approval)

- **Automatic pinout configuration**: "Tell it what device, it configures RP2040"
  - Chip detection via USB VID/PID
  - Automatic pin mapping from database
  - User confirmation before connecting

- **Closed-loop automation**: "Plug in device, explain goal, it figures out how"
  - Device identification -> objective analysis -> method selection -> execution
  - Progressive escalation from safe to experimental methods
  - User approval gates at each risk level

- **Online research expansion**:
  - Exploit-DB integration
  - Local exploit database
  - Community-contributed knowledge

---

## Continuation Procedure

### Before Making Changes:

1. **Read this file** (HANDOFF.md)
2. **Read `docs/IMPLEMENTATION_PROGRESS.md`** for detailed status
3. **Read `ROADMAP.md`** for planned features
4. **Read `ARCHITECTURE.md`** for design principles
5. **Inspect the source tree** and recent commits in `main`
6. **Test current build** before making changes

### Implementation Status Tracking:

- **Completed tasks**: Mark with [x] in this file and ROADMAP.md
- **New features**: Add to appropriate section with status
- **Bug fixes**: Document in CHANGELOG.md
- **Breaking changes**: Update ARCHITECTURE.md if needed

### Commit Guidelines:

- **Small, focused commits**: One logical change per commit
- **Descriptive messages**: Explain what and why, not just what
- **Reference related files**: Mention which components are affected
- **Test before committing**: Ensure CI passes (or will pass with changes)

---

## Current Test Status

### Working Features (Likely Working)
- [ ] Configuration loading from appsettings.json
- [ ] Workspace directory creation
- [ ] ADB discovery and device inspection
- [ ] Environment diagnostics
- [ ] USB device enumeration
- [ ] Deep read-only scan
- [ ] Voice mode toggle
- [ ] Voice command parsing
- [ ] Research session creation
- [ ] GitHub search
- [ ] XDA Forums search
- [ ] RP2040 controller connection (mock)
- [ ] E-Waste mode toggle

### Features Needing Verification
- [ ] CI build passes (needs System.Speech on Windows)
- [ ] All unit tests pass
- [ ] Multi-device detection
- [ ] Report generation
- [ ] Workspace opening
- [x] Installer workflows (build-installer.yml, build-full-installer.yml) repaired and verified green on CI (all four workflows pass on commit 2812e55); single-file ZIP artifacts uploaded

---

## Safety Boundary (Reiterated)

ODT is **read-only by default**. All persistent writes require:
1. **Explicit user confirmation** (dialog box with clear description)
2. **Risk disclosure** (what will happen, potential consequences)
3. **Recovery information** (how to undo if possible)
4. **Logging** (what was done, when, by whom)

For **E-Waste Mode** (user accepts bricking):
1. **Double confirmation** required for irreversible actions
2. **Clear warning** about permanent damage
3. **Explicit acceptance** via checkbox
4. **Complete audit trail** in logs
5. **User assumes all risk**

---

## Repository Structure

```text
OpenDeviceToolkit/
+--- src/
|   +--- OpenDeviceToolkit.App/          # Windows UI
|   +--- OpenDeviceToolkit.Core/         # Shared services, configuration
|   |   +--- Research/                   # Research Engine components
|   |   +--- Speech/                     # Voice interaction
|   +--- OpenDeviceToolkit.Android/      # ADB and Android-specific
|   +--- OpenDeviceToolkit.Hardware/     # Hardware bridge, RP2040
|       +--- Rp2040/                     # RP2040 controller and pinouts
+--- tests/
|   +--- OpenDeviceToolkit.Tests/        # Unit tests
|       +--- Research/                   # Research Engine tests
|       +--- Speech/                     # Voice interaction tests
+--- .github/
|   +--- workflows/
|       +--- build.yml                   # CI configuration
+--- docs/
    +--- IMPLEMENTATION_PROGRESS.md      # Detailed progress tracking
    +--- ARCHITECTURE.md                  # Design principles
    +--- ROADMAP.md                       # Feature roadmap
    +--- HANDOFF.md                       # This file
```

---

**Repository is the authoritative project memory.**
**Do not rely on private conversation history.**
**Update documentation as you implement.**
