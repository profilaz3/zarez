@APP@ for Windows x64

First launch

Setup installs the app with no model files. @APP@ opens with a
suggested setup of two models:

  Speech    Cohere Transcribe 2 Nano    528 MB   14 languages
  Writing   Bonsai 2 4B                 1.21 GB  English

Choose Change beside either one to pick another. If one doesn't fit this
PC, or can't be used with your spoken language, @APP@ names the next
suitable model. For speech, the list can be filtered by language, searched
by name or task and sorted by file size or memory use. Writing also lets
you choose No writing model.

After recording decides what happens to your words. Polish corrects them
with the writing model. Original keeps them as transcribed.

Choose Download to get the files. Finished downloads stay on disk if you
cancel the next one. Set up later opens the app without downloading.
Models lets you change your choices at any time.

Open the info button beside a model, or focus the choice and press F1.
Overview shows the task, language support and estimated memory on this
PC. Compare puts two alternatives side by side. Choose the right-hand
model to change the comparison. Technical contains file details,
licensing and reference checks. Back keeps your search and selection.
Expand the GPU and CPU rows in Models to check available memory.

Models checks this PC locally. Sizes use decimal MB or GB. The bars
estimate peak memory in GiB for short recordings with both models
loaded. Select the heading for details.
If GPU memory is tight, cleanup can run on the CPU while speech stays
on the GPU. Refresh after closing other apps or freeing disk space.

The writing model loads while you speak and is ready when you stop. Both
models stay in memory. Models warns you about a writing model that does
not fit next to your speech model. Don't install it: Zarez would keep
your text as dictated. A smaller speech or writing model can fit.

Switch models

In Standard, select the model name or press Ctrl+M. Speech lets you
switch one model, search by name or task and filter by language. The
Pairs tab names speech and writing models that work together. Keep speech model
lets you compare writers with your current speech model. Download sizes
exclude installed files. Changing a pair waits for both downloads.
Speech only turns off automatic writing.

Dictate > Language sets the spoken language on compatible models.
Multilingual Parakeet and Voxtral Mini Realtime detect it automatically.
Multitalker adds speaker labels in Standard mode. Review those labels,
especially for similar voices.

In Settings > Advanced, Release after inactivity applies to both speech
and writing. Choose 5, 10 or 30 minutes, 1 or 2 hours, or Never. Never
disables the idle timer. Release still works, and changing a model or
making room for another one can unload it. Files stay on disk.

Themes

In Settings > General, choose Light, Dark, Frost, Contrast or Graphite.
Follow Windows switches between Light and Dark with your Windows app
setting. Choosing a theme turns that switch off. Use Left and Right to
change themes when a preview tile has focus. Preview under Settings >
Controls > Floating indicator shows the floating recorder for a few
seconds with the microphone off.

Cleaning up dictation

Cohere models have a Text style setting under Settings > Text. With
After recording set to Original, Clean removes common hesitations and
Verbatim keeps spoken wording. Both work without a writing download.

For more editing, go to Models > Cleanup models. Search by use case,
filter by language or sort by first result, warm speed, checks or size.
Download one, then choose Clean up under After recording. Choosing a
model alone leaves automatic editing off if it was off.

ScribeKey Fast by ScribeKey    Everyday English, corrections and lists
Sotto 350M                     Short notes and small downloads
Spokenly Cleanup 1             Conversation in seven languages
Whispy Cleanup v2              Spoken punctuation, numbers and times

Check important names, amounts and corrections. No model gets every
detail right. History keeps the original text next to the edited one.
If an edit fails a protection check, Zarez keeps the original.

Load measures startup. First includes load and the first finished edit.
Warm measures later edits with the model in memory. In Models, choose a
writer to find Compare writers.
Test this PC uses one fresh load and three more edits per installed
cleaner. Include Polish adds the selected and default general writers
when installed. Testing releases the last model afterward.
Reference times come from Windows workers under Wine, using 25 English
words. The 32 English checks target one detail per example. See the raw
output, method and model limitations in verification\cleanup\results.html.

Polish and Summarize have separate prompts. In Writing, try a sample with
Ctrl+Enter. Ctrl+S saves the current choice. Polish and Summary sorts use
nine local examples each, assessed by a single AI reviewer.

To type in another app, click where the text belongs and tap left Alt
to start and stop. You can also hold left Alt while you talk in Standard
mode. In Continuous, tap to start and tap again to stop. Dictate supports
up to 17 minutes. For a longer session, open Recordings.

Edit or ask about selected text

