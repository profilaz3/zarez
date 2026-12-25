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
- **Choose your models** on the Models page (Ctrl+M). The suggested setup
  is Cohere Transcribe 2 Nano for speech and Bonsai 2 4B for writing.
  Zarez releases both idle models when GPU memory stays low, and loads
  them again on demand. Use **This PC → Unload models** to release them now.
- **Test with your voice** in Models. Read one sentence to compare
  installed speech models on the same recording, including word
  differences, load time and transcription time.
- **Review repeated corrections** in Dictionary. You choose what to save.
- **Search** dictations, meeting transcripts, recaps, notes and bookmarks
  with Ctrl+Shift+F. Ask a question to find quotes linked to the source.
- **Live translation** on Dictate gives you local captions after each
  pause. You can also type the translation into a field in another app.

![Models](docs/models.png)

## Install

1. Download `Zarez-Setup-Windows-x64.exe`. For a copy that needs no
   installation, download `Zarez-Portable-Windows-x64.zip` and extract it.
2. Open it. The installer is not signed yet, so Windows may show a warning.
   Compare the file with `Zarez-SHA256.txt` if you want to check it first.
3. Choose **Program Files** for the app, or **My user folder** for
   installation without elevation. When upgrading a standard per-user
   install, **Move and update Zarez** retires its old program files.
4. To store models on another drive, open **Models → This PC → Change
   folder**. For example, choose `D:\Models\Zarez`. Existing model files are
   copied and verified before their original copies are removed.
5. Download the suggested models (1.74 GB), or choose your own.

You need 64-bit Windows 10 or 11, .NET Framework 4.8 and the current
[Visual C++ runtime](https://aka.ms/vs/17/release/vc_redist.x64.exe). A graphics
card is optional.
Settings, history, recordings and saved prompts stay under
`%LOCALAPPDATA%\Zarez` through updates. Speech, translation and search
run locally. Zarez connects to model hosts for downloads. By default it
also checks this repository for stable releases daily and downloads a
verified update when available. Use **Settings → Advanced** to turn this
off, check manually or run Setup. A portable copy downloads the ZIP.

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
