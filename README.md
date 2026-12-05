# Open Device Toolkit

**An autonomous device-discovery and reverse-engineering laboratory.**

Open Device Toolkit (ODT) is intended to be a standalone, extensible system that can investigate unfamiliar electronic devices with minimal operator guidance. Its purpose is not merely to run a checklist of diagnostics. ODT should build an evidence-based understanding of a device, develop hypotheses about how it works, test those hypotheses through available interfaces, learn from the results, and decide what to investigate next.

The long-term goal is an adaptable hardware investigator: connect or identify a device, let ODT map what is available, and give it a goal such as *“figure out how this controller communicates”* or *“find out what this board can do.”* ODT should then plan and conduct a sequence of increasingly informed investigations, rather than requiring the operator to know every chip, protocol, command, or test in advance.

## Mission and intended behavior

ODT should work as a curious, methodical reverse-engineering engineer:

1. **Discover and identify.** Recognize connected hardware, chips, firmware, operating systems, buses, interfaces, exposed services, and observable behavior. Record what is known and what remains unknown.
2. **Map capabilities and interfaces.** Find available paths for communication and observation, including USB, serial/UART, GPIO, I2C, SPI, SWD, JTAG, CAN, Bluetooth, Wi-Fi, and other device-specific interfaces where supported by the host and attached tools.
3. **Form hypotheses.** Use collected evidence to infer likely architectures, protocols, pin functions, state machines, undocumented features, and possible weaknesses. Keep hypotheses distinct from confirmed findings.
4. **Experiment and adapt.** Choose useful next tests, run them, observe the results, and update its understanding. A failed test should inform the next attempt instead of simply ending the workflow.
5. **Investigate vulnerabilities and undocumented behavior.** On devices the operator owns or is explicitly authorized to assess, probe for unintended access, weak assumptions, exposed functions, protocol flaws, and potential exploit paths. Validate findings and preserve enough evidence to reproduce them. Testing should remain scoped to the authorized target.
6. **Explain and document.** Produce a durable record of the device, test conditions, commands, measurements, hypotheses, results, confidence, risks, and reproducible procedures. The operator should be able to inspect why ODT reached a conclusion.
7. **Support practical outcomes.** Where appropriate, help diagnose, repair, recover, configure, control, program, repurpose, or securely modify the device, with explicit safeguards around consequential operations.

The intended investigation loop is:

**Observe → identify → hypothesize → plan → test → evaluate → learn → repeat.**

Autonomy is a core design goal, not a claim that every capability already exists. ODT should progressively move from guided workflows toward goal-directed investigation while keeping the operator informed and retaining clear control over consequential actions.

## Current implementation

**Current status:** 0.2 Alpha. The present implementation is an early Windows/.NET workbench and hardware-probing foundation, not yet the complete autonomous platform described above. It can discover ADB/Fastboot devices, inspect Android devices, validate firmware artifacts, run guided RP2040 probe workflows, execute end-to-end recovery workflows with UI integration, list fastboot devices, and look up chip pinouts.

### Implemented capabilities

#### Android device operations
- **ADB/Fastboot discovery** Windows-aware tool detection from workspace and PATH
- **Device identification** manufacturer, model, build, security patch, boot state, slot, verified boot status
- **Deep read-only scan** boot, USB, partition, and filesystem diagnostics
- **Reboot operations** system, bootloader, and recovery reboots through OperationGuard
- **Fastboot device discovery** list devices in fastboot mode with serial and state
- **Capability planning** evidence-backed next-step recommendations with risk classification

#### Firmware handling
- **Artifact acquisition** file size and SHA-256 checksum computation
- **Validation** checksum, size, and model match verification before any write operation
- **Validation status** Verified, HashMismatch, SizeMismatch, ModelMismatch, Missing

#### Hardware bridge (RP2040)
- **Guided probe workflow** connection guidance, observation capture (voltage, logic activity), evidence-based capability inference
- **Pinout database** known chip pinouts for STM32F103, RP2040, ESP32, ATmega328P, Snapdragon 855, nRF52840, SAMD21, STM32F407, ESP8266, CH32V003
- **Multi-mode controller** GPIO, UART, SPI, I2C, SWD, JTAG, CMSIS-DAP, logic analyzer, OneWire, CAN

