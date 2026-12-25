#!/usr/bin/env bash
# Cross-build button, prompt and layered-window fixtures. No model or mic needed.
set -eu
cd "$(dirname "$0")"
include=(-I../src/recorder -I../src)
tmp=$(mktemp -d)
trap 'rm -rf "$tmp"' EXIT
compiler=x86_64-w64-mingw32-g++-posix
flags=(-std=c++17 -O2 -Wall -Wextra -Werror -static "${include[@]}")
"$compiler" "${flags[@]}" test_media_windows.cpp -o "$tmp/media.exe" -lole32 -luuid -lruntimeobject
"$compiler" "${flags[@]}" test_controller_windows.cpp -o "$tmp/controller.exe" -lhid
"$compiler" "${flags[@]}" test_prompt_windows.cpp -o "$tmp/prompts.exe"
"$compiler" "${flags[@]}" test_budget_windows.cpp -o "$tmp/budget.exe"
"$compiler" "${flags[@]}" test_audio_files_windows.cpp -o "$tmp/audio.exe" -lole32 -luuid
"$compiler" "${flags[@]}" -DUNICODE test_earlier_windows.cpp -o "$tmp/earlier.exe" -lole32 -luuid -lshell32
printf '1 ICON "%s/windows/App.ico"\n' "$(cd ../src && pwd)" > "$tmp/icon.rc"
x86_64-w64-mingw32-windres --preprocessor=x86_64-w64-mingw32-gcc-posix \
    --preprocessor-arg=-E --preprocessor-arg=-xc "$tmp/icon.rc" -O coff -o "$tmp/icon.o"
"$compiler" "${flags[@]}" -DUNICODE IndicatorTests.cpp \
    "$tmp/icon.o" -o "$tmp/indicator.exe" -lgdi32 -luser32
(cd "$tmp" && "${WINELOADER:-wine}" ./prompts.exe)
"${WINELOADER:-wine}" "$tmp/budget.exe"
"${WINELOADER:-wine}" "$tmp/indicator.exe"
"${WINELOADER:-wine}" "$tmp/media.exe"
"${WINELOADER:-wine}" "$tmp/controller.exe"
"${WINELOADER:-wine}" "$tmp/audio.exe"
"${WINELOADER:-wine}" "$tmp/earlier.exe"
