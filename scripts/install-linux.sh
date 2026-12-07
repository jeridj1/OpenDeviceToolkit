#!/usr/bin/env bash
#
# Open Device Toolkit - Linux installer (Debian 12 / Ubuntu 22.04+)
#
# Installs the published cross-platform `odt` command-line application into a
# user-local prefix, adds a launcher entry, and (optionally) installs udev
# rules so a normal user can talk to Android devices and an RP2040 without
# running everything as root.
#
# The ODT desktop GUI is Windows-only. On Linux the supported interface is the
# `odt` CLI (same Core/Android/Hardware libraries as the GUI).
#
# Usage:
#   ./scripts/build-release.sh                 # produce artifacts/linux-x64
#   ./scripts/install-linux.sh                 # install for the current user
#   ./scripts/install-linux.sh --prefix /opt/odt
#   sudo ./scripts/install-linux.sh --udev     # udev rules only
#   ./scripts/install-linux.sh --uninstall
#
# This script never downloads or installs system packages silently.

set -euo pipefail

SCRIPT_DIR="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd -- "$SCRIPT_DIR/.." && pwd)"

PREFIX="${HOME}/.local"
PUBLISH_DIR="${REPO_ROOT}/artifacts/linux-x64"
DO_UDEV=0
DO_UNINSTALL=0
CREATE_DESKTOP=1

UDEV_RULE_FILE="/etc/udev/rules.d/60-opendevicektoolkit.rules"

usage() {
    cat <<'EOF'
Open Device Toolkit - Linux installer

Options:
  --prefix DIR        Install under DIR (default: ~/.local)
  --publish-dir DIR   Directory containing the published files
                      (default: <repo>/artifacts/linux-x64)
  --no-desktop        Do not create an application launcher entry
  --udev              Install udev rules for Android devices and RP2040 boards
                      (must be run as root; installs rules only)
  --uninstall         Remove a previous user-local installation
  -h, --help          Show this help

Examples:
  ./scripts/build-release.sh && ./scripts/install-linux.sh
  sudo ./scripts/install-linux.sh --udev
  ./scripts/install-linux.sh --uninstall
EOF
}

info()  { printf '  %s\n' "$*"; }
warn()  { printf '  WARNING: %s\n' "$*" >&2; }
error() { printf '  ERROR: %s\n' "$*" >&2; }
section() { printf '\n== %s ==\n' "$*"; }

while [ "$#" -gt 0 ]; do
    case "$1" in
        --prefix)
            [ "$#" -ge 2 ] || { error "--prefix requires a directory"; exit 2; }
            PREFIX="$2"; shift 2 ;;
        --prefix=*) PREFIX="${1#*=}"; shift ;;
        --publish-dir)
            [ "$#" -ge 2 ] || { error "--publish-dir requires a directory"; exit 2; }
            PUBLISH_DIR="$2"; shift 2 ;;
        --publish-dir=*) PUBLISH_DIR="${1#*=}"; shift ;;
        --no-desktop) CREATE_DESKTOP=0; shift ;;
        --udev) DO_UDEV=1; shift ;;
        --uninstall) DO_UNINSTALL=1; shift ;;
        -h|--help) usage; exit 0 ;;
        *) error "Unknown option: $1"; usage; exit 2 ;;
    esac
done