#### Intended adaptive instrumentation (future capability)
The Pico is intended to become a reconfigurable physical instrument controlled by ODT, not just a fixed-purpose adapter. Given an investigation objective and a known physical wiring map, ODT should be able to generate or select suitable Pico firmware, configure supported pins and protocol engines, collect measurements or traffic, and feed the results back into its research loop. It should choose the next experiment based on evidence and report required connections, missing equipment, electrical constraints, uncertainty, and risk.

The operator will still need to make the physical connections unless a suitable switching or fixture system is installed. Software cannot infer arbitrary wire-to-test-point connections by magic. Automatic pin discovery requires appropriate sensing, multiplexing, protection, and fixture hardware. The Pico's voltage limits, pin capabilities, timing, and peripheral resources must be checked before driving a target. This is a design goal, not a claim that autonomous firmware generation or unrestricted probing is already implemented.

#### Safety infrastructure
- **OperationGuard** centralized safety gate for all state-changing operations
- **OperationRisk classification** ReadOnly, StateChange, PersistentWrite
- **Confirmation model** read-only ops need an identified target; state-changing ops need explicit confirmation
- **End-to-end recovery workflow** identify, detect, validate, backup, guarded operation, verify — with UI integration showing all 6 phases

## First target device

The initial development/test target is an LG V50 ThinQ LM-V450VM running Android 12. The project documentation records known device observations in HANDOFF.md without depending on private conversation history.

## Design principles

- **Evidence over guesses.** Every conclusion should be traceable to a command, API, measurement, observation, or documented probe.
- **Unknown means unknown.** Label uncertainty and confidence; never quietly turn an assumption into a fact.
- **Investigate, don't just checklist.** Prefer adaptive, hypothesis-driven experiments that use previous results to choose the next useful test.
- **Read-only first, not read-only forever.** Begin with low-impact observation. Escalate to state-changing or persistent operations only when justified and authorized.
- **Operator control.** Identify the target, explain the proposed action and its risks, and require explicit approval for consequential or potentially destructive operations.
- **Reproducibility.** Preserve test inputs, tool versions, device state, outputs, and procedures so findings can be checked independently.
- **Portable knowledge.** Device support belongs in providers/plugins rather than being hard-coded into the UI.
- **Standalone direction.** The long-term architecture should support a self-contained field tool, including phone-based operation where practical, rather than depending permanently on a desktop workstation or cloud service.

## Repository layout

src/
  OpenDeviceToolkit.App/       Windows UI (WinForms)
  OpenDeviceToolkit.Core/      Shared services, research, firmware handling
  OpenDeviceToolkit.Android/   Android/ADB/Fastboot provider, operation guard, recovery workflow
  OpenDeviceToolkit.Hardware/  RP2040 hardware bridge, probe workflow, pinout database

tests/                         Automated tests (xUnit)
docs/                          Developer documentation
.github/workflows/             CI (Windows)

ROADMAP.md                    Feature roadmap
ARCHITECTURE.md               Architecture and design rules
HANDOFF.md                    Continuity guide for future developers/AI
CHANGELOG.md                  Project history

## Build

The application targets .NET 8 / Windows Forms. On Windows with the .NET 8 SDK installed:

```sh
dotnet build src/OpenDeviceToolkit.App/OpenDeviceToolkit.App.csproj --configuration Release
dotnet test
```

CI runs on Windows via GitHub Actions. Core, Android, and Hardware projects treat warnings as errors. The test suite covers ADB parsing, tool discovery, firmware validation, operation guard, probe workflow, recovery workflow, and pinout database.

## Safety boundary

ODT is intended for legitimate device repair, diagnostics, development, and security research. Vulnerability testing and exploit validation must be limited to devices and systems the operator owns or is explicitly authorized to assess. Write/flash functionality is implemented as explicit capabilities with target identification, prerequisite checks, warnings, confirmation, and verification. ODT should preserve evidence and explain its actions rather than silently making consequential changes.

## License

License selection is intentionally deferred until the project owner chooses one.
