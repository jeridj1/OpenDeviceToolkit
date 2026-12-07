#!/usr/bin/env bash
#
# Open Device Toolkit - release build
#
# Publishes both supported entry points:
#   * Linux  : the `odt` command-line application (self-contained folder;
#              native speech libraries need real files on disk)
#   * Windows: the WinForms GUI (self-contained single file)
#
# Requires the .NET 8 SDK. Building the Windows GUI from Linux/macOS works
# because the build sets EnableWindowsTargeting.
#
# Usage:
#   ./scripts/build-release.sh                    # self-contained, both targets
#   ./scripts/build-release.sh --framework-dependent
#   ./scripts/build-release.sh --skip-windows
#   ./scripts/build-release.sh --skip-linux
#

set -euo pipefail

SCRIPT_DIR="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd -- "$SCRIPT_DIR/.." && pwd)"
OUTPUT_ROOT="${REPO_ROOT}/artifacts"

SELF_CONTAINED=true
BUILD_LINUX=1
BUILD_WINDOWS=1
BUILD_INSTALLER=1

usage() {
    cat <<'EOF'
Open Device Toolkit - release build

Options:
  --framework-dependent   Publish without bundling the .NET runtime
                          (smaller output; the target needs .NET 8 installed)
  --skip-linux            Do not build the Linux CLI
  --skip-windows          Do not build the Windows GUI
  --skip-installer        Do not build the one-click setup programs
  -h, --help              Show this help

Outputs:
  artifacts/dist/         OpenDeviceToolkit-<version>-<platform>-Setup.zip
                          (one file inside: run it and it installs everything)
  artifacts/linux-x64/    odt plus its native speech libraries (a folder, not one file)
  artifacts/win-x64/      OpenDeviceToolkit.App.exe (copy the folder to Windows)
EOF
}

while [ "$#" -gt 0 ]; do
    case "$1" in
        --framework-dependent) SELF_CONTAINED=false; shift ;;
        --skip-linux) BUILD_LINUX=0; shift ;;
        --skip-windows) BUILD_WINDOWS=0; shift ;;
        --skip-installer) BUILD_INSTALLER=0; shift ;;
        -h|--help) usage; exit 0 ;;
        *) echo "Unknown option: $1" >&2; usage; exit 2 ;;
    esac
done

if ! command -v dotnet >/dev/null 2>&1; then
    echo "ERROR: dotnet was not found on PATH. Install the .NET 8 SDK:" >&2
    echo "  https://dotnet.microsoft.com/download/dotnet/8.0" >&2
    exit 1
fi

dotnet --version

VERSION="$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' \
    "${REPO_ROOT}/src/OpenDeviceToolkit.Cli/OpenDeviceToolkit.Cli.csproj" | head -n 1)"
VERSION="${VERSION:-0.9.0}"

# The CLI carries a native inference library (Whisper). Single-file bundling
# does not give that library a real path to load from, so the CLI ships as a
# folder; scripts/install-linux.sh copies the whole folder.
CLI_ARGS=(--self-contained "${SELF_CONTAINED}" -p:PublishSingleFile=false -p:PublishTrimmed=false)
# The WinForms GUI has no native dependencies and stays a single executable.
GUI_ARGS=(--self-contained "${SELF_CONTAINED}" -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:PublishTrimmed=false)

publish() {
    local project="$1" rid="$2" out="$3"; shift 3
    echo
    echo "== Publishing ${project} (${rid}) -> ${out} =="
    rm -rf "${out}"
    dotnet publish "${REPO_ROOT}/${project}" \
        --configuration Release \
        --runtime "${rid}" \
        "$@" \
        -p:EnableWindowsTargeting=true \
        --output "${out}"
}

verify_file() {
    local path="$1"
    if [ ! -f "${path}" ]; then
        echo "ERROR: expected output missing: ${path}" >&2
        exit 1
    fi
    local size
    size="$(du -h "${path}" | cut -f1)"
    echo "  OK  ${path} (${size})"
}

echo "Open Device Toolkit release build"
echo "Repository: ${REPO_ROOT}"
echo "Version:    ${VERSION}"
echo "Mode: $([ "${SELF_CONTAINED}" = true ] && echo 'self-contained' || echo 'framework-dependent')"

