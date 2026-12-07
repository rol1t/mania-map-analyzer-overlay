#!/usr/bin/env bash

# Resolve missing output directories without GNU realpath -m (absent on macOS).
# Existing ancestors are resolved physically so symlinks cannot escape the repo.
resolve_path() (
    local candidate="$1"
    local segment
    local result
    local missing=(".")
    [[ "$candidate" = /* ]] || candidate="$repo_root/$candidate"
    while [[ ! -e "$candidate" && ! -L "$candidate" ]]; do
        missing=("$(basename "$candidate")" "${missing[@]}")
        candidate="$(dirname "$candidate")"
    done
    [[ -d "$candidate" ]] || die "Path ancestor is not a directory: $candidate"
    result="$(cd -- "$candidate" && pwd -P)"
    for segment in "${missing[@]}"; do
        case "$segment" in
            ''|.) ;;
            ..) result="$(dirname "$result")" ;;
            *) result="${result%/}/$segment" ;;
        esac
    done
    printf '%s\n' "$result"
)

validate_unix_runtime() {
    case "$runtime_identifier" in
        linux-x64|linux-arm64|osx-x64|osx-arm64) ;;
        *) die "Supported runtimes: linux-x64, linux-arm64, osx-x64, osx-arm64." ;;
    esac
}

# macOS keeps native UI libraries outside the .NET bundle so they can be signed.
# Linux retains the existing single-executable distribution contract.
validate_payload() (
    local payload_path="$1"
    local runtime="$2"
    local launcher="$payload_path/Mania Map Analyzer Overlay"
    local entry
    [[ -f "$launcher" && -x "$launcher" ]] || die "Payload launcher is missing or not executable: $launcher"
    shopt -s dotglob nullglob
    for entry in "$payload_path"/*; do
        [[ -f "$entry" && ! -L "$entry" ]] || die "Unexpected payload entry: $entry"
        [[ "$entry" == "$launcher" ]] && continue
        if [[ "$runtime" == osx-* && "$entry" == "$payload_path"/lib*.dylib ]]; then
            continue
        fi
        die "Unexpected payload file: $entry"
    done
)
