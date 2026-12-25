#!/usr/bin/env bash
# Cross-build the Win32 recorder, WPF desktop and installer. All build
# intermediates stay outside the install tree, including generated fonts.
set -euo pipefail
src=$(cd "$(dirname "$0")" && pwd)
tests_dir=$(cd "$src/../../tests" && pwd)
tests=false
if [[ ${1:-} == --tests ]]; then
    tests=true
    shift
    : "${1:?Choose a directory for the test application}"
fi
output=${1:-"$src/../../out"}
: "${FRAMEWORK48:?Set FRAMEWORK48 to the .NET Framework 4.8 reference assemblies directory}"
: "${ROSLYN:?Set ROSLYN to the directory containing csc.dll}"
DOTNET=${DOTNET:-dotnet}
export PYTHONDONTWRITEBYTECODE=1
temp=$(mktemp -d)
trap 'rm -rf "$temp"' EXIT
export NATIVE_UI="$temp/art"
export OUTDIR="$temp/windows"
mkdir -p "$NATIVE_UI" "$OUTDIR"/{Desktop,installer}
cp "$src/App.ico" "$NATIVE_UI/app.ico"
python3 "$src/art.py" "$NATIVE_UI"
g++ -std=c++17 -O2 -Wall -Wextra -Werror "$src/catalog.cpp" -o "$temp/catalog"
"$temp/catalog" >"$NATIVE_UI/Catalog.cs"
"$temp/catalog" --speech >"$OUTDIR/Speech-Models.txt"
"$temp/catalog" --writers >"$OUTDIR/writers.tsv"
# Use Khronos headers at build time. The runtime loader is optional.
vk=${VULKAN_HEADERS:-/usr/include}
mkdir "$temp/api"
ln -s "$vk/vulkan" "$temp/api/vulkan"
ln -s "$vk/vk_video" "$temp/api/vk_video"
x86_64-w64-mingw32-windres --preprocessor=x86_64-w64-mingw32-gcc-posix \
    --preprocessor-arg=-E --preprocessor-arg=-xc "$NATIVE_UI/hardware.rc" -O coff -o "$temp/hardware.o"
x86_64-w64-mingw32-g++-posix -std=c++17 -Os -s -static -Wall -Wextra -Werror \
    -I"$temp/api" "$src/hardware.cpp" "$temp/hardware.o" -o "$OUTDIR/Desktop/Hardware.exe" -ldxgi -luuid
python3 "$src/fonts.py" "$OUTDIR/Desktop/Fonts"
cp -R "$OUTDIR/Desktop/Fonts" "$OUTDIR/installer/"

refs=()
for lib in mscorlib System System.Core System.Xml System.Runtime.Serialization WindowsBase System.Xaml PresentationCore PresentationFramework System.IO.Compression System.Security UIAutomationClient UIAutomationTypes; do
    refs+=("-reference:$FRAMEWORK48/$lib.dll")
done
compile_wpf() {
    local dest="$OUTDIR/$1.exe"
    shift
    "$DOTNET" "$ROSLYN/csc.dll" -nologo -noconfig -nostdlib+ -langversion:10 \
        -platform:x64 -target:winexe -deterministic+ -optimize+ "${refs[@]}" \
        "-win32manifest:$src/App.manifest" "-win32icon:$src/App.ico" \
        "-resource:$src/Controls.xaml,Controls.xaml" "-out:$dest" "$@" \
        "$NATIVE_UI"/{Brand,AssemblyInfo,Catalog}.cs
    cp "$src/App.config" "$dest.config"
}
if [[ $tests != true ]]; then
    printf '1 ICON "%s/app.ico"\n1 24 "%s/App.manifest"\n' "$NATIVE_UI" "$src" > "$NATIVE_UI/capture.rc"
    x86_64-w64-mingw32-windres --preprocessor=x86_64-w64-mingw32-gcc-posix \
        --preprocessor-arg=-E --preprocessor-arg=-xc "$NATIVE_UI/capture.rc" -O coff -o "$temp/capture.o"
    x86_64-w64-mingw32-g++-posix -std=c++17 -Os -s -static -Wall -Wextra -Werror \
        -I"$src/.." "$src/meetings/Capture.cpp" "$temp/capture.o" -o "$OUTDIR/Desktop/Capture.exe" \
        -lole32 -luuid
fi
meet_files=("$src"/meet/{MeetWire,MeetLink,MeetTimeline}.cs)
"$DOTNET" "$ROSLYN/csc.dll" -nologo -noconfig -nostdlib+ -langversion:10 \
    -platform:x64 -target:winexe -deterministic+ -optimize+ "${refs[@]}" \
    "-win32manifest:$src/App.manifest" "-win32icon:$src/App.ico" \
    "-out:$OUTDIR/Desktop/MeetBridge.exe" "$src"/meet/{MeetWire,MeetHost}.cs "$NATIVE_UI/AssemblyInfo.cs"
cp "$src/App.config" "$OUTDIR/Desktop/MeetBridge.exe.config"
cp "$src/meet/com.zarez.meet.json" "$OUTDIR/Desktop/"
if [[ $tests == true ]]; then
    compile_wpf Desktop/Screens -define:WINDOW_TESTS -target:exe \
        "$src"/*.cs "$src"/meetings/{Session,Names,Library,Export,AutoExport,AudioPlayer}.cs "${meet_files[@]}" "$src"/installer/{RetainedFiles,Folders}.cs \
        "$tests_dir"/{WindowTests,RecordingLibraryTests,SelectionTests,DesktopFeatureTests}.cs "$tests_dir/MeetUiTests.cs" "$NATIVE_UI/Checks.cs"
    mkdir -p "$output"
    cp -R "$OUTDIR"/Desktop/. "$output/"
    cp "$tests_dir/state.json" "$output/"
    exit 0
fi
compile_wpf Desktop/Studio "$src"/*.cs "$src"/meetings/{Session,Names,Library,Export,AutoExport,AudioPlayer}.cs "${meet_files[@]}" "$src"/installer/Folders.cs "$NATIVE_UI/Checks.cs"
compile_wpf installer/Install "$src"/{Surface,Theme,Art,Hardware,SpeechModels,ModelNotes}.cs "$src"/installer/*.cs

bash "$src/../recorder/build.sh"
printf '1 ICON "%s/app.ico"\n1 24 "%s/App.manifest"\n' "$NATIVE_UI" "$src" > "$NATIVE_UI/launcher.rc"
x86_64-w64-mingw32-windres --preprocessor=x86_64-w64-mingw32-gcc-posix \
    --preprocessor-arg=-E --preprocessor-arg=-xc "$NATIVE_UI/launcher.rc" -O coff -o "$temp/launcher.o"
x86_64-w64-mingw32-g++-posix -I"$NATIVE_UI" -DUNICODE -std=c++17 -mwindows \
    -municode -Os -s -static -Wall -Wextra "$src/installer/legacy.cpp" \
    "$temp/launcher.o" -lshell32 -o "$OUTDIR/legacy.exe"
python3 "$src/package.py" --build "$OUTDIR" --out "$output"
