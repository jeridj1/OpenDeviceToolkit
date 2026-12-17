# Changelog

All notable changes to Open Device Toolkit are documented here.

## [Unreleased]

### Added

#### Investigation loop (read-only, evidence-based)
- `Core/Evidence/EvidenceLedger`: an append-only record of everything an investigation establishes, with provenance and a standing — **observed** (ODT measured or read it), **reported** (an outside source claims it) or **inferred** (derived from other entries). Saved and reloaded as JSON, and owned by ODT rather than by any AI service.
- `Core/Investigation`: experiments as serialisable data (kind, risk, wiring, preflight checks, expected observation, state) instead of one method per idea; an investigation session that holds the objective, the plan, the ledger and the authorized envelope, saves itself, reloads, and writes a report that separates what was observed from what was merely reported.
- `Hardware/Investigation/InvestigationRunner`: a real executor replacing the placeholder that reported every step successful after a 100 ms delay. It runs USB fingerprinting, public research, a voltage measurement and a high-impedance signal observation; records the evidence; and marks a step **blocked with a reason** when its preconditions are not supported by recorded evidence (for example an observation before the rail has been measured) or when it is above the authorized risk envelope. Nothing is reported as done that did not happen, and the mock controller's readings are labelled synthetic.
- `src/OpenDeviceToolkit.Desktop`: a new **Investigate** screen (the first section). State an objective and a target, get a read-only plan with the exact connections and preflight checks, run one step or all of them, watch the evidence accumulate, save the report, and reload the most recent saved investigation. The Desktop project now references `OpenDeviceToolkit.Hardware`, which it previously did not.
- `docs/ARCHITECTURAL_ASSESSMENT.md`: the assessment of the repository against the expanded autonomous-investigation vision, distinguishing working capability from scaffolding and absent features.

#### Signal analysis (`Core/Analysis`, pure C#)
- `LogicTrace`: one digital line as samples plus sample rate, with a glitch filter that absorbs single-sample spikes before analysis.
- `SignalAnalyzer`: edge counts, shortest/longest run, high fraction, idle detection, and periodicity (frequency, jitter, duty cycle) from rising-edge intervals.
- `UartDecoder`: midpoint-sampled asynchronous serial decoder (5–9 data bits, parity, 1–2 stop bits, either idle level). A frame only counts as valid when its stop bit is idle again (and parity matches). Produces printable text.
- `BaudEstimator`: estimates baud in two stages — a raw value from run lengths inside the active region, then every standard rate the sample rate can resolve plus that raw value is decoded and scored by framing validity. Returns nothing when no candidate produces a valid frame.
- `SignalInvestigator`: runs the above on a trace and returns ranked protocol candidates with confidence, reasoning and structured values: **UART** (baud, frames, errors, text), **Periodic digital signal (clock or PWM)**, or **Unclassified digital activity**.
- `Hardware/Investigation/InvestigationRunner`: a logic capture now records a second evidence entry, `SignalAnalysis`, with standing **Inferred**, so interpretation is kept separate from the observed samples. Run outcomes state the verdict.
- `EvidenceKind.SignalAnalysis` added at the end of the enum (existing saved sessions still load).

#### Hypotheses and adaptive next step
- `Core/Investigation/Hypothesis.cs`: hypotheses as serialisable data (`HypothesisKind`, `HypothesisState`: Proposed, Supported, Contradicted, Inconclusive) with the evidence ids that support or contradict each one. `HypothesisCatalog` forms the opening read-only claims: supply at or below 3.3 V, target present on USB (when a target is described), UART on the observed line, periodic clock/PWM on the observed line.
- `Core/Investigation/HypothesisEvaluator`: recomputes every verdict from the evidence ledger after each experiment. Only observed or inferred entries count — a claim from an outside source never supports or contradicts anything. A UART match with one valid frame or weak framing is Supported but flagged `NeedsConfirmation`; an idle capture contradicts both signal claims; a newer measurement or capture supersedes an older verdict.
- `Core/Investigation/NextExperimentSelector`: chooses the next experiment by discriminating value — the number of open hypotheses one run can settle — with a bonus when a voltage measurement unlocks the signal observation and a single confirming capture for a weak match. It respects what the machine can do (USB inventory, bridge present), the risk envelope, and never retries an executed experiment.
- `Hardware/Investigation/InvestigationRunner`: adds a selected experiment to the session and runs it when the opening plan is exhausted, evaluates hypotheses after every step, and caps selected experiments so a run always terminates. Sessions saved before hypotheses existed gain the standard set when they are resumed.
- `Core/Investigation/InvestigationSession`: stores hypotheses, reports them in the Markdown report with their verdicts and reasoning, and lists open hypotheses under "What is needed next".
- `Desktop/Views/InvestigateView.cs`: a third column shows each hypothesis with its verdict, reasoning and supporting/against counts; the run buttons stay available while an open hypothesis can still be tested.
- Tests: `tests/OpenDeviceToolkit.Tests/Investigation/HypothesisTests.cs` covers the evaluator, the selector and a runner loop that adds experiments from open hypotheses until they are decided.

