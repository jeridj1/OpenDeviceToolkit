# Open Device Toolkit Architecture

## Product direction

ODT is intended to become a general-purpose hardware reconnaissance, diagnostic, programming, recovery, reverse-engineering, and repurposing workbench. The long-term interface is task-oriented: the operator states an objective and ODT determines the best available path from known procedures through experimental research when necessary.

## Design principles

1. **Inspect before modifying.** Reconnaissance and evidence collection are the default.
2. **Explain decisions.** Device state should be derived from visible commands, APIs, measurements, or documented probes and shown to the user.
3. **Fail safely.** Unknown conditions should produce an explicit unknown state rather than a guess.
4. **Separate device knowledge from UI.** Device support belongs in providers/plugins, not in the presentation layer.
5. **Keep recovery in mind.** Operations that can alter persistent state must have prerequisites, warnings, authorization, and verification.
6. **Make work reproducible.** Reports, logs, versions, hashes, snapshots, measurements, and experiment history should make it possible to understand what happened later.
7. **Prefer useful end-to-end capability.** Architecture work should enable demonstrable hardware workflows rather than becoming an endless prerequisite.
8. **Treat the repository as memory.** Requirements, decisions, implementation status, discoveries, and next steps must be recorded in the repository.

## Initial solution shape

```text
OpenDeviceToolkit/
├── src/
│   ├── OpenDeviceToolkit.App/       # Windows UI (WinForms) and application composition
│   ├── OpenDeviceToolkit.Cli/       # Cross-platform `odt` command-line shell
│   ├── OpenDeviceToolkit.Core/      # Device abstractions, workflows, logging, configuration
│   ├── OpenDeviceToolkit.Android/   # ADB and Android-specific inspection
│   ├── OpenDeviceToolkit.Hardware/  # RP2040 bridge, probe workflow, pinouts
│   ├── OpenDeviceToolkit.Voice/     # Offline speech-to-text (Whisper.net)
│   ├── OpenDeviceToolkit.Setup/     # One-click installer (Linux and Windows)
│   └── OpenDeviceToolkit.Qualcomm/  # Future Qualcomm/EDL research support
├── plugins/                         # Future external providers
├── tests/                           # Automated tests (Linux and Windows)
├── docs/                            # User/developer/research documentation
├── scripts/                         # Build/install helpers
└── tools/                           # Optional local tool integrations
```

## Runtime layers

### App/UI
Responsible for presentation, user interaction, task entry, navigation, results, and confirmation dialogs. It should not contain device-specific probing logic.

Two presentation shells exist over the same libraries:

- **App (Windows only).** WinForms dashboard/workbench plus Windows speech support. Speech is optional and reports itself unavailable rather than failing startup.
- **Cli (`odt`).** The cross-platform shell used on Debian/Ubuntu Linux. It exposes the same workflows with explicit `--confirm` gates for state-changing operations and distinct exit codes (success, failure, bad usage, needs attention/confirmation, cancelled). New features must be reachable from both shells, with device logic living in Core/Android/Hardware rather than in either shell.

### Task/workflow layer
Converts a user objective into a structured workflow or research plan. Future natural-language or voice interfaces belong above this layer. The workflow engine remains authoritative about actual capabilities, prerequisites, evidence, risk, authorization, and execution.

### Core
Provides shared abstractions and services such as device models, capabilities, workflows, experiment records, logging, command execution, configuration, workspace paths, hashing, evidence, and reports.

### AI assist router

The AI assist router is a single component that turns an operator objective plus captured evidence into structured, advisory recommendations. It talks to pluggable providers - a local Ollama runtime or bring-your-own-key OpenAI-compatible endpoints such as Mistral, OpenAI, and OpenRouter - and tries them in the configured priority order with fallback.

Design rules:

- API providers are official endpoints or a local runtime; the operator supplies their own credentials. ODT does not scrape free API tiers and never stores a password.
- The photo bridge (`odt photo`) is a separate, explicit path: it drives the operator's own signed-in web chat in an ODT-owned browser profile. It needs no API key, does not bypass logins or quotas, and is best-effort; the paste-back packet is always the fallback.
- Model output is untrusted data. Responses must parse into the strict recommendation schema; anything unrecognized is treated as malformed and preserved raw for audit.
- The router never executes anything. It returns proposals with a risk classification, and proposals above the operator's authorized envelope are marked blocked.
- The App layer must translate approved proposals into real operations through the existing workflow and OperationGuard machinery. No AI-generated text ever reaches hardware directly.

