Local writing runtime for Cohere Dictation

Keep the Writing folder beside CohereDictation.exe, including the CPU
subfolder. The speech and writing runtimes have different versions of
DLLs with the same names. Keep them separate. Downloaded models are kept
in the Writing subfolder of your model folder. The default is
%LOCALAPPDATA%\Zarez\Writing. See Models > This PC > Change folder.

Writing runs locally. The installer and portable archive include the
runtime. Model weights are separate downloads.

Open Models and choose Clean up under After recording. Use ScribeKey Fast by ScribeKey for
everyday English self-corrections and lists, Sotto for short notes,
Spokenly Cleanup 1 for conversation in its seven supported languages,
or Whispy Cleanup v2 for English numbers and punctuation. Check the
per-model licenses in licenses/cleaners under the application folder.
See verification/cleanup/results.html for timing and example outputs.

After setup, change the mode in Models under After recording. When there is
room, the app can start the chosen model as you speak. A failed edit
keeps the original. Recheck names, numbers and changes of mind.

Polish and Summarize have separate prompts. New installations use
Bonsai 2 4B for both. Setup turns on Polish unless you choose Original.
Changes made later in Models leave the After recording mode
in place. Previously installed larger writers remain usable. For new
downloads, the catalog offers files up to 1.6 GB.

To try another model, click the model name in Writing. Models shows
compatible files for that draft. Choose Try or Download, then test your
sample in Writing. Save changes the default for the current task.
Installed models work offline. To remove a model, quit
the app and delete only that GGUF. Keep another installed model selected.

MODELS.txt lists downloads, licenses, names, sizes and expected hashes.
In-app downloads verify size and SHA-256. For a manual installation, use
PowerShell Get-FileHash -Algorithm SHA256 on the file and check its digest.
The original Qwen3.5 4B license is included for existing installations.

Runtime
llama.cpp b13467, Windows Vulkan x64, selected unmodified DLLs
https://github.com/ggml-org/llama.cpp/releases/tag/b13467
Archive llama-b13467-bin-win-vulkan-x64.zip
Archive SHA256 be5eb82592b1a8c1829507ba806744fe24a13463ef2d8930b7f4280431a7b22d
See LICENSE-llama.cpp.txt and LICENSE-LLVM-OpenMP for terms.

SHA256SUMS.txt covers the DLLs, license files and model notice.
Settings, the personal dictionary and statistics stay in
%LOCALAPPDATA%\Zarez even if you move the model files. Polish and
Summarize settings go in WritingPrompts.tsv there. The cleanup model key
goes in CohereDictation.ini.