#### Desktop app (Linux and Windows, one codebase)
- `src/OpenDeviceToolkit.Desktop`: an Avalonia 11 desktop application, published once for both platforms. Screens: Photo analysis (drives the free web AI through `WebAiBridge` and writes a report), Voice & intake (records, transcribes with the local Whisper model, parses the goal), Devices (ADB scan/inspect, USB inventory), Reports (workspace list) and Settings (paths, one-time browser sign-in, environment check).
- The installers embed it as `desktop/`; the Linux application launcher and the Windows Start Menu shortcut now start it, with `odt` kept for scripting. `scripts/build-release.sh` publishes it for both runtimes and `scripts/build-installer.sh` accepts `--desktop`.

## [0.9.0] - December 2026

### Added

#### One-click installer (Linux and Windows)
- `OpenDeviceToolkit.Setup`: a guided installer published as one self-contained program with the application payload embedded. `scripts/build-installer.sh` produces `artifacts/dist/OpenDeviceToolkit-<version>-<platform>-Setup.zip`, and `scripts/build-release.sh` builds both installers by default (`--skip-installer` opts out).
- The setup copies the programs to a per-user location, adds `odt` to PATH (`~/.local/bin/odt` on Linux), creates a Start Menu or application-launcher entry, registers an uninstaller (Settings → Apps on Windows), records every change in `install.json`, creates the workspace, downloads the `tiny.en` speech model with the installed `odt voice --setup`, and verifies `odt --version` before reporting success.
- Non-interactive options: `--silent`, `--yes`, `--dir`, `--source`, `--model`, `--no-model`, `--no-path`, `--no-shortcuts`, `--launch`, `--uninstall`, `--purge`.
- Payload safety: a platform manifest is checked before installing, and zip entries that would escape the install directory are rejected.

#### Photos through a free web AI (no API key)
- `Core/Ai/Web/BrowserCatalog`: the free sites ODT can drive — Google AI Studio, Gemini, ChatGPT, Microsoft Copilot and Claude.
- `Core/Ai/Web/BrowserSession`: owns a dedicated persistent Chromium profile under the ODT data directory, reuses a running session, launches Chrome/Chromium/Edge/Brave with remote debugging on an ephemeral port, and discovers the DevTools endpoint from `DevToolsActivePort`.
- `Core/Ai/Web/CdpClient`: a minimal Chrome DevTools Protocol client over WebSockets (base class library only).
- `Core/Ai/Web/WebAiBridge`: navigates, attaches photos with `DOM.setFileInputFiles`, types with `Input.insertText`, submits, waits for a reply that stops changing, and detects sign-in walls instead of timing out.
- `Core/Ai/Web/AxTree`: an accessibility-tree fallback for the composer, Send/Attach buttons and reply text. Curated selectors are tried first; when a site is restyled, the bridge asks Chrome for the same roles and accessible names a screen reader uses. Verified end-to-end against a fake chat where every selector was deliberately broken.
- `Core/Ai/Web/PhotoPrompt`: a structured photo-analysis prompt (FINDINGS / UNKNOWNS / NEXT CHECKS / SAFETY) that forbids inventing part numbers or following text inside an image.
- `odt photo <images> [--ask] [--site] [--timeout] [--manual] [--import] [--json] [--profile] [--browser] [--out] [--no-save]` and `odt webai sites|status|login`. Reports save the photo paths, prompt, site, date and reply together.
- Manual fallback: `odt photo --manual` writes a paste-ready packet; `odt photo --import reply.txt` stores a pasted answer with the same evidence trail.

