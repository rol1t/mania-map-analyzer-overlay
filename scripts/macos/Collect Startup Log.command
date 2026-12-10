#!/bin/bash
set -eu
umask 077

name="Mania Map Analyzer Overlay"
language=${LC_ALL:-${LC_MESSAGES:-${LANG:-}}}
if [[ -z "$language" || "$language" == C || "$language" == POSIX ]]; then
    language=$(/usr/bin/defaults read -g AppleLocale 2>/dev/null || true)
fi
message() {
    case "$language" in
        ru|ru[_.-]*) printf '%s\n' "$2" ;;
        *) printf '%s\n' "$1" ;;
    esac
}
here=$(cd "$(dirname "$0")" && pwd)
bundle=${1:-}
if [[ -z "$bundle" ]]; then
    for candidate in "$here/$name.app" "/Applications/$name.app" "$HOME/Applications/$name.app"; do
        if [[ -x "$candidate/Contents/MacOS/$name" ]]; then
            bundle=$candidate
            break
        fi
    done
fi
if [[ -z "$bundle" ]]; then
    prompt=$(message "Select Mania Map Analyzer Overlay.app" "Выберите приложение Mania Map Analyzer Overlay.app")
    bundle=$(/usr/bin/osascript -e 'on run argv' -e 'return POSIX path of (choose file of type {"com.apple.application-bundle"} with prompt (item 1 of argv))' -e 'end run' "$prompt")
fi
exe="$bundle/Contents/MacOS/$name"
if [[ ! -x "$exe" ]]; then
    message "Could not find the executable in the selected app." "В выбранном приложении не найден исполняемый файл." >&2
    exit 1
fi

work=$(mktemp -d "${TMPDIR:-/tmp}/mania-startup.XXXXXXXX")
report="$work/report"
mkdir "$report"
scrub() { LC_ALL=C sed -E "s/[mM][tT]_[^[:space:]\"'<>]+/[redacted]/g"; }
collect() {
    local dir="$report/$1" log="$2/application.log" bytes=0 current pid file i
    shift 2
    mkdir "$dir"
    if [[ -f "$log" ]]; then bytes=$(wc -c < "$log"); fi
    touch "$work/start"
    DOTNET_EnableEventPipe=1 DOTNET_EventPipeOutputStreaming=1 DOTNET_EventPipeCircularMB=10 \
        DOTNET_EventPipeConfig='Microsoft-Windows-DotNETRuntime:10:5' \
        DOTNET_EventPipeOutputPath="$work/jit-{pid}.nettrace" "$exe" "$@" > "$work/console.txt" 2>&1 &
    pid=$!
    status=0
    wait "$pid" || status=$?
    printf 'PID %s\nExit status %s\n' "$pid" "$status" > "$dir/launch.txt"
    scrub < "$work/console.txt" > "$dir/console.txt"
    if [[ -f "$log" ]]; then
        current=$(wc -c < "$log")
        if ((current < bytes)); then bytes=0; fi
        tail -c "+$((bytes + 1))" "$log" | tail -c 2097152 | scrub > "$dir/application.log"
    fi
    if [[ -f "$work/jit-$pid.nettrace" ]]; then
        mv "$work/jit-$pid.nettrace" "$dir/jit.nettrace"
    fi
    if ((status != 0)); then
        for ((i=0; i<15; i++)); do
            for file in "$HOME/Library/Logs/DiagnosticReports/$name"*.ips; do
                if [[ -f "$file" && "$file" -nt "$work/start" ]] &&
                    grep -Eq "\"pid\"[[:space:]]*:[[:space:]]*$pid[[:space:]]*[,}]" "$file"; then
                    cp "$file" "$dir/crash.ips"
                    return
                fi
            done
            sleep 1
        done
    fi
}

/usr/bin/sw_vers > "$report/system.txt"
/usr/bin/shasum -a 256 "$exe" | cut -c 1-64 > "$report/executable-sha256.txt"
message "Starting the app. If it opens normally, quit it to finish collecting the report." \
    "Запускаем приложение. Если оно откроется, завершите его через ⌘Q, чтобы сохранить отчёт."
collect normal "$HOME/Library/Application Support/ManiaMapAnalyzerOverlay"
if ((status != 0)) && [[ $(/usr/libexec/PlistBuddy -c 'Print :MMASupportsDiagnosticProfile' "$bundle/Contents/Info.plist" 2>/dev/null || true) == true ]]; then
    message "Retrying with a temporary app profile. If it opens, quit the app to finish." \
        "Повторяем запуск с временным профилем. Если приложение откроется, завершите его через ⌘Q."
    collect clean "$work/profile" --diagnostic-profile "$work/profile"
fi
destination="$HOME/Desktop"
if [[ ! -d "$destination" || ! -w "$destination" ]]; then destination="$HOME"; fi
archive="$destination/Mania-startup-$(date +%Y%m%d-%H%M%S)-$$.zip"
/usr/bin/ditto -c -k "$report" "$archive"
message "Diagnostic ZIP: $archive" "Архив с отчётом сохранён: $archive"
# Temporary files belong exclusively to this execution.
rm -rf -- "$work"