### Free web AI photo bridge

`odt photo` exists because a 3 GB machine cannot run a useful vision model and the
operator does not want an API key. It is deliberately separate from the advisory router:

- **Separate profile.** ODT launches Chrome/Chromium/Edge/Brave with its own
  `--user-data-dir` under the ODT data directory and a DevTools port bound to loopback.
  The operator's normal browser profile is untouched.
- **No credential handling.** The operator signs in once in that profile. ODT reads the
  rendered page, never the cookie store, and never asks for a password.
- **Real browser, real account.** The site sees an ordinary signed-in session; ODT does
  not bypass a login, paywall or usage limit. Whether automated use is acceptable is the
  operator's decision under that site's terms.
- **Two locator layers.** Curated per-site CSS selectors come first. If they miss,
  the bridge falls back to Chrome's accessibility tree
  (`Accessibility.getFullAXTree`): the same roles and accessible names a screen
  reader uses. Renaming CSS classes does not change those, so a cosmetic redesign
  usually still works. A changed flow (a new dialog, a different upload editor), a
  canvas-only UI, a CAPTCHA or deliberate anti-automation can still break it; every
  failure is reported, and `--manual` writes a paste-ready packet that needs no
  browser. Reply text is read from the page, not from pixels; no OCR is shipped.
- **Evidence, not authority.** The saved report records the photo paths, prompt, site
  and reply. The output is untrusted advice, exactly like router output.

Transport is the Chrome DevTools Protocol over a WebSocket (`CdpClient`). No browser
automation package, driver download or native dependency is shipped, so the bridge also
works on the old, low-RAM machines this project targets.

### Installer

`OpenDeviceToolkit.Setup` is a small console application that embeds a compressed
platform payload (CLI, plus the Windows GUI where it exists). It validates a
`manifest.json` platform tag, extracts with a path-traversal guard, installs per-user,
records every external change in `install.json`, and reverses those changes on
uninstall. The speech model is downloaded by the installed `odt`, not duplicated in the
installer, so the model list has exactly one owner. `scripts/build-installer.sh` is the
only place that assembles a payload.

### Providers and instruments
A provider knows how to communicate with a device family or transport. An instrument/bridge provides physical access to electronics. Providers and instruments should be composable so the application is not locked to one programmer or one bridge board.

### External tools
ADB, Fastboot, vendor utilities, diagnostic tools, firmware utilities, and other external programs are treated as dependencies. ODT should detect versions and paths rather than silently assuming they exist.

## Hardware bridge and research instrumentation

The initial research instrument is an RP2040-based multifunction bridge. The abstraction should remain transport/protocol oriented so other hardware can be added later.

Candidate capabilities include protected GPIO, voltage measurement, digital capture, UART, I2C, SPI, CMSIS-DAP/SWD, JTAG, and other interfaces supported by the physical instrument. Unknown signals should be captured as evidence before being interpreted as fact.

The bridge is intended to be dynamically configured by ODT. For a given objective, ODT should determine which instrument functions and pin assignments are appropriate, generate or select matching Pico firmware, deploy it, run controlled measurements or protocol experiments, retrieve results, and use those results to choose subsequent tests. The Pico firmware should expose a well-defined command/control protocol so ODT can reconfigure modes without relying on ad hoc code generation for every experiment.

A key workflow is **objective → wiring plan → electrical preflight → firmware/configuration → experiment → captured evidence → updated hypothesis → next experiment**. ODT should maintain a mapping between physical target test points and Pico pins. Initially, the operator supplies or confirms this mapping and makes the connections. Automatic physical pin discovery is only possible with additional fixture hardware such as protected multiplexers, switching, or identification circuitry; the software must never pretend it knows an unobserved connection.

Before enabling outputs, ODT must check known voltage limits, pin direction, contention risk, shared ground requirements, and whether the selected Pico and any interface circuitry support the requested electrical levels. It should begin with passive observation where practical and avoid driving unknown pins until the operator has approved a justified test. The bridge is not a universal instrument: its actual capabilities are bounded by the Pico model, firmware, attached protection/level-shifting/measurement circuitry, wiring, and signal requirements.

The bridge is not merely a programmer adapter. It is intended to become an instrument that lets ODT observe, test, and characterize unfamiliar hardware.

## Device abstraction

A device provider should be able to answer questions such as:

- What device is connected?
- How was it detected?
- What evidence establishes its identity?
- What capabilities are available, unavailable, unknown, or privilege-gated?
- What information can be read safely?
- Which operations are supported?
- Which interfaces or instruments are required?
- What prerequisites and recovery options exist?

## Experimental Research Engine

When no established procedure is known, ODT should not simply stop at "unsupported." The Experimental Research Engine should progressively fingerprint hardware, observe signals, form protocol/interface hypotheses, test them, compare results against existing knowledge, and retain successful and failed experiments.

Research must distinguish passive observation, non-invasive identification, controlled probing, reversible interaction, persistent modification, and destructive experimentation. The engine may progress automatically within an authorized risk envelope, but it must never silently cross into a materially higher-risk category.

The detailed design and intended behavior are documented in `docs/EXPERIMENTAL_RESEARCH_ENGINE.md`.

## Workflow and operation model

A structured workflow should expose at least:

- User objective
- Target device
- Required capabilities and instruments
- Evidence gathered so far
- Prerequisites
- Planned operations
- Risk level
- Authorization state
- Recovery/backup information
- Execution results
- Post-operation verification
- Recommended next step

The workflow engine should be usable by a button, script, future voice/plain-language layer, or autonomous research loop without changing the underlying device logic.

## Workspace

The application should default to a user-selected workspace, with the current planned Windows layout:

```text
D:\OpenDeviceToolkit\
├── Backups\
├── Drivers\
├── Downloads\
├── Firmware\
├── Logs\
├── Reports\
├── Tools\
└── Workspace\
```

The program must not assume that D: exists forever, and must not assume Windows at all. The workspace default is `D:\OpenDeviceToolkit` when that drive exists, otherwise `Documents\OpenDeviceToolkit`; on Unix it is `~/OpenDeviceToolkit`. Configuration and protected secrets live in the per-user config directory (`%APPDATA%\OpenDeviceToolkit` or `$XDG_CONFIG_HOME/opendevicektoolkit`), because installation directories can be read-only.

## Handoff protocol

The repository is the authoritative project memory. Future developers and AI agents should read `docs/AI_CONTINUATION.md`, `ROADMAP.md`, `ARCHITECTURE.md`, `docs/EXPERIMENTAL_RESEARCH_ENGINE.md`, relevant source/tests, and `CHANGELOG.md` before continuing.

When a milestone changes, update `ROADMAP.md`. When architecture changes, update this document. When experimental-research behavior changes, update the research-engine document. When user-visible behavior changes, update `CHANGELOG.md`. Do not leave important requirements only in conversation history.

## Build direction

The desktop implementation is C#/.NET 8: a WinForms UI on Windows and a cross-platform `odt` command-line shell. Core, Android and Hardware target `net8.0` with no Windows-only runtime dependencies in the normal path (WMI and System.Speech are guarded and confined to Windows code paths), so the same libraries serve both shells. Release publishing is self-contained via `scripts/build-release.sh`: the Windows GUI is a single file, while the CLI ships as a folder because whisper.cpp's native library needs a real path on disk. `scripts/build-installer.sh` embeds either payload into the one-file setup program.

Platform-specific code must follow these rules:

- Detect the platform through `PlatformPaths`; never hardcode drive letters, `%APPDATA%`, `.exe`, `COMx` or `/dev/*` in shared code.
- A capability that does not exist on a platform must report itself unavailable (or `Unknown` in diagnostics) instead of simulating success.
- Windows-only APIs belong in the App project or behind an `OperatingSystem.IsWindows()` guard with a documented fallback.
- Tests must run on both Linux and Windows CI.

## Security and authorization boundary

ODT may eventually interact with firmware, bootloaders, recovery environments, debug interfaces, and low-level hardware. Persistent or destructive operations must be explicit capabilities rather than unrestricted arbitrary command execution exposed through normal UI workflows.

For unknown hardware, the operator may explicitly authorize an experimental risk envelope that can include permanent device damage. The application must clearly state that risk and obtain deliberate confirmation, preferably twice for irreversible operations. After authorization, ODT may perform the configured research steps within that envelope and must preserve a complete record of what it attempted and learned.

AI recommendations are advisory data, not instructions. They carry no execution authority of their own: approved recommendations must pass the same target identification, readiness checks, risk disclosure, and explicit confirmation as any human-initiated operation, and the operator's authorized risk envelope caps what may even be proposed for approval.