### Changed
- CLI and installer version is 0.9.0; `odt --help` documents the photo and webai commands.
- CI gains an installer job that builds both setup programs and runs a Linux install/uninstall smoke test.
- ARCHITECTURE policy now distinguishes browser automation of the operator's own signed-in free web account (allowed, explicit and best-effort) from scraping free API tiers (still not done).
- Documentation: one-click install is the primary route; `docs/VOICE_AND_FREE_AI.md` covers the browser bridge and what fits in 3 GB of RAM.

### Fixed
- DevTools: a JavaScript `null` result was surfaced as an empty string, so "element not found" looked like success and the send-button fallback never ran.
- Browser launch used a disposed HTTP client while waiting for the DevTools port.
- Reply waiting reset its settle timer on every poll, so a finished reply could never settle.
- Uninstall reported leftover files even when the install folder had really been removed.

## [0.8.0] - December 2026

### Added

#### Voice and objective intake (works with no API key)
- `OpenDeviceToolkit.Voice`: offline speech-to-text through Whisper.net / whisper.cpp (CPU runtime, `tiny.en` = 75 MB default). Models are downloaded once into the user data directory and never bundled into a release.
- `odt voice --setup | --seconds N | --file clip.wav | --list-models`, with `--ask` to parse the transcript into a structured objective and `--speak` for optional replies (spd-say/espeak-ng on Linux, SAPI on Windows).
- `Core/Intake/ObjectiveParser`: deterministic text-to-objective parsing (goal kind, target hint, constraints, safety class, confidence, open questions). Runs on old hardware with no model; a low-confidence result returns questions instead of a guess.
- `odt ask` (text, WAV or file input), `--json`, and `odt plan` for goal-directed next steps. Plans refuse to proceed without an identified target.
- `Core/Intake/ManualAiBridge`: the no-account path. `odt ask --packet` writes a self-contained prompt packet; `odt ask --import reply.json` validates the pasted reply with the same schema and risk-envelope checks as a cloud provider. Nothing is sent by ODT and no key is stored.
- `Core/Audio/WavInfo`: RIFF/WAVE header validation so speech input is checked for 16 kHz mono 16-bit PCM instead of producing a wrong transcript.
- `odt pico info | roles | flash --file X.uf2 --confirm`: finds an RP2040/RP2350 BOOTSEL volume, validates UF2 magic and block alignment, copies and re-verifies the image, then waits for the boot ROM to reboot. Unimplemented roles (UART decoder, SWD/CMSIS-DAP, SPI/I2C programmer) are listed as unavailable.

### Changed
- CLI version is 0.8.0; `odt --help` documents the intake and Pico commands.
- `OfflineResearcher.SearchAsync` no longer carries a spurious `async` state machine.

### Fixed
- Decimal values in objectives ("stay under 3.3 V") were split at the period and lost their constraint; sentence splitting now only breaks on punctuation followed by whitespace.

## [0.7.0] - December 2026

### Added

