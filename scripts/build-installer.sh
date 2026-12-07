#!/usr/bin/env bash
#
# Open Device Toolkit - one-click installer builder
#
# Packages an already-published odt (and the Windows GUI) into a payload,
# embeds that payload into the setup program, and produces a downloadable ZIP
# containing one file the operator runs:
#
#   OpenDeviceToolkitSetup.exe   (Windows)
#   OpenDeviceToolkitSetup       (Linux)
#
# Usage:
#   ./scripts/build-installer.sh --platform linux-x64 --cli artifacts/linux-x64
#   ./scripts/build-installer.sh --platform win-x64 \
#       --app artifacts/win-x64 --cli artifacts/win-cli-x64
#
# The ZIP is written to artifacts/dist by default.

set -euo pipefail

SCRIPT_DIR="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd -- "$SCRIPT_DIR/.." && pwd)"

PLATFORM=""
VERSION=""
PAYLOAD_APP=""
PAYLOAD_CLI=""
PAYLOAD_DESKTOP=""
OUT_DIR="${REPO_ROOT}/artifacts/dist"
KEEP_PAYLOAD=0

usage() {
    cat <<'EOF'
Open Device Toolkit - installer builder

Options:
  --platform linux-x64|win-x64   Target platform (required)
  --cli DIR                      Published odt folder (required)
  --app DIR                      Published Windows GUI folder (win-x64 only)
  --desktop DIR                  Published OpenDeviceToolkit.Desktop folder
                                 (the cross-platform app; recommended)
  --version X.Y.Z                Version to embed (default: from the CLI csproj)
  --out DIR                      Output directory (default: artifacts/dist)
  --keep-payload                 Keep the intermediate payload folder
  -h, --help                     Show this help
EOF
}

error() { printf 'ERROR: %s\n' "$*" >&2; }
info()  { printf '  %s\n' "$*"; }

while [ "$#" -gt 0 ]; do
    case "$1" in
        --platform)     PLATFORM="${2:-}"; shift 2 ;;
        --platform=*)   PLATFORM="${1#*=}"; shift ;;
        --cli)          PAYLOAD_CLI="${2:-}"; shift 2 ;;
        --cli=*)        PAYLOAD_CLI="${1#*=}"; shift ;;
        --app)          PAYLOAD_APP="${2:-}"; shift 2 ;;
        --app=*)        PAYLOAD_APP="${1#*=}"; shift ;;
        --desktop)      PAYLOAD_DESKTOP="${2:-}"; shift 2 ;;
        --desktop=*)    PAYLOAD_DESKTOP="${1#*=}"; shift ;;
        --version)      VERSION="${2:-}"; shift 2 ;;
        --version=*)    VERSION="${1#*=}"; shift ;;
        --out)          OUT_DIR="${2:-}"; shift 2 ;;
        --out=*)        OUT_DIR="${1#*=}"; shift ;;
        --keep-payload) KEEP_PAYLOAD=1; shift ;;
        -h|--help)      usage; exit 0 ;;
        *) error "Unknown option: $1"; usage; exit 2 ;;
    esac
done

[ -n "$PLATFORM" ] || { error "--platform is required"; exit 2; }
[ -n "$PAYLOAD_CLI" ] || { error "--cli is required"; exit 2; }

case "$PLATFORM" in
    linux-x64) RID="linux-x64" ;;
    win-x64)   RID="win-x64" ;;
    *) error "Unsupported platform '$PLATFORM' (use linux-x64 or win-x64)"; exit 2 ;;
esac

if [ -z "$VERSION" ]; then
    VERSION="$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' \
        "$REPO_ROOT/src/OpenDeviceToolkit.Cli/OpenDeviceToolkit.Cli.csproj" | head -n 1)"
fi
[ -n "$VERSION" ] || { error "Could not determine the version; pass --version"; exit 2; }

