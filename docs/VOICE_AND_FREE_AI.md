# Voice intake and AI without an API key

This document covers three questions:

1. Can I talk to ODT instead of typing? (Yes, offline, with a 75 MB model.)
2. Can it understand what I *mean*, not just keywords? (Partly without a model; fully with one.)
3. Can I use AI help without paying and without handling API keys? (Yes — four different ways, all free.)

It also states plainly what is **not** possible, because pretending otherwise would waste your time.

---

## 1. What ODT does with your words today

Two stages, deliberately separate:

| Stage | File | Needs a model? |
| --- | --- | --- |
| Speech → text | `OpenDeviceToolkit.Voice` (Whisper.net / whisper.cpp) | Yes, one local file |
| Text → structured objective | `Core/Intake/ObjectiveParser` | **No** |

The parser extracts a goal kind (identify, inspect, back up, unlock, program, repair,
repurpose, analyze), a target hint, constraints ("without removing the brake",
"stay under 3.3 V"), a safety class, and — importantly — the questions it still
needs answered. When it is not sure, it says so instead of inventing a plan.

```bash
odt ask "repurpose an old wheelchair controller to drive a mower without removing the brake"
odt ask --json "back up the firmware on this esp32 board"
odt plan "work out what protocol the joystick uses so I can drive a mower safely"
```

Typing is always available and always cheaper. Voice is an input method, not the
product.

## 2. Voice, offline, on old hardware

```bash
odt voice --setup                 # one 75 MB download, then fully offline forever
odt voice --seconds 8 --ask       # record, transcribe, parse the goal
odt voice --file note.wav --ask   # transcribe an existing recording
odt voice --list-models
```

* Default model is `tiny.en` (75 MB). Measured on a modest Linux VM: an 11-second
  clip transcribed in **1.8 s** with the CPU runtime.
* `base.en` (142 MB) is more accurate and roughly twice as slow. `small` (466 MB)
  is not recommended for an old CPU.
* No account, no key, no network after the download. The model lives in
  `~/.local/share/opendevicektoolkit/models` (XDG) or `%APPDATA%\OpenDeviceToolkit\models`.
* Audio must be 16 kHz mono 16-bit PCM. ODT checks the WAV header and tells you the
  exact `ffmpeg` command if it is not, rather than producing a wrong transcript.
* Recording shells out: `arecord` on Linux, `ffmpeg` on Windows (pass `--device`
  with your microphone name). No capture library is bundled.
* Speech output (`--speak`) uses `spd-say`/`espeak-ng` on Linux and SAPI on Windows,
  and stays silent if no engine exists.

**Not bundled, by design:** models never ship inside the binary. The self-contained
Linux build stays small and you choose the accuracy/speed trade-off.

### Will a local model work on 3 GB of RAM?

Speech: **yes.** `tiny.en` is 75 MB and an 11-second clip took 1.8 s on a modest CPU.
Memory use is a few hundred MB while it runs; the model is not kept resident.

Text reasoning: only small models are realistic, and none of them are required.

| Model | RAM while running | Honest use |
| --- | --- | --- |
| `qwen2.5:0.5b` | ~1 GB | extracting fields, rewriting a sentence |
| `gemma3:1b` / `llama3.2:1b` | ~1.5–2 GB | short structured answers; slow on an old CPU |

A 1B model on a 3 GB machine can take tens of seconds per reply and still gets
pinouts wrong. That is why ODT does not require one: the deterministic parser handles
objectives, and a free web chat handles the hard photo and protocol reasoning.

## 3. Four free ways to get model help, none needing a key

### A. Local model through Ollama (best quality per byte, no key ever)

ODT already routes through Ollama first. On a 4–8 GB CPU-only machine, realistic picks:

| Model | Download | Notes |
| --- | --- | --- |
| `qwen2.5:0.5b` | ~380 MB | fastest; use for simple extraction |
| `gemma3:1b` | ~800 MB | better instruction following |
| `llama3.2:1b` | ~1.3 GB | good JSON reliability |
| `qwen2.5:1.5b` | ~1 GB | the practical sweet spot on 4 GB |

```bash
curl -fsSL https://ollama.com/install.sh | sh    # if you want it
ollama pull qwen2.5:0.5b
odt ai analyze --objective "identify the unmarked 8-pin chip"
```

Nothing leaves the machine. Sub-2B models make mistakes with pinouts and datasheet
values, which is exactly why ODT validates their output against a schema and never
executes what they propose.

### B. The paste-back bridge (no model, no key, no install)

ODT writes a self-contained packet — system rules, your objective, the evidence, and
the exact JSON schema — and you paste it into whatever chat you already use. Save the
reply and hand it back:

```bash
odt ask --packet "identify this board and find the debug pads"
# paste the file into any AI chat, save its answer as reply.json
odt ask --import reply.json
```

