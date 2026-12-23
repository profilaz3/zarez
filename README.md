# Zarez

Dictation and meeting transcription for Windows that runs on your own PC.
Tap a key, talk, and the text is typed into the app you are using. Speech and
writing models run locally, so your audio and text stay on your computer.

**[Download the latest version](https://github.com/profilaz3/zarez/releases/latest)**

![Dictate](docs/dictate.png)

## What it does

- **Dictate** into any app with left Alt, another key, or a mouse or
  controller button.
- **Polish** the text with a local writing model, or keep it as spoken.
- **Edit or ask about selected text** by voice: "make this shorter",
  "explain this", "draft a reply".
- **Record meetings and long dictation** for up to two hours, with notes,
  bookmarks, summaries and export.
- **Google Meet**: an included Chrome extension detects calls and adds the
  names of the people speaking.
- **Choose your models** by name. The suggested setup is Cohere Transcribe 2
  Nano for speech and Bonsai 2 4B for writing.

![Models](docs/models.png)

## Install

1. Download `Zarez-Setup-Windows-x64.exe`. For a copy that needs no
   installation, download `Zarez-Portable-Windows-x64.zip` and extract it.
2. Open it. The installer is not signed yet, so Windows may show a warning.
   Compare the file with `Zarez-SHA256.txt` if you want to check it first.
3. Download the suggested models (1.74 GB), or choose your own.

You need 64-bit Windows 10 or 11, .NET Framework 4.8 and the current
[Visual C++ runtime](https://aka.ms/vs/17/release/vc_redist.x64.exe). A graphics
card is optional.
The internet is used only to download models. Updating keeps your settings,
history, recordings and models.

Get everyone's permission before you record a call.

## Status

Zarez is built on Linux and tested there with Wine. Testing on Windows PCs,
on different graphics cards and in live Google Meet calls is still limited.
Please open an issue if something does not work.

## Source

| Folder | Contents |
| --- | --- |
| `src/recorder/` | Hotkeys, microphone, tray, speech and writing workers |
| `src/windows/` | Desktop app, installer, packaging and Google Meet extension |
| `src/licenses/` | Licences for the font and icons, and the writing model notice |
| `tests/` | All tests |
| `docs/` | Design and build notes, screenshots |

[`docs/building.md`](docs/building.md) describes the design and the build.
Packaging also needs the runtime libraries, licences and reports that ship in
the portable download. They are not part of this repository.

```sh
bash tests/run-tests.sh
bash tests/run-windows-tests.sh
```

## Licences

Third-party parts keep their own licences:
[transcribe.cpp](src/recorder/transcribe/LICENSE), [llama.cpp and ggml](src/recorder/writing/vendor/LICENSE),
[Inter](src/licenses/Inter-LICENSE.txt) and [Lucide](src/licenses/Lucide-LICENSE.txt). Each model has its own licence,
shown in the app before you download it. No licence has been chosen for the
rest of the code yet.