case "$PAYLOAD_CLI" in /*) ;; *) PAYLOAD_CLI="$(pwd)/$PAYLOAD_CLI" ;; esac
case "$PAYLOAD_APP" in /*|"") ;; *) PAYLOAD_APP="$(pwd)/$PAYLOAD_APP" ;; esac
case "$PAYLOAD_DESKTOP" in /*|"") ;; *) PAYLOAD_DESKTOP="$(pwd)/$PAYLOAD_DESKTOP" ;; esac
case "$OUT_DIR" in /*) ;; *) OUT_DIR="$(pwd)/$OUT_DIR" ;; esac

[ -d "$PAYLOAD_CLI" ] || { error "CLI publish folder not found: $PAYLOAD_CLI"; exit 1; }
if [ "$PLATFORM" = "win-x64" ]; then
    [ -n "$PAYLOAD_APP" ] || { error "--app is required for win-x64"; exit 2; }
    [ -d "$PAYLOAD_APP" ] || { error "GUI publish folder not found: $PAYLOAD_APP"; exit 1; }
fi

if [ -n "$PAYLOAD_DESKTOP" ]; then
    [ -d "$PAYLOAD_DESKTOP" ] || { error "Desktop app folder not found: $PAYLOAD_DESKTOP"; exit 1; }
fi

command -v zip >/dev/null 2>&1 || { error "zip is required (apt install zip)"; exit 1; }
command -v dotnet >/dev/null 2>&1 || { error "dotnet was not found on PATH"; exit 1; }

WORK="$(mktemp -d "${TMPDIR:-/tmp}/odt-installer.XXXXXX")"
cleanup() {
    if [ "$KEEP_PAYLOAD" -eq 1 ]; then
        printf '\nKept the payload at %s\n' "$WORK"
    else
        rm -rf "$WORK"
    fi
}
trap cleanup EXIT

PAYLOAD="$WORK/payload"
mkdir -p "$PAYLOAD/cli"

printf '\nOpen Device Toolkit installer build\n'
info "Version:  $VERSION"
info "Platform: $PLATFORM"
info "CLI:      $PAYLOAD_CLI"

cp -a "$PAYLOAD_CLI/." "$PAYLOAD/cli/"

if [ -n "$PAYLOAD_DESKTOP" ]; then
    mkdir -p "$PAYLOAD/desktop"
    cp -a "$PAYLOAD_DESKTOP/." "$PAYLOAD/desktop/"
    info "Desktop:  $PAYLOAD_DESKTOP"
fi

if [ "$PLATFORM" = "win-x64" ]; then
    mkdir -p "$PAYLOAD/app"
    cp -a "$PAYLOAD_APP/." "$PAYLOAD/app/"
    info "GUI:      $PAYLOAD_APP"
fi

cat > "$PAYLOAD/manifest.json" <<EOF
{
  "version": "${VERSION}",
  "platform": "${PLATFORM}",
  "built": "$(date -u +%Y-%m-%dT%H:%M:%SZ)",
  "notes": "Built by scripts/build-installer.sh"
}
EOF

if [ "$PLATFORM" = "linux-x64" ]; then
cat > "$PAYLOAD/README.txt" <<EOF
Open Device Toolkit ${VERSION}
Platform: ${PLATFORM}

This is a console program: it needs a terminal window, not a double-click.
Double-clicking it does nothing visible.

Open a terminal in this folder, then run one of:

  bash install.sh

  chmod +x OpenDeviceToolkitSetup && ./OpenDeviceToolkitSetup

bash install.sh is the simple one: it works even if the archive was extracted
without the executable bit.

It installs the desktop app and the odt command for the current user, adds
Open Device Toolkit to your applications menu, and downloads the 75 MB
speech model once. Start it from that menu, or run the desktop app directly.
No administrator rights are needed.
No API key or paid account is needed.

Uninstall later with:
  bash install.sh --uninstall
EOF
else
cat > "$PAYLOAD/README.txt" <<EOF
Open Device Toolkit ${VERSION}
Platform: ${PLATFORM}

Double-click OpenDeviceToolkitSetup.exe and follow the prompts.

It installs the desktop app and the odt command for the current user, adds
the Start Menu shortcut "Open Device Toolkit", and downloads the 75 MB
speech model once.
No administrator rights are needed.
No API key or paid account is needed.

Uninstall later from Settings > Apps (Windows), or run:
  OpenDeviceToolkitSetup.exe --uninstall
EOF
fi

PAYLOAD_ZIP="$WORK/payload.zip"
( cd "$PAYLOAD" && zip -qr "$PAYLOAD_ZIP" . )
info "Payload:  $(du -h "$PAYLOAD_ZIP" | cut -f1)"

# The setup project embeds the payload as a resource. Its obj/bin are cleared
# first so a stale build can never ship without the current payload.
rm -rf "$REPO_ROOT/src/OpenDeviceToolkit.Setup/obj" "$REPO_ROOT/src/OpenDeviceToolkit.Setup/bin"

SETUP_OUT="$WORK/setup"
printf '\n== Publishing the setup program ==\n'
dotnet publish "$REPO_ROOT/src/OpenDeviceToolkit.Setup/OpenDeviceToolkit.Setup.csproj" \
    --configuration Release \
    --runtime "$RID" \
    --self-contained true \
    -p:PublishSingleFile=true \
    -p:PublishTrimmed=false \
    -p:EnableWindowsTargeting=true \
    -p:Version="$VERSION" \
    -p:OdtPayloadZip="$PAYLOAD_ZIP" \
    --output "$SETUP_OUT"

if [ "$PLATFORM" = "win-x64" ]; then
    SETUP_BIN="OpenDeviceToolkitSetup.exe"
else
    SETUP_BIN="OpenDeviceToolkitSetup"
    chmod +x "$SETUP_OUT/$SETUP_BIN"
fi

[ -f "$SETUP_OUT/$SETUP_BIN" ] || { error "The setup program was not produced: $SETUP_OUT/$SETUP_BIN"; exit 1; }
info "Setup:    $SETUP_OUT/$SETUP_BIN ($(du -h "$SETUP_OUT/$SETUP_BIN" | cut -f1))"

DIST_NAME="OpenDeviceToolkit-${VERSION}-${PLATFORM}-Setup"
STAGE="$WORK/stage"
mkdir -p "$STAGE" "$OUT_DIR"
cp "$SETUP_OUT/$SETUP_BIN" "$STAGE/"
cp "$PAYLOAD/README.txt" "$STAGE/"

if [ "$PLATFORM" = "linux-x64" ]; then
    # A ZIP extracted by a file manager, or with an unusual archive tool, can
    # lose the executable bit, and a console program started by double-click
    # shows no window at all. This launcher is run as `bash install.sh`, so it
    # works regardless of permissions and can restore them itself.
    cat > "$STAGE/install.sh" <<'EOF'
#!/bin/sh
# Open Device Toolkit - Linux launcher.
#
# Run this from a terminal in this folder:
#
#   bash install.sh
#
# It restores the executable bit (a ZIP download can lose it) and then starts
# the real setup program, passing along any options you give it.
set -e
cd "$(dirname "$0")"
chmod +x ./OpenDeviceToolkitSetup 2>/dev/null || true
exec ./OpenDeviceToolkitSetup "$@"
EOF
    chmod +x "$STAGE/install.sh"
fi

rm -f "$OUT_DIR/$DIST_NAME.zip"
( cd "$STAGE" && zip -q -r "$OUT_DIR/$DIST_NAME.zip" . )

printf '\n== Done ==\n'
info "Download: $OUT_DIR/$DIST_NAME.zip ($(du -h "$OUT_DIR/$DIST_NAME.zip" | cut -f1))"
info "Contents: $SETUP_BIN + README.txt"
printf '\n'