# Resolve relative paths against the caller's working directory before any cd.
case "$PREFIX" in
    /*) ;;
    *) PREFIX="$(pwd)/$PREFIX" ;;
esac
case "$PUBLISH_DIR" in
    /*) ;;
    *) PUBLISH_DIR="$(pwd)/$PUBLISH_DIR" ;;
esac

LIB_DIR="${PREFIX}/lib/opendevicektoolkit"
BIN_DIR="${PREFIX}/bin"
APPS_DIR="${PREFIX}/share/applications"
DESKTOP_FILE="${APPS_DIR}/opendevicektoolkit.desktop"
LAUNCHER="${BIN_DIR}/odt"

install_udev_rules() {
    if [ "${EUID}" -ne 0 ]; then
        error "--udev must be run as root (sudo ./scripts/install-linux.sh --udev)"
        exit 1
    fi

    section "Installing udev rules"
    cat > "${UDEV_RULE_FILE}" <<'RULES'
# Open Device Toolkit - allow the active desktop user to access Android
# devices, Qualcomm/EDL interfaces, and Raspberry Pi Pico / RP2040 serial ports.
# Installed by scripts/install-linux.sh --udev

# Android phones (Google, Samsung, LG, Qualcomm, Motorola, Sony, OnePlus, Xiaomi)
SUBSYSTEM=="usb", ATTR{idVendor}=="18d1", TAG+="uaccess", MODE="0666"
SUBSYSTEM=="usb", ATTR{idVendor}=="04e8", TAG+="uaccess", MODE="0666"
SUBSYSTEM=="usb", ATTR{idVendor}=="1004", TAG+="uaccess", MODE="0666"
SUBSYSTEM=="usb", ATTR{idVendor}=="05c6", TAG+="uaccess", MODE="0666"
SUBSYSTEM=="usb", ATTR{idVendor}=="22b8", TAG+="uaccess", MODE="0666"
SUBSYSTEM=="usb", ATTR{idVendor}=="0fce", TAG+="uaccess", MODE="0666"
SUBSYSTEM=="usb", ATTR{idVendor}=="2717", TAG+="uaccess", MODE="0666"
SUBSYSTEM=="usb", ATTR{idVendor}=="2976", TAG+="uaccess", MODE="0666"

# Raspberry Pi Pico / RP2040 (USB CDC) and the bootloader (RPI-RP2)
SUBSYSTEM=="usb", ATTR{idVendor}=="2e8a", TAG+="uaccess", MODE="0666"
KERNEL=="ttyACM[0-9]*", ATTRS{idVendor}=="2e8a", TAG+="uaccess", MODE="0666"
KERNEL=="ttyUSB[0-9]*", ATTRS{idVendor}=="2e8a", TAG+="uaccess", MODE="0666"
RULES

    info "Wrote ${UDEV_RULE_FILE}"
    if command -v udevadm >/dev/null 2>&1; then
        udevadm control --reload-rules
        udevadm trigger
        info "Reloaded udev rules. Re-plug the device for the change to apply."
    else
        warn "udevadm not found; reload rules manually or reboot."
    fi
    info "If your user is not in the 'plugdev' group, add it with:"
    info "  sudo usermod -aG plugdev \"\$USER\"   # then log out and back in"
}

do_uninstall() {
    section "Uninstalling Open Device Toolkit (user prefix ${PREFIX})"
    if [ -L "${LAUNCHER}" ] || [ -f "${LAUNCHER}" ]; then
        rm -f "${LAUNCHER}"
        info "Removed ${LAUNCHER}"
    fi
    if [ -d "${LIB_DIR}" ]; then
        rm -rf "${LIB_DIR}"
        info "Removed ${LIB_DIR}"
    fi
    if [ -f "${DESKTOP_FILE}" ]; then
        rm -f "${DESKTOP_FILE}"
        info "Removed ${DESKTOP_FILE}"
    fi
    if [ -f "${UDEV_RULE_FILE}" ]; then
        if [ "${EUID}" -eq 0 ]; then
            rm -f "${UDEV_RULE_FILE}"
            command -v udevadm >/dev/null 2>&1 && udevadm control --reload-rules || true
            info "Removed ${UDEV_RULE_FILE}"
        else
            info "udev rules are still installed. Remove them with:"
            info "  sudo rm ${UDEV_RULE_FILE}"
        fi
    fi
    info "Workspace and reports were left untouched. Delete them manually if desired."
    exit 0
}

detect_distro() {
    if [ -r /etc/os-release ]; then
        # shellcheck disable=SC1091
        . /etc/os-release
        printf '%s %s' "${NAME:-Linux}" "${VERSION_ID:-}"
    else
        uname -s
    fi
}

find_binary() {
    local candidate
    for candidate in odt OpenDeviceToolkit.Cli opendevicektoolkit; do
        if [ -f "${PUBLISH_DIR}/${candidate}" ]; then
            printf '%s' "${candidate}"
            return 0
        fi
    done
    return 1
}

print_runtime_help() {
    cat <<'EOF'
  The installed program did not start. It most likely needs the .NET 8 runtime.

  Choose one of these (run them yourself; nothing is installed silently):

    Debian 12 / Ubuntu 22.04+:
      sudo apt update
      sudo apt install -y dotnet-runtime-8.0

    Any distribution, user-local:
      curl -sSL https://dot.net/v1/dotnet-install.sh -o /tmp/dotnet-install.sh
      bash /tmp/dotnet-install.sh --channel 8.0 --runtime dotnet --install-dir "$HOME/.dotnet"
      export PATH="$HOME/.dotnet:$PATH"

  Alternatively use the self-contained build:
      ./scripts/build-release.sh            # self-contained (default)
      ./scripts/install-linux.sh
EOF
}

printf '\nOpen Device Toolkit - Linux installer\n'
printf 'Host: %s | %s\n' "$(detect_distro)" "$(uname -m)"

if [ "${DO_UDEV}" -eq 1 ]; then
    install_udev_rules
    exit 0
fi

if [ "${DO_UNINSTALL}" -eq 1 ]; then
    do_uninstall
fi

if [ ! -d "${PUBLISH_DIR}" ]; then
    error "Publish directory not found: ${PUBLISH_DIR}"
    info "Build the CLI first: ./scripts/build-release.sh"
    exit 1
fi

BINARY_NAME="$(find_binary)" || {
    error "No 'odt' executable found in ${PUBLISH_DIR}"
    info "Run ./scripts/build-release.sh, or point --publish-dir at the publish output."
    exit 1
}

section "Checking prerequisites"
info "Distribution: $(detect_distro)"

if command -v dotnet >/dev/null 2>&1; then
    if dotnet --list-runtimes 2>/dev/null | grep -q 'Microsoft.NETCore.App 8\.'; then
        info ".NET 8 runtime: found"
    else
        warn ".NET 8 runtime not reported by 'dotnet --list-runtimes'."
        warn "A self-contained build works without it; a framework-dependent build needs it."
    fi
else
    info ".NET runtime: dotnet not on PATH (fine for a self-contained build)"
fi

if command -v adb >/dev/null 2>&1; then
    info "adb: $(command -v adb)"
else
    info "adb: not installed (Android features need it). Suggested command:"
    info "  sudo apt install -y adb       # or download Google platform-tools"
fi

section "Installing files"
mkdir -p "${LIB_DIR}" "${BIN_DIR}"
# Copy the whole publish output (the single-file app plus any sidecar files).
cp -a "${PUBLISH_DIR}/." "${LIB_DIR}/"
chmod +x "${LIB_DIR}/${BINARY_NAME}"
info "Installed to ${LIB_DIR}"

ln -sfn "../lib/opendevicektoolkit/${BINARY_NAME}" "${LAUNCHER}"
info "Linked ${LAUNCHER} -> ${LIB_DIR}/${BINARY_NAME}"

if [ "${CREATE_DESKTOP}" -eq 1 ]; then
    mkdir -p "${APPS_DIR}"
    cat > "${DESKTOP_FILE}" <<EOF
[Desktop Entry]
Type=Application
Version=1.0
Name=Open Device Toolkit
GenericName=Hardware diagnostics workbench
Comment=Inspect Android devices, validate firmware, and probe hardware from a terminal
Exec=${LIB_DIR}/${BINARY_NAME} --help
Path=${HOME}
Terminal=true
Categories=Utility;Development;Electronics;
Keywords=android;adb;fastboot;firmware;rp2040;hardware;
StartupNotify=false
EOF
    info "Created launcher entry ${DESKTOP_FILE}"
    info "Note: the desktop GUI is Windows-only; this launcher opens the odt CLI."
fi

section "Verifying the installation"
INSTALL_OK=0
if "${LIB_DIR}/${BINARY_NAME}" --version >/dev/null 2>&1; then
    VERSION_TEXT="$("${LIB_DIR}/${BINARY_NAME}" --version 2>/dev/null | head -n 1)"
    info "odt runs: ${VERSION_TEXT}"
    INSTALL_OK=1
else
    warn "'${BINARY_NAME} --version' failed."
    print_runtime_help
fi

section "Next steps"
if [ "${INSTALL_OK}" -eq 1 ]; then
    info "Run: odt --help"
fi
case ":${PATH}:" in
    *":${BIN_DIR}:"*) ;;
    *) info "Add ${BIN_DIR} to PATH for this session: export PATH=\"${BIN_DIR}:\$PATH\"" ;;
esac
info "Create the default workspace (~/OpenDeviceToolkit): odt workspace --create"
info "Check the environment:                            odt env"
info "Let a normal user reach USB devices:              sudo $0 --udev"
info "Install Android platform-tools if needed:         sudo apt install -y adb fastboot"
info "Windows 11 users get the GUI:                     see docs/INSTALL.md"

exit 0