if [ "${BUILD_LINUX}" -eq 1 ]; then
    if [ ! -d "${REPO_ROOT}/src/OpenDeviceToolkit.Cli" ]; then
        echo "ERROR: src/OpenDeviceToolkit.Cli does not exist; cannot build the Linux CLI." >&2
        exit 1
    fi
    publish "src/OpenDeviceToolkit.Cli/OpenDeviceToolkit.Cli.csproj" "linux-x64" "${OUTPUT_ROOT}/linux-x64" "${CLI_ARGS[@]}"
    verify_file "${OUTPUT_ROOT}/linux-x64/odt"
    chmod +x "${OUTPUT_ROOT}/linux-x64/odt"

    # Keep only the native libraries for this machine's runtime; the speech
    # package otherwise ships every platform's binaries.
    if [ -d "${OUTPUT_ROOT}/linux-x64/runtimes" ]; then
        find "${OUTPUT_ROOT}/linux-x64/runtimes" -mindepth 1 -maxdepth 1 \
            ! -name 'linux-x64' -exec rm -rf {} +
    fi

    # Voice must work in the shipped artifact, not just in a dev build. Missing
    # native libraries only fail at run time, so verify they are present.
    if [ ! -f "${OUTPUT_ROOT}/linux-x64/runtimes/linux-x64/libwhisper.so" ]; then
        echo "ERROR: the published odt is missing libwhisper.so; voice would fail at run time." >&2
        exit 1
    fi
    echo "  OK  speech runtime present (runtimes/linux-x64/libwhisper.so)"
    echo "  OK  total size: $(du -sh "${OUTPUT_ROOT}/linux-x64" | cut -f1)"

    # The desktop app is the same Avalonia build for both platforms; it is a
    # folder because Skia ships native libraries.
    publish "src/OpenDeviceToolkit.Desktop/OpenDeviceToolkit.Desktop.csproj" "linux-x64" "${OUTPUT_ROOT}/desktop-linux-x64" \
        --self-contained true -p:PublishSingleFile=false -p:PublishTrimmed=false
    verify_file "${OUTPUT_ROOT}/desktop-linux-x64/OpenDeviceToolkit.Desktop"
    chmod +x "${OUTPUT_ROOT}/desktop-linux-x64/OpenDeviceToolkit.Desktop"
    echo "  OK  desktop app: $(du -sh "${OUTPUT_ROOT}/desktop-linux-x64" | cut -f1)"
fi

if [ "${BUILD_WINDOWS}" -eq 1 ]; then
    publish "src/OpenDeviceToolkit.App/OpenDeviceToolkit.App.csproj" "win-x64" "${OUTPUT_ROOT}/win-x64" "${GUI_ARGS[@]}"
    verify_file "${OUTPUT_ROOT}/win-x64/OpenDeviceToolkit.App.exe"

    # Windows users who want offline voice input use the CLI: the WinForms GUI
    # keeps its original keyword speech commands.
    publish "src/OpenDeviceToolkit.Cli/OpenDeviceToolkit.Cli.csproj" "win-x64" "${OUTPUT_ROOT}/win-cli-x64" "${CLI_ARGS[@]}"
    verify_file "${OUTPUT_ROOT}/win-cli-x64/odt.exe"

    # Same native-library check as the Linux build: voice must work in the
    # shipped artifact, not only in a development build.
    if [ -d "${OUTPUT_ROOT}/win-cli-x64/runtimes" ]; then
        find "${OUTPUT_ROOT}/win-cli-x64/runtimes" -mindepth 1 -maxdepth 1 \
            ! -name 'win-x64' -exec rm -rf {} +
    fi
    if [ ! -f "${OUTPUT_ROOT}/win-cli-x64/runtimes/win-x64/whisper.dll" ]; then
        echo "ERROR: the published odt.exe is missing runtimes/win-x64/whisper.dll; voice would fail at run time." >&2
        exit 1
    fi
    echo "  OK  Windows speech runtime present"

    publish "src/OpenDeviceToolkit.Desktop/OpenDeviceToolkit.Desktop.csproj" "win-x64" "${OUTPUT_ROOT}/desktop-win-x64" \
        --self-contained true -p:PublishSingleFile=false -p:PublishTrimmed=false
    verify_file "${OUTPUT_ROOT}/desktop-win-x64/OpenDeviceToolkit.Desktop.exe"
fi

if [ "${BUILD_INSTALLER}" -eq 1 ]; then
    echo
    echo "== Building one-click installers =="
    if [ "${BUILD_LINUX}" -eq 1 ]; then
        "${SCRIPT_DIR}/build-installer.sh" \
            --platform linux-x64 --version "${VERSION}" \
            --cli "${OUTPUT_ROOT}/linux-x64" --desktop "${OUTPUT_ROOT}/desktop-linux-x64" \
            --out "${OUTPUT_ROOT}/dist"
    fi
    if [ "${BUILD_WINDOWS}" -eq 1 ]; then
        "${SCRIPT_DIR}/build-installer.sh" \
            --platform win-x64 --version "${VERSION}" \
            --app "${OUTPUT_ROOT}/win-x64" --cli "${OUTPUT_ROOT}/win-cli-x64" \
            --desktop "${OUTPUT_ROOT}/desktop-win-x64" \
            --out "${OUTPUT_ROOT}/dist"
    fi
fi

echo
echo "Done. Next steps:"
if [ "${BUILD_INSTALLER}" -eq 1 ]; then
    echo "  Download: artifacts/dist/*-Setup.zip"
    echo "            Unzip, then run the single setup program inside it."
fi
if [ "${BUILD_LINUX}" -eq 1 ]; then
    echo "  Linux (from source): ./scripts/install-linux.sh"
fi
if [ "${BUILD_WINDOWS}" -eq 1 ]; then
    echo "  Windows GUI files:  artifacts/win-x64/OpenDeviceToolkit.App.exe"
fi
