# Architectural assessment: autonomous investigation, local intelligence and browser AI

This document records an honest assessment of the repository against the expanded
vision (autonomous hardware discovery, autonomous physical experimentation,
lightweight local investigative intelligence, provider-independent external AI, a
universal browser AI interface, investigation memory, evidence-based reasoning and
continued operation without external AI).

It is a status document, not a plan of record: the plan is `ROADMAP.md`. Where the
two disagree, the code wins, and this file should be corrected.

## How to read the status words

- **Working** — implemented, exercised by tests, and used by a shipped entry point.
- **Partial** — implemented in part, or implemented but not reachable from the GUI.
- **Scaffolding** — an interface, enum or placeholder exists; the behaviour does not.
- **Absent** — nothing in the repository.

## 1. What is genuinely functional

| Capability | Status | Where |
|---|---|---|
| USB enumeration (VID/PID, class, manufacturer, driver, location) | Working | `Core/UsbDeviceEnumerator.cs` |
| RP2040 bridge over USB CDC (HELLO/SAFE/VOLTAGE/SNIFF/CAPTURE) | Working | `Hardware/Rp2040/SerialRp2040Controller.cs`, `firmware/rp2040-bridge` |
| Guided probe planning (connections, steps, safety notes) | Working | `Hardware/ProbePlan.cs` |
| Guided probe workflow (connect → measure → capture → infer) | Working | `Hardware/ProbeWorkflow.cs` |
| Public research sources (GitHub, XDA, Exploit-DB, offline VID/PID matcher) | Working | `Core/Research/*` |
| Browser automation substrate (CDP client, dedicated profile, AX fallback) | Working | `Core/Ai/Web/*` |
| One-shot photo analysis through a signed-in free web chat | Working | `Core/Ai/Web/WebAiBridge.cs`, `odt photo` |
| Risk levels, authorization envelope, guarded operations | Working | `Core/Research/RiskLevel.cs`, `Android/OperationGuard.cs`, `Core/Ai/AiRouter.cs` |
| Strict validation of model output | Working | `Core/Ai/AiPrompts.cs` |
| Deterministic objective parsing (no model) | Working | `Core/Intake/ObjectiveParser.cs` |
| Paste-back AI packet (no key, no account) | Working | `Core/Intake/ManualAiBridge.cs` |
| Evidence ledger with provenance and standing | Working | `Core/Evidence/EvidenceLedger.cs` |
| Experiments as data (wiring, preflight, expectation, state) | Working | `Core/Investigation/Experiment.cs` |
| Read-only investigation loop with a real executor | Working | `Hardware/Investigation/InvestigationRunner.cs` |
| Investigation screen in the desktop app, save and resume | Working | `Desktop/Views/InvestigateView.cs`, `Core/Investigation/InvestigationSession.cs` |

## 2. Partial, scaffolding or absent

| Capability | Status | Note |
|---|---|---|
| Autonomous hypothesis formation | Partial | A fixed catalogue of read-only claims (supply limit, USB presence, UART, periodic signal) is formed per session; nothing yet synthesises a novel mechanism from evidence or research |
| Adaptive next-experiment selection | Working | `Core/Investigation/NextExperimentSelector`: one experiment is chosen by the number of open hypotheses it can settle, with a prerequisite bonus and a single confirming repeat for weak matches. The runner adds it when the opening plan is exhausted |
| Signal analysis (edges, baud, framing, protocol candidates) | Working | `Core/Analysis`: edge/run timing, periodicity, baud estimation scored by UART framing validity, 8N1 decode, protocol candidates. Tested on synthetic waveforms. One line at a time, so SPI/I²C framing is not attempted yet |
| Multi-pin correlation | Absent | Firmware captures one pin per command, sequentially, so SPI/I²C cannot be correlated |
| Pull-ups / open-drain support | Absent | Firmware is high-impedance input only |
| Capture depth | Limited | 1024 words (32 768 samples) per capture |
| Protocol engines (UART/SPI/I²C/SWD/JTAG/CAN/CMSIS-DAP) | Scaffolding | Enumerated in `Rp2040Mode`, not implemented in firmware; the controller reports them unavailable |
| USB descriptor depth (interfaces, endpoints, HID reports) | Partial | Device-level fields only |
| Non-enumerating device investigation | Absent | The hardest and most valuable case; needs electrical observation and different evidence |
| Web AI as a routed provider | Partial | Drives a page, but is not an `IAiProvider` and has no conversation identity |
| Universal browser interface discovery | Partial | Accessibility tree and DOM fallbacks exist per call; no profile, scoring or rediscovery confidence |
| Visual (screenshot) recognition | Absent | No OCR, no vision model, no layout inference |
| AI continuation briefs and context transfer | Absent | Sessions persist; nothing summarises for a new conversation |
| Hypothesis state machine, contradiction detection | Working | `Core/Investigation/HypothesisEvaluator`: Proposed → Supported / Contradicted / Inconclusive recomputed from the ledger after every experiment; only observed or inferred entries count, never reported claims |
| Investigation memory independent of the AI | Working | The session and ledger are ODT-owned files |
| Fixture / switching hardware | Absent | The only route to automated pin exploration |
| Windows GUI and installer verification | Unverified | Never executed on Windows in this workspace |
| Desktop UI on a real display | Unverified | Only headless renders have been produced |