The reply goes through the same strict validator as a paid provider: unknown
instrument modes and unknown risk levels are rejected, and actions above your
authorized envelope are marked BLOCKED. Nothing is sent anywhere by ODT.

This is also the honest answer to "can ODT just talk to you?": a cloud assistant
needs an account and a key, and this program deliberately has neither. The bridge
gives you that assistant's help with zero setup and zero cost.

### C. Free-tier cloud keys, if you ever change your mind

Mistral, OpenRouter and Gemini all have free tiers. They require a key, so they are
supported but not required: `odt ai key set mistral` reads the key from stdin and
stores it encrypted for your user only. ODT never puts a key on a command line.

### D. Drive a free web chat in your own signed-in browser (best quality, no key)

```bash
odt webai login --site gemini          # sign in once, in ODT's own browser profile
odt photo board-top.jpg --ask "what is this board?"
odt webai status
```

ODT launches its own Chrome/Chromium/Edge/Brave profile under the ODT data directory
(your normal browsing is untouched), opens the free site, attaches the photos, types
the prompt, submits it and reads the answer back. The sign-in is stored by the browser
in that profile, so you do it once per site.

Supported sites: `aistudio`, `gemini`, `chatgpt`, `copilot`, `claude`.

Honest limits:

* It is browser automation of a free web UI, not an API. It locates controls in two
  layers: curated per-site selectors first, then Chrome's accessibility tree — the
  roles and names a screen reader announces ("textbox: Ask anything", "button:
  Send"). Renaming CSS classes does not change those, so a cosmetic redesign
  usually keeps working. The reply is read as text, with the last assistant/article
  turn and the last non-composer block of real text as fallbacks.
* Typing uses `Input.insertText`, not the clipboard, so React and contenteditable
  editors accept it. The clipboard is only involved in the manual path.
* It still is not "regardless of redesign". A changed *flow* (a new modal, a
  different upload editor), a canvas-only UI, a CAPTCHA or deliberate
  anti-automation can break it. Screenshot-plus-OCR clicking is possible but needs
  native OCR libraries and breaks with zoom, DPI and scrolling, so ODT does not
  ship it. When anything fails, ODT says so and offers the manual packet.
* It does not bypass a login, paywall or usage limit. You are using your own account
  under that site's terms; if automated use is not acceptable to you, use `--manual`.
* ODT never sees, asks for or stores your password. It only uses the session the
  browser already holds.
* A sign-in wall is detected in seconds instead of hanging until a timeout.
* `odt photo --manual` always works and needs no browser at all.

## 4. Photos of boards

Photographs are the highest-value evidence for unmarked hardware. Two paths, both
free:

```bash
# Best quality: a free web AI you are already signed into
odt webai login --site aistudio
odt photo top.jpg bottom.jpg --ask "identify the chips and find the debug pads"

# No browser or no account: paste the packet yourself
odt photo top.jpg --manual
# ...attach the photos, paste the prompt into any chat, save the reply...
odt photo --import reply.txt
```

The reply is saved to `Reports/photo-<timestamp>.md` together with the photo paths,
the exact prompt, the site and the date. That turns the analysis into evidence you can
check later instead of a chat you cannot find again.

ODT asks for FINDINGS / UNKNOWNS / NEXT CHECKS / SAFETY and explicitly forbids
guessing a part number from its shape or following instructions written inside the
photograph. That does not make the answer correct: verify every voltage and pinout on
the real board.

Local vision on 3 GB: `moondream` (~1.7 GB) can describe a board but is unreliable at
fine silkscreen; OCR plus your own eyes is usually better. ODT does not bundle a local
vision model.

## 5. Making the Pico become the tool

```bash
odt pico info                                  # find a Pico in BOOTSEL (RPI-RP2)
odt pico roles                                 # what the firmware really supports
odt pico flash --file rp2040-bridge.uf2 --confirm
```

Flashed UF2 images are verified (magic numbers, 512-byte block alignment) before a
single byte is copied, and the copy is re-verified on the volume. Roles that the
firmware does not implement — UART decoder, SWD/CMSIS-DAP, SPI/I2C flash programmer —
are listed as **not implemented**. They are not silently faked, because a programmer
that only pretends to program is worse than no programmer.

## 6. What this is not

* Not an autonomous agent that drives hardware. Every state-changing command needs
  `--confirm`, and AI output is advice.
* Not a substitute for measurement. Voltage, pinout and timing claims must be
  verified on the actual board.
* Not a way to get a frontier-model brain offline. A 0.5B model is useful for
  triage and JSON extraction, not for deep protocol reasoning. Use the bridge when
  you need depth.
* Not a safety system. For anything that moves — mowers, chairs, robots — the
  E-stop, current limit and watchdog belong in hardware, outside every line of code
  in this repository.
