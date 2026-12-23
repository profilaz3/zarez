#!/usr/bin/env bash
set -eu
cd "$(dirname "$0")"
compiler=x86_64-w64-mingw32-g++-posix
cc=x86_64-w64-mingw32-gcc-posix
tmp=$(mktemp -d)
trap 'rm -rf "$tmp"' EXIT
desktop=desktop.cpp
native_flags=()
native_libs=()
if [[ -n "${NATIVE_UI:-}" ]]; then
    desktop=windows/host.cpp
    native_libs=(-lshcore)
    native_flags=(-DNATIVE_UI -I"$NATIVE_UI")
    if [[ "${TEST_DESKTOP_RUNTIME:-}" == 1 ]]; then native_flags+=(-DTEST_DESKTOP_RUNTIME); fi
    cp "$NATIVE_UI/app.rc" "$tmp/full.rc"
else
    python3 studio/bundle.py "$tmp/ui.html"
    cp app.rc "$tmp/full.rc"
    printf '\n20 RCDATA "%s/ui.html"\n' "$tmp" >> "$tmp/full.rc"
fi
x86_64-w64-mingw32-windres -I. --preprocessor="$cc" --preprocessor-arg=-E --preprocessor-arg=-xc "$tmp/full.rc" -O coff -o "$tmp/res.o"
flags=(-std=c++17 -DUNICODE -O2 -Wall -Wextra -Wno-missing-field-initializers -I. "${native_flags[@]}")
"$compiler" "${flags[@]}" -Wno-unknown-pragmas -c "$desktop" -o "$tmp/desktop.o"
"$compiler" "${flags[@]}" -c worker.cpp -o "$tmp/worker.o"
"$compiler" "${flags[@]}" -c writer.cpp -o "$tmp/writer.o"
"$compiler" "${flags[@]}" -c media_buttons.cpp -o "$tmp/media_buttons.o"
"$compiler" "${flags[@]}" -municode -mwindows -static -s dictate.cpp "$tmp"/*.o \
    -lole32 -loleaut32 -ladvapi32 -lwinmm -lshell32 -lgdi32 -lshlwapi -lversion -luuid -lruntimeobject -lwtsapi32 -lhid -lwinhttp -lbcrypt "${native_libs[@]}" \
    -o "${OUTDIR:-..}/CohereDictation.exe"