## 3. Corrections to earlier documentation

`ROADMAP.md` previously listed `ProtocolDetector`, `UartAnalyzer` and
`ProtocolDecoder` as implemented. They do not exist in the repository, and the
"protocol decoding" item is now correctly marked incomplete. The 0.6 milestone's
logic-analyzer item refers to a WinForms form in the legacy `OpenDeviceToolkit.App`
project, which the shipped Avalonia desktop app does not contain.

## 4. Can the architecture support the vision?

Yes, structurally. Core has no UI dependency, the instrument sits behind
`IRp2040Controller`, risk gating is centralised, the firmware advertises its own
capabilities in `HELLO`, and sessions serialise. What was missing was a spine:
an evidence ledger, experiments as data, an evaluator, and wiring as first-class
data. All four now exist: the evaluator (hypothesis verdicts over the ledger) and
adaptive selection (next experiment by discriminating value) were added after the
first two.

## 5. What runs comfortably on the target hardware

The operator's machine is around 3 GB of RAM, which is irrelevant to everything
below: captures are at most tens of thousands of samples and the algorithms are
linear or n log n passes.

- Edge and run-length extraction, glitch filtering.
- Baud estimation from pulse widths and standard divisor search.
- UART framing validity scoring; printable-ratio and entropy classification.
- SPI/I²C candidate scoring from clock bursts, chip-select gating and line
  correlation (once the firmware can capture several pins at once).
- Periodicity and autocorrelation on small windows.
- Statistical anomaly detection (median/MAD, z-scores) and clustering.
- Small FFT/Goertzel, histograms, voltage-domain analysis.

None of this needs a language model, and all of it is unit-testable against
synthetic waveforms.

## 6. Browser AI: the approach this repository should take

1. Accessibility tree first — Chrome builds it for screen readers, and it
   survives CSS rewrites.
2. DOM structure and layout geometry second — element roles, `contenteditable`,
   box model, text density.
3. Geometry-based visual fallback third. Screenshot pixel analysis without a model
   yields boxes, not meaning, so the useful "visual" layer is layout arithmetic,
   not OCR.
4. Profiles with expiry — record what scored well for a site, invalidate and
   rediscover when extraction fails repeatedly. Never fixed coordinates.

Honest limitations: sites detect CDP-driven sessions; free tiers have human
verification and rate limits; automation may breach terms of service. The browser
window must stay visible and operator-attended, and the paste-back packet
(`odt photo --manual`, `odt ask --import`) remains the guaranteed path.

## 7. API and browser providers coexisting

Make the browser a provider. `IAiProvider` already exists with an ordered router,
fallback, envelope enforcement and schema validation. A `WebChatProvider` over the
browser subsystem, advertising capabilities (images, context size, reliable
completion detection), lets routing be one policy: provider order, task type, cost
and health.

## 8. Biggest limitations

- Physical access: passive identification of an arbitrary board needs contact with
  the right points. Software can say which points and what to expect; automated pin
  exploration needs switching or fixture hardware.
- The instrument is currently too thin for the experiments the vision describes
  (single-pin, 1024 words, no pull-ups, no drive).
- Enumeration depth: a Digispark is a V-USB low-speed HID stack; the host sees a
  VID/PID and nothing else, and there is no UART on those pins. The realistic path
  is identify → research → instruct a physical ISP connection, which is not
  implemented.
- Free AI sites are fragile and ToS-bound; Chrome must be present.
- Windows execution and real-display rendering remain unverified.

## 9. Development sequence

1. Evidence ledger, experiment model, real executor, Investigate screen. **Done.**
2. Signal analysis library (pure C#, synthetic-waveform tests). **Done.**
3. Hypothesis state machine and next-experiment selection over the ledger. **Done.**
4. Browser AI as a provider, continuation briefs, profile-based interface discovery. **Next.**
5. Firmware 0.4: simultaneous multi-pin capture, pull-ups, deeper captures.
6. Fixture / switching hardware for automated pin exploration.

Left as future work: HVSP/ISP programming of AVR parts, CAN/JTAG/SWD protocol
engines, local neural vision, concurrent investigations of several devices.
