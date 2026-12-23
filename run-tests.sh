#!/usr/bin/env bash
set -eu
cd "$(dirname "$0")"
tmp=$(mktemp -d)
trap 'rm -rf "$tmp"' EXIT
g++ -std=c++17 -Wall -Wextra -Werror test_alt.cpp -o "$tmp/test_alt"
"$tmp/test_alt"
g++ -std=c++17 -Wall -Wextra -Werror -I. test_dictation.cpp -pthread -o "$tmp/test_dictation"
"$tmp/test_dictation"
g++ -std=c++17 -Wall -Wextra -Werror -I. test_stream.cpp -pthread -o "$tmp/test_stream"
"$tmp/test_stream"
echo "Alt, history and streaming tests passed."
g++ -std=c++17 -Wall -Wextra -Werror test_features.cpp -o "$tmp/test_features"
(cd "$tmp" && ./test_features)
echo "Voice commands and statistics tests passed."
g++ -std=c++17 -Wall -Wextra -Werror test_dictionary.cpp -o "$tmp/test_dictionary"
(cd "$tmp" && LC_ALL=C.UTF-8 ./test_dictionary)
echo "Dictionary, command isolation and spacing tests passed."
for test in test_voice_edits test_selection test_microphone test_buttons test_writing test_prompts test_speech test_meeting; do
    g++ -std=c++17 -Wall -Wextra -Werror -I. "$test.cpp" -o "$tmp/$test"
    (cd "$tmp" && LC_ALL=C.UTF-8 "./$test")
done
echo "Voice editing, microphone recovery, remote button, writing, speech and meeting highlight tests passed."
g++ -std=c++17 -O2 -Wall -Wextra -Werror test_sessions.cpp -o "$tmp/test_sessions"
"$tmp/test_sessions"
g++ -std=c++17 -Wall -Wextra -Werror test_indicator.cpp -o "$tmp/test_indicator"
"$tmp/test_indicator"
echo "Indicator timing, levels and placement tests passed."
python3 studio/bundle.py "$tmp/ui.html"
if command -v node >/dev/null; then
    for script in studio/{app,models,bolt,writer-tests,writing}.js; do node --check "$script"; done
    node test_bolt.js
    node test_studio_stream.js
fi