Select text in any app, tap or hold Right Ctrl and say what you want.
This needs a general writer from Models, such as Bonsai 2 4B.

  "Make this shorter", "Fix the grammar", "Translate this to German"
      The result replaces the selection. Ctrl+Z brings the old text back.
  "Explain this", "Draft a reply that says Friday works"
      The answer opens in a small window beside the text. Choose Copy, or
      click where it belongs and choose Insert. Esc closes the window.

Bold, links and other formatting are lost in replaced text. Text that
cannot be changed, terminals, and a selection that changed while the
writer worked always get the small window. Password fields are never
read. The selected text and the answer stay on this PC and are not added
to History. Check important names and numbers in the result.

Settings > Controls turns Right Ctrl off. Add button can give the same job
to another key or a mouse button.

Recordings

Choose Meeting or Long dictation. Check the device names and the
speech model. Use Download model if needed. For a manual recording,
select Start. You can minimize the app and use the tray to
pause, resume or finish. Dictation and the other pages keep working while
a session records. Dictation waits while the transcript is being made.

Type in My notes while you listen. Bookmark (Ctrl+B) marks the moment.

Meeting records everything playing through the selected Windows output.
Get everyone's permission and silence private alerts before starting.
Include microphone adds your voice on a separate track. Headphones help
avoid echo. Settings > Meetings > Record only the browser leaves out
music and other apps. It needs Windows 10 version 2004 or later. If it is
unavailable, @APP@ says so and records the whole output.

Parakeet Multitalker labels speakers in English. Check the labels,
especially when voices overlap. Speaker numbers restart in each section
of up to 15 minutes. Choose Name speakers for the current section. Change
lets you pick another model for other languages. Those models add times
but no speaker labels, except names shown by Google Meet.

Import (in Recordings) transcribes an audio or video file, such as MP3,
M4A, WAV or MP4.

Settings > Meetings > Export finished meetings adds one file per meeting
to a folder you choose, such as an Obsidian vault. Choose Markdown, Word
or Text. The file follows your notes, recap and speaker names until you
edit, move or delete it. From then on @APP@ leaves it alone. If the folder
is offline, @APP@ tries again the next time it starts. Dictations
are not exported. Without Save recordings automatically, the file is
written once, when the meeting ends.

Google Meet in Chrome (optional)

1. In Recordings, choose New recording > Meeting and download a model.
   Parakeet Multitalker English is suggested. Choose Google Meet >
   Connect Chrome, then Copy folder.
2. In Chrome, open chrome://extensions and enable Developer mode.
   Choose Load unpacked and select the Google Meet folder you copied.
   Reload any open Meet tabs. After updating, reload the extension too.
3. Choose how to start in the Google Meet menu. You can also find it
   in Settings > Meetings or Tools in the system tray.

   Record every call off (default)
   Keep @APP@ running. When you join a call, choose Review in Zarez,
   check your devices and choose Start recording.

   Record every call on
   After you join a recognized Google Meet call in Chrome, @APP@
   opens in the background if needed and starts without another click.
   The lobby won't start a recording. Look for Recording in the Meet
   tab. If @APP@ is finishing a transcript, the new call waits until
   it's ready. No sound is recorded while waiting. Cancel skips this call.
   If @APP@ is busy or a device is missing, check the message in the tab.

   Get everyone's permission first. Automatic recording captures all
   sound on the default Windows output, including other apps. Include my
   microphone is a separate option and starts off. When enabled, muting
   yourself in Meet leaves the @APP@ microphone active.

4. Turn on captions in Meet for better speaker matching. Use the button
   in the Zarez panel when available, or press C in Meet. The extension
   reads visible name labels and speaking indicators. Caption words,
   audio and meeting links never go through the extension connection.
5. Choose Finish recording or leave the call. A lost browser connection
   also stops a linked session. @APP@ transcribes the captured sound
   locally after you finish. Uncertain turns keep numbered labels. Each
   call is saved in Recordings. Check the names and words before sharing.

Not now dismisses the prompt for that call. Click the Zarez extension
in Chrome to bring it back. Meet layouts and languages vary. If the
prompt or a name is missing, use Meeting and Name speakers in @APP@.
Only one installation can be linked at a time. Turn off Record every call
to go back to asking each time. Disconnect removes the link and clears the
automatic setting. You can also remove the extension in Chrome.

Long dictation

Long dictation records only the selected microphone. Choose a model and,
where supported, the language. This choice leaves your normal Dictate
settings alone. The finished text opens as one editable document.
Long dictation does not use a writer.

Finishing a recording

Finish stops capture and starts local transcription. Pause releases
the devices and stops the clock. Resume reopens the selected devices.
Windows lock pauses recording, and unlocking resumes it unless you had
paused it yourself. A lost device ends the session early.
The app tries to transcribe what it has already captured.