#### Cross-platform workbench (Debian/Ubuntu Linux + Windows 11)
- `OpenDeviceToolkit.Cli` (`odt`): a real command-line workbench over the same Core/Android/Hardware libraries, with `env`, `usb`, `scan`, `inspect`, `deep-scan`, `report`, `fastboot`, `firmware validate`, `pinout`, `research`, `probe`, `ai` and `config`/`workspace` commands. This is the supported Linux interface; the WinForms GUI remains Windows-only.
- `PlatformPaths`: per-platform config/data directories, workspace default, executable naming and Unix execute-bit handling. No code assumes `D:\`, `%APPDATA%` or `.exe` any more.
- Linux USB inventory from `/sys/bus/usb/devices` alongside the existing Windows WMI backend, including Android/RP2040 VID detection.
- Linux-aware tool discovery: `ANDROID_HOME`/`ANDROID_SDK_ROOT`, `/usr/lib/android-sdk`, `/opt/android-sdk`, `~/Android/Sdk`, `/usr/bin`, `/snap/bin`, plus execute-bit checking.
- Cross-platform AI key protection: Windows DPAPI (unchanged format) or AES-256-GCM with a 0600 key file on Linux/macOS.
- Environment diagnostics now report OS, runtime, config path, workspace writability, ADB/Fastboot, USB inventory, Linux USB permissions and serial ports, each as Pass/Warning/Fail/Unknown.
- `scripts/build-release.sh` (linux-x64 `odt` + win-x64 GUI), `scripts/install-linux.sh` (user prefix, launcher, optional udev rules), rewritten `installer-output/install-odt.ps1`, and `docs/INSTALL.md`.
- CI now builds and tests on both `ubuntu-latest` and `windows-latest`.

### Changed
- Configuration is loaded from the per-user config directory first, then a file shipped next to the executable, and is always **saved** to the per-user directory (install directories may be read-only).
- `Workspace` uses the platform default (`D:\OpenDeviceToolkit` when present, else Documents; `~/OpenDeviceToolkit` on Linux).
- Speech recognition/synthesis moved into the Windows-only App project and degrades to "unavailable" instead of throwing when no engine exists.
- The RP2040 serial controller now speaks the firmware's actual line protocol (`HELLO`/`SAFE`/`VOLTAGE`/`SNIFF`/`CAPTURE`), auto-detects `/dev/ttyACM*` and `COMx`, and reports protocol engines the firmware does not implement as unavailable. The fake USB-HID transport was removed.
- `README.md`, `ARCHITECTURE.md`, `HANDOFF.md` and `ROADMAP.md` now describe the implemented cross-platform behaviour and the remaining limits.

### Fixed
- Firmware validation no longer reports `Verified` when no checksum/size/model was supplied; it returns the new `Unverified` status instead.
- `RecoveryWorkflow` no longer claims a backup was created when no backup provider is bound.
- `ResearchSession.Save`/`Load`/`LoadAll` now round-trip sessions through an explicit serialization record (previously saved files could not be read back).
- `OfflineResearcher` no longer throws on devices without a manufacturer string (common on Linux), which silently discarded its results.
- `ResearchPlan.CompleteCurrentStep` now reports success after completing the final step.
- Research result/hypothesis display text no longer leaks colour names (`[Red]`) into user-visible strings.
- Voice intent detection matches multi-word synonyms ("what can", "plugged in") and treats device-directed instructions ("put my qualcomm device in edl mode") as objectives instead of scan requests.
- `EnvironmentDiagnostics` no longer reports the Fastboot check twice.
- The test project targets `net8.0` (not `net8.0-windows`) and no longer references the WinForms app, so the suite runs on Linux; test files written against non-existent APIs were repaired.

## Unreleased

### Added

#### AI assist router
- AiRouter: single analysis entry point that tries configured AI providers in priority order with automatic fallback when a provider fails or is not configured.
- Provider abstraction (IAiProvider) with local Ollama support (no key required) and bring-your-own-key OpenAI-compatible endpoints (Mistral, OpenAI, OpenRouter). Deliberate design decision: no scraping of free web AI tiers.
- Strict response validation: model output must parse as JSON matching the recommendation schema; unknown modes or risk levels are rejected as malformed and the raw response is preserved for audit.
- Operator risk envelope: proposed actions above the authorized envelope (ReadOnly through EWasteMode) are marked blocked and cannot be approved.
- DPAPI-encrypted AI key store: provider keys are encrypted for the current Windows user and stored outside config files and the repository.
- AI configuration section (AppConfig.Ai) with provider priority, models, and Ollama URL.
- Unit tests covering prompt parsing, router fallback, envelope blocking, stubbed provider HTTP handling, and the key store round trip.

#### Dashboard shell and theming
- New dark-mode dashboard entry point with sidebar navigation (Dashboard, AI Assist, Workbench) and status cards for workspace, AI provider, and safety state.
- Shared dark theme module with palette, card factory, and control styling helpers for a consistent visual identity.
- AI Assist panel: provider selection, encrypted key entry, model and endpoint configuration, objective and evidence input, risk-envelope selection with double confirmation for E-Waste mode, risk-colored result cards, approval flow, and audit logging to the Reports directory.

### Fixed

#### Installer workflows
- Repaired build-installer.yml and build-full-installer.yml: the previous YAML was invalid (PowerShell here-string bodies written at column zero broke the block scalars), so every run failed at startup without executing a single job.
- The publish step no longer combines --no-build with a win-x64 runtime that was never restored, and PublishTrimmed is dropped because it is unsupported for WinForms applications.
- Both workflows now re-run when their own workflow file changes so pipeline fixes can be verified.

#### Hardware project cleanup
- Removed duplicate/conflicting RP2040Controller.cs from Rp2040/ subdirectory that caused type conflicts with the split architecture.
- Removed 21 deprecated/unused files from Hardware project:
  - Rp2040BridgeClient.cs, Rp2040BridgeProtocol.cs, Rp2040BridgeMessages.cs
  - Rp2040CaptureClient.cs, Rp2040CaptureParser.cs
  - LogicCaptureAnalyzer.cs (conflicting LogicCapture definition)
  - ProbeAuthorization.cs, ProbeSafety.cs, ProbeExecutionPlanner.cs
  - ProbeModes.cs, ProbeHistory.cs, ProbeEvidence.cs
  - ProbeReport.cs, ProtocolDecoder.cs, ProtocolDetection.cs
  - TargetSession.cs, UartAnalyzer.cs, UartAnalysis.cs
- Removed Compile Remove entries from Hardware.csproj as files are now deleted.
- Added using aliases in ProbeWorkflow.cs and ProbeWorkflowTests.cs to resolve type references across namespaces.

## [0.6.0] - October 2026

### Added

#### Operation guard and safety infrastructure
- OperationGuard.Require: centralized safety gate validating target identification, readiness, and explicit confirmation before any non-read-only operation.
- OperationRisk classification (ReadOnly, StateChange, PersistentWrite) distinguishing reboots from persistent writes.
- PlannedOperation record capturing operation name, risk, readiness, preconditions, and reason.
- OperationBlockedException thrown when a safety precondition is unmet.

#### Firmware artifact handling
- FirmwareArtifactService: device-independent firmware acquisition, SHA-256 hashing, and validation.
- FirmwareArtifact / FirmwareArtifactSpec / FirmwareValidationStatus: artifact model with checksum, size, and model match verification.

#### Fastboot operation provider
- FastbootManager: drives the fastboot CLI via CommandRunner; pure static ParseDevices/ParseGetVar for testability.
- FastbootOperationService: getvar/oem (ReadOnly), reboot (StateChange), flash/erase (PersistentWrite), all gated by OperationGuard.

#### RP2040 guided probe workflow
- ProbeWorkflow: guided connection, observation capture (voltage, logic activity, controller mode), and evidence-based capability inference.
- InferCapabilities: static method inferring safe operations from observed voltage and known chip pinouts.
- 6 tests using MockRp2040Controller (no hardware needed).

#### End-to-end recovery workflow
- RecoveryWorkflow: 6-phase orchestration (identify, detect, validate, backup, guarded operation, verify).
- IRecoveryOperation: injectable interface for mock-testable operations without live devices.

#### Android operation guard wiring
- AndroidOperationService.RebootAsync now funnels through OperationGuard via PlanFor helper.
- OperationRisk.StateChange added to distinguish reboots from persistent writes.

#### UI integration
- RP2040 Bridge button now runs the guided ProbeWorkflow with connection guidance, observations, and capability inference.
- New Validate Firmware button for SHA-256 checksum and artifact validation.
- New Fastboot button for listing devices in fastboot mode via FastbootManager.
- New Recovery Workflow button running the 6-phase end-to-end recovery workflow with phase-by-phase status display.
- 5 new chip pinouts added to PinoutDatabase: nRF52840, SAMD21, STM32F407, ESP8266, CH32V003.
- 10 new PinoutDatabase unit tests covering all new pinouts, USB VID/PID lookup, and case-insensitive search.

### Previous releases

- Initial project roadmap and architecture documentation.
- AI/developer handoff documentation.
- Safety boundary for read-only inspection versus persistent writes.
- Windows-aware ADB/Fastboot tool discovery from the ODT Tools workspace and PATH.
- Environment Check UI with OS, architecture, .NET, workspace, ADB, and Fastboot diagnostics.
- Structured daily application log files under the workspace Logs directory.
- Automated tests for ADB property parsing and tool discovery.
- Windows CI test execution in addition to application builds.
- One-click Deep Read-Only Scan for Android boot, USB, partition, and filesystem diagnostics.
- Dedicated diagnostic reports containing raw probe evidence and execution timing.
- Explicit Experimental Research Engine direction for autonomous hardware reconnaissance.

## Versioning

Until the first stable release, version numbers may use 0.x.y to indicate alpha development.