#!/usr/bin/env bash

set -Eeuo pipefail
IFS=$'\n\t'

script_dir="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd -P)"
repo_root="$(cd -- "${script_dir}/.." && pwd -P)"
source "$script_dir/unix-common.sh"
version=""
runtime_identifier="linux-x64"
payload_directory="artifacts/payload"

usage() {
    cat <<'EOF'
Usage: scripts/package.sh [options]

Options:
  -v, --version <version>  Release version (default: VERSION file)
  -r, --runtime <rid>      linux-x64, linux-arm64, osx-x64, osx-arm64 (default: linux-x64)
  -p, --payload <path>     Payload directory (default: artifacts/payload)
  -h, --help               Show this help
EOF
}

die() {
    printf 'Error: %s\n' "$1" >&2
    exit 1
}

version_file="$repo_root/VERSION"
[[ -f "$version_file" ]] || die "Canonical VERSION file was not found: $version_file"
version="$(tr -d '\r\n' < "$version_file")"
[[ -n "$version" ]] || die "Canonical VERSION file is empty: $version_file"

while (($# > 0)); do
    case "$1" in
        -v|--version)
            (($# >= 2)) || die "${1} requires a value."
            version="$2"
            shift 2
            ;;
        -r|--runtime)
            (($# >= 2)) || die "${1} requires a value."
            runtime_identifier="$2"
            shift 2
            ;;
        -p|--payload)
            (($# >= 2)) || die "${1} requires a value."
            payload_directory="$2"
            shift 2
            ;;
        -h|--help)
            usage
            exit 0
            ;;
        *)
            die "Unknown argument: $1"
            ;;
    esac
done

validate_unix_runtime
[[ "$version" != */* && "$version" != *\\* && "$version" != *' '* ]] \
    || die "Version must not contain path separators or spaces."

artifacts_path="$(resolve_path "$repo_root/artifacts")"
payload_path="$(resolve_path "$payload_directory")"
repo_prefix="$repo_root/"

[[ "$artifacts_path" == "$repo_prefix"* ]] || die "Artifacts directory must be inside the repository."
[[ "$payload_path" == "$repo_prefix"* ]] || die "Payload directory must be inside the repository."
[[ ! -L "$artifacts_path" ]] || die "Artifacts directory cannot be a symbolic link."
[[ ! -L "$payload_path" ]] || die "Payload directory cannot be a symbolic link."

launcher_binary="$payload_path/Mania Map Analyzer Overlay"
[[ -f "$launcher_binary" ]] || die "Build the launcher payload before packaging the application package."
[[ -x "$launcher_binary" ]] || die "The launcher is not executable: $launcher_binary"
validate_payload "$payload_path" "$runtime_identifier"

mkdir -p -- "$artifacts_path"
staging_path="$(mktemp -d "$artifacts_path/.installer-stage-${version}-${runtime_identifier}.XXXXXX")"
cleanup() {
    rm -rf -- "$staging_path"
}
trap cleanup EXIT

if [[ "$runtime_identifier" == osx-* ]]; then
    [[ "$(uname -s)" == Darwin ]] || die "Package macOS applications on a Mac to sign the app bundle."
    [[ "$version" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]] || die "macOS bundle version must have three numeric components."
    bundle_name="Mania Map Analyzer Overlay.app"
    bundle_path="$staging_path/$bundle_name"
    mkdir -p -- "$bundle_path/Contents/MacOS" "$bundle_path/Contents/Resources"
    cp -p -- "$payload_path/"* "$bundle_path/Contents/MacOS/"
    iconset="$staging_path/AppIcon.iconset"
    mkdir -p -- "$iconset"
    for size in 16 32 128 256 512; do
        for scale in 1 2; do
            pixels=$((size * scale))
            suffix=""
            if [[ "$scale" == 2 ]]; then suffix="@2x"; fi
            sips -z "$pixels" "$pixels" "$repo_root/docs/images/dan-black-hole-concept.png" \
                --out "$iconset/icon_${size}x${size}${suffix}.png" >/dev/null
        done
    done
    iconutil -c icns "$iconset" -o "$bundle_path/Contents/Resources/AppIcon.icns"
    sed "s/@VERSION@/$version/g" "$script_dir/macos/Info.plist" > "$bundle_path/Contents/Info.plist"
    plutil -lint "$bundle_path/Contents/Info.plist"
    # Ad-hoc signing enables local execution, including Apple Silicon. A public
    # Developer ID signature and notarization require the maintainer's identity.
    for library in "$bundle_path/Contents/MacOS/"lib*.dylib; do
        [[ -f "$library" ]] || continue
        codesign --force --sign - "$library"
        codesign --verify --strict "$library"
    done
    codesign --force --sign - "$bundle_path"
    codesign --verify --strict "$bundle_path"
    archive_path="$artifacts_path/Mania-Map-Analyzer-Overlay-${version}-${runtime_identifier}.zip"
    rm -f -- "$archive_path"
    ditto -c -k --keepParent "$bundle_path" "$archive_path"
else
    cp -a -- "$payload_path/." "$staging_path/"
    archive_path="$artifacts_path/Mania-Map-Analyzer-Overlay-${version}-${runtime_identifier}.tar.gz"
    rm -f -- "$archive_path"
    tar -C "$staging_path" -czf "$archive_path" .
fi

if find "$staging_path" -type f \( -name '*.cmd' -o -name '*.ps1' \) -print -quit | grep -q .; then
    die "Runtime package must not contain .cmd or .ps1 files."
fi

printf 'Application package created: %s\n' "$archive_path"
