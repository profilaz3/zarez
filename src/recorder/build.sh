#!/usr/bin/env bash
set -eu
cd "$(dirname "$0")"
compiler=x86_64-w64-mingw32-g++-posix
cc=x86_64-w64-mingw32-gcc-posix
tmp=$(mktemp -d)
trap 'rm -rf "$tmp"' EXIT
: "${NATIVE_UI:?Run ../windows/build.sh, which prepares the artwork}"
x86_64-w64-mingw32-windres -I. --preprocessor="$cc" --preprocessor-arg=-E --preprocessor-arg=-xc "$NATIVE_UI/app.rc" -O coff -o "$tmp/res.o"
flags=(-std=c++17 -DUNICODE -O2 -Wall -Wextra -Wno-missing-field-initializers -I. -I.. -I"$NATIVE_UI")
"$compiler" "${flags[@]}" -Wno-unknown-pragmas -c ../windows/host.cpp -o "$tmp/desktop.o"
"$compiler" "${flags[@]}" -c worker.cpp -o "$tmp/worker.o"
"$compiler" "${flags[@]}" -c writer.cpp -o "$tmp/writer.o"
"$compiler" "${flags[@]}" -c media_buttons.cpp -o "$tmp/media_buttons.o"
"$compiler" "${flags[@]}" -municode -mwindows -static -s dictate.cpp "$tmp"/*.o \
    -lole32 -loleaut32 -ladvapi32 -lwinmm -lshell32 -lgdi32 -lshlwapi -lversion -luuid -lruntimeobject -lwtsapi32 -lhid -lwinhttp -lbcrypt -lshcore \
    -o "${OUTDIR:?Choose an output directory}/CohereDictation.exe"
