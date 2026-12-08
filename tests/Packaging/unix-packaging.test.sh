#!/usr/bin/env bash

set -Eeuo pipefail
IFS=$'\n\t'
repo_root="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/../.." && pwd -P)"
mkdir -p -- "$repo_root/artifacts"
fixture_root="$(mktemp -d "$repo_root/artifacts/packaging-tests.XXXXXX")"
[[ "$fixture_root" == "$repo_root/artifacts/packaging-tests."* ]] || exit 1
trap 'rm -rf -- "$fixture_root"' EXIT
fixture_repo="$fixture_root/repo with spaces"
mkdir -p -- "$fixture_repo/scripts" "$fixture_repo/payload"
cp -- "$repo_root/scripts/package.sh" "$repo_root/scripts/unix-common.sh" "$fixture_repo/scripts/"
printf '2.5.0\n' > "$fixture_repo/VERSION"
printf '#!/usr/bin/env bash\nexit 0\n' > "$fixture_repo/payload/Mania Map Analyzer Overlay"
chmod +x "$fixture_repo/payload/Mania Map Analyzer Overlay"

fail() {
    printf 'FAIL: %s\n' "$1" >&2
    exit 1
}

expect_failure() {
    if bash "$fixture_repo/scripts/package.sh" "$@" > "$fixture_root/error.log" 2>&1; then
        fail "Expected packaging to reject: $*"
    fi
}

# Existing directories, missing parents, '..', and spaces work on BSD and GNU tools.
resolved="$(
    source "$fixture_repo/scripts/unix-common.sh"
    repo_root="$fixture_repo"
    die() { fail "$1"; }
    resolve_path 'missing/../new output/child'
)"
[[ "$resolved" == "$fixture_repo/new output/child" ]] || fail "Portable path resolution: $resolved"

bash "$fixture_repo/scripts/package.sh" --runtime linux-x64 --payload payload
archive="$fixture_repo/artifacts/Mania-Map-Analyzer-Overlay-2.5.0-linux-x64.tar.gz"
[[ -f "$archive" ]] || fail "Linux archive is missing"
mkdir -- "$fixture_root/extracted"
tar -xzf "$archive" -C "$fixture_root/extracted"
[[ -x "$fixture_root/extracted/Mania Map Analyzer Overlay" ]] || fail "Archive lost executable permissions"
[[ "$(find "$fixture_root/extracted" -type f | wc -l)" -eq 1 ]] || fail "Archive has unexpected files"

expect_failure --runtime win-x64 --payload payload
expect_failure --runtime osx-unknown --payload payload
expect_failure --payload '..'
expect_failure --payload 'missing/../../payload'
expect_failure --version '../outside' --payload payload
ln -s -- "$fixture_root/extracted" "$fixture_repo/escape"
if [[ -L "$fixture_repo/escape" ]]; then
    expect_failure --payload escape
else
    printf 'Skipping symlink check: this host copies symlinks.\n'
fi
printf 'unexpected\n' > "$fixture_repo/payload/extra.txt"
expect_failure --payload payload
rm -- "$fixture_repo/payload/extra.txt"
printf 'native library placeholder\n' > "$fixture_repo/payload/libAvaloniaNative.dylib"
expect_failure --runtime linux-x64 --payload payload
(
    source "$fixture_repo/scripts/unix-common.sh"
    die() { fail "$1"; }
    validate_payload "$fixture_repo/payload" osx-arm64
)
mkdir -- "$fixture_repo/payload/unexpected-directory"
if (
    source "$fixture_repo/scripts/unix-common.sh"
    die() { exit 1; }
    validate_payload "$fixture_repo/payload" osx-arm64
); then
    fail "macOS payload validation accepted an unexpected directory"
fi
[[ -z "$(find "$fixture_repo/artifacts" -name '.installer-stage-*' -print)" ]] || fail "Staging directory leaked"
# Run the real build entry point against a throwaway repository with source files.
cp -- "$repo_root/scripts/build.sh" "$fixture_repo/scripts/"
mkdir -p -- "$fixture_repo/src/Avalonia" "$fixture_repo/src/Updater"
touch "$fixture_repo/src/Avalonia/ManiaMapAnalyzerOverlay.Avalonia.csproj" "$fixture_repo/src/Updater/ManiaMapAnalyzerOverlay.Updater.csproj"
printf 'keep me' > "$fixture_repo/src/.user-file"
runtime=linux-x64
[[ "$(uname -s)" != Darwin ]] || runtime=osx-arm64
if bash "$fixture_repo/scripts/build.sh" --runtime "$runtime" --output src > "$fixture_root/build.log" 2>&1; then
    fail "Build accepted the source directory as output"
fi
grep -q 'Payload launcher is missing' "$fixture_root/build.log" || fail "Unexpected build error"
[[ "$(cat "$fixture_repo/src/.user-file")" == "keep me" ]] || fail "Build removed unrelated files"
printf 'Unix packaging tests passed.\n'