The limit is two hours of active recording. While recording, @APP@ writes
the audio to its own folder so a crash or a power cut does not lose it.
An interrupted recording appears as Not finished in Recordings. Open it
and choose Finish transcription. The same applies if no speech was
recognized, for example with the wrong language. The audio is removed
once the transcript is complete.

Settings > Meetings controls all of this:

  Save recordings automatically    On. Transcripts and notes are kept.
  Protect against crashes          On. Audio on disk until transcribed.
  Keep audio                       Off. Turn on to play any line later.
                                   About 115 MB per hour.

With Save recordings automatically off, recordings stay in memory and
unsaved text is lost when you quit.

Your recordings

Recordings lists everything you saved, newest first. Search looks through
all transcripts. Ask finds the passages that answer a question. With
Bonsai 2 4B installed the writer picks them, otherwise the closest matches
are shown. Answers are always original quotes.

Transcript shows times and speakers. Edit (Ctrl+E) changes the text.
Recap picks decisions, tasks and open questions from the transcript.
Without Bonsai 2 4B it relies on English key words. Review decisions and
dates against the transcript. My notes holds your notes and bookmarks.
Export writes text, Markdown, Word or subtitles (SRT, VTT). More has
rename and delete. If the audio was kept, it can also transcribe the
recording again with another model.

Continuous dictation

Select Continuous in Dictate. Ctrl+M and Models show streaming speech
models only. Switching to Continuous releases the writer. Switching
back to Standard restores your previous writing choice.

  Parakeet Unified English 0.6B     Everyday English dictation
  Parakeet Multitalker English     Live English without speaker labels
  Voxtral Mini Realtime 4B         13 languages, fast GPU recommended

All three transcribe the spoken language. They do not translate between
languages. The live preview can change. Confirmed text goes straight to
the field where you started. Keep that field focused. Clipboard only
copies the finished text when you stop. Escape drops
unsent text. Words already typed stay in the original app and History.
On slower PCs, check the lag next to Streaming. Standard transcribes
after recording and supports the full catalog.

Settings > Controls lets you add a key, remote or headset control.
Only buttons that Windows sends to apps can be learned. A dedicated
media button may take over its usual function while @APP@ is listening.
The tray menu has quick settings, recent text, Pause and Quit.

Keyboard

Ctrl+1 to Ctrl+6 open the pages. Ctrl+K opens a menu that finds pages,
settings and recordings. Ctrl+, opens Settings.

In Settings > Controls > Microphone, Test microphone shows the peak
input level. Red is near clipping. Settings > Controls lets you preview
the floating indicator with the microphone off. Motion follows the Windows animation setting.

Installation

Windows 10/11 x64, Microsoft .NET Framework 4.8 or later and current
Microsoft Visual C++ x64 runtime. A compatible Vulkan GPU is optional.
If a driver gives you trouble, quit and run Start on CPU.cmd.
https://learn.microsoft.com/en-us/dotnet/framework/install/
https://aka.ms/vs/17/release/vc_redist.x64.exe

To update, run the new Setup file, or quit from the tray and extract the
new ZIP. Either can go in any folder. Your settings, history, recordings
and models stay, because they are kept apart from the program. If another
copy is still running, @APP@ offers to close it and continue here.
Keep the Desktop and Writing folders intact. Exaro.exe and
CohereDictation.exe open @APP@ for people with shortcuts from earlier
releases.

Versions before 2026.12.23.21 kept everything beside the program. The
first start looks for those copies and brings in their settings,
dictionary, prompts, statistics, history, recordings and models. If a
copy isn't found, for example on another drive, choose Settings >
Advanced > Bring in data and select its folder. The files you have now
are kept in a folder named Replaced with the date.

Your data

Speech and writing run locally. Internet access is needed to download
files. The app checks download sizes and SHA-256 digests. For manual
installation see Speech-Models.txt and Writing\MODELS.txt. Put the
speech file in the data folder and the writer in its Writing folder, then
refresh.

Everything you create is in %LOCALAPPDATA%\Zarez. Open it with Settings >
Advanced > Data folder. Recordings and dictation history are plain,
unencrypted files. History is kept when you quit. To clear it on every
quit, turn off Settings > General > Save after quitting. Turning it off
deletes DictationHistory.tsv.

Use the original Setup file or portable ZIP when sharing the app.
The data folder can contain your recordings, dictation history,
settings, statistics, dictionary, saved prompts and models. Uninstall
leaves it in place. Delete it yourself to remove everything.
Third-party licenses are in licenses and Writing.
