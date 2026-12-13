# universal-translator-windows

Windows port spike (M0) of an offline speech-to-English translator.

## What this proves

A single GitHub Actions `windows-latest` run:

1. Builds **bergamot-translator** + **marian-nmt** (via CMake + MSVC 2022 + vcpkg + static MKL)
   into a single **`bergamot_translator.dll`** that exports one plain-C symbol:
   `translate(const char* configYamlPath, const char* utf8Text)`.
2. Runs a .NET 8 console harness that P/Invokes that DLL to translate
   `今天天气很好` (zh→en) and `Hello, how are you?` (en→zh).
3. Transcribes a sample WAV through the official **sherpa-onnx** .NET bindings
   (`org.k2fsa.sherpa.onnx`, Moonshine tiny int8).

A green run means all three outputs are non-empty; the harness exits non-zero
otherwise.

## Layout

- `native/` — CMake project + the thin DLL wrapper (`bergamot_translator.cpp`).
  - `native/bergamot-translator/` — git submodule (browsermt/bergamot-translator).
- `src/NativeSmoke/` — .NET 8 console smoke harness.
- `native/fetch_models.sh` (and `.ps1`) — downloads the zh⇄en Bergamot models
  (Mozilla firefox-translations-models registry) and the sherpa-onnx ASR models
  (Moonshine for the spike, SenseVoice for the app) at run time. Model binaries
  are never committed.

## Pure-logic core (M1)

`src/Core` is a net8.0 class library with the Android app's platform-free logic
ported 1:1 (no Android APIs, no NuGet packages):

| Kotlin (Android) | C# (Windows) |
|---|---|
| `transcription/LanguageTags.kt` | `Core/LanguageTags.cs` |
| `transcription/TranslationEngine.kt` + `resolveEngine`/`isZhEnPair` | `Core/TranslationEngine.cs` |
| `conversation/PinyinRuby.kt` | `Core/PinyinRuby.cs` |
| `conversation/CaptionLines.kt` | `Core/CaptionLines.cs` (also `SpeakerTranscript`) |
| `conversation/SwitchRecut.kt` + `LanguageCut.kt` + `ConfusableLanguages.kt` | `Core/SwitchRecut.cs` + `Core/LanguageCut.cs` |
| `conversation/SpeakerClustering.kt` | `Core/SpeakerClustering.cs` |
| `transcription/ModelManager.kt` (unpack + `.complete`) | `Core/ModelManager.cs` |
| `transcription/BergamotModels.kt` (unpack + config path) | `Core/BergamotModels.cs` |

Kotlin's `Character.UnicodeScript` has no .NET equivalent, so `Core/UnicodeScripts.cs`
spells out the ranges for the scripts the logic asks about.

```sh
dotnet test src/Tests/Tests.csproj    # 188 tests (core + app tag parser + M3 layout/timing/settings/pinyin + M5 turns/session cut/copy/history/pins)
```

CI: `.github/workflows/core-tests.yml` runs the suite on `ubuntu-latest`.

## Desktop app (M2)

`src/UniversalTranslator` — one-window Avalonia app that goes end to end:
**record → transcribe → translate → transcript**.

- **Mic:** NAudio `WasapiCapture`, shared mode with WASAPI auto-convert to
  16 kHz mono float; if a driver refuses that format it captures the mix format
  and downmixes/resamples in managed code.
- **ASR:** sherpa-onnx `OfflineRecognizer` with **SenseVoice**
  `sherpa-onnx-sense-voice-zh-en-ja-ko-yue-2024-07-17` (`model.int8.onnx` +
  `tokens.txt`, `ModelConfig.ModelType = "sense_voice"`,
  `SenseVoice.Language = "auto"`, `UseInverseTextNormalization = 1`).
  `Asr/SenseVoiceTags.cs` strips the `<|zh|><|NEUTRAL|><|Speech|>…` prefix if a
  build ever leaves it in the text. sherpa-onnx 2.0.3 parses that tag into a
  result field its .NET binding does not expose, so `Asr/ScriptLanguageHint.cs`
  derives the same hint from the transcript's script (hangul→ko, kana→ja,
  han→zh, latin→en) and feeds it to `Core.LanguageTags.Decide` as the
  `textGuess` argument.
- **Translation:** P/Invoke of `bergamot_translator.dll` (`translate`,
  `translate_shutdown`, same marshalling as `src/NativeSmoke`) → `config.zhen.yml`
  for Chinese→English and `config.enzh.yml` for English→Chinese, and only when
  `Core.EngineResolver.IsZhEnPair` covers the pair. English turns in an
  "everything into English" conversation are shown untranslated; ja/ko say so in
  the meta line.
- **Not in M2:** pinyin ruby, VAD/continuous mode, hold bar, long-press (M3).

```sh
~/.dotnet/dotnet build src/UniversalTranslator.sln -c Release
bash native/fetch_models.sh models        # ~1.0 GB SenseVoice + ~300 MB Bergamot
~/.dotnet/dotnet run --project src/UniversalTranslator    # from the repo root
```

At run time the app expects `models/{asr,bergamot}` (override with
`UNIVERSAL_TRANSLATOR_MODELS`) and `bergamot_translator.dll` next to the
executable, in the repo root, under `native/build/`, or at `UT_BERGAMOT_DLL`.
`app-build.yml` only compiles the solution — no mic, no models, no DLL in CI.

## Transcript UI (M3)

The transcript is the only view; each turn is a source line with pinyin ruby,
its translation and a meta line.

- **Ruby, without a ruby primitive:** `Controls/RubyText.cs` calls
  `Core.PinyinRuby.Rows(text, pinyin, perCharacter)` and lays each piece out as
  an unbreakable column. `Core.RubyLayout.Flow` wraps the columns into lines.
  Each column is two `FormattedText` draws: the syllable (0.55x size, centred)
  in a band above the character (1.0x size). Columns without a syllable keep the
  band, so Latin words stay level with the Han. `PinyinRuby.Usable()` decides
  between ruby and a wrapped plain-text fallback (English turns).
- **Pinyin source:** Windows has no ML Kit romanizer, so `Assets/pinyin.txt`
  ships one common reading for the 8105 characters of mozillazg/pinyin-data
  (MIT), loaded once by `Asr/PinyinCatalog.cs`. Only Chinese turns ask for
  per-character readings; other scripts keep their own characters.
- **Hold bar:** press and hold the button to talk (20 s cap). `HoldBar` drains
  left to right with the fraction from `Core.HoldBarTiming`, polled by a 40 ms
  `DispatcherTimer`; releasing stops and processes, running out stops by itself.
- **Long-press sheet:** right-click or hold a line (550 ms) opens the Android
  `HearingSheet` answers — "It was another language" (pick a language and
  re-read that turn's stored audio through the pipeline with a forced language)
  and "Keep this conversation in Chinese and English" (pins the zh↔en pair).
  The re-read path is best effort: the turn's samples live only for the session.
- **Settings:** `Views/SettingsWindow.axaml` offers Auto / Bergamot only (ML Kit
  was dropped) and the pair list led by the dedicated Chinese English choice;
  `Core.ConversationSettings` + `Core.EngineResolver` decide each turn. Settings
  and the first-run flag persist as JSON under LocalApplicationData.
- **Onboarding:** a first-run overlay explains the app, picks the pair and
  points at the microphone; no network, no download, no listening until Start.

The UI is verified with a scratch Avalonia.Headless probe (not committed): it
renders a Chinese turn in the real window, asserts every pinyin box sits above
and centred on its Han character, checks the same after wrapping at a narrow
width, samples the hold bar's half-drained pixels, and captures the transcript,
sheet, settings and onboarding frames.

## Release bundle (M4)

`.github/workflows/release.yml` (`Release`) turns the app into a zip a user can
download, extract and double-click — no .NET runtime, no network afterwards.

- **fetch-models** (ubuntu-latest): `native/fetch_models.sh` with
  `FETCH_MOONSHINE=0`. The SenseVoice archive is trimmed at extraction time to
  `model.int8.onnx` + `tokens.txt` under `models/asr/sensevoice/`; the fp32
  `model.onnx` (~760 MB, never loaded) is deleted, so the artifact is ~350 MB
  instead of ~1.1 GB.
- **windows-release** (windows-2022): the exact M0 native recipe (long paths,
  vcpkg protobuf+pcre2 static, static MKL, CMake/MSVC → `bergamot_translator.dll`),
  then `dotnet publish -c Release -r win-x64 --self-contained true
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true`
  (≈53 MB single exe), then assembles

  ```
  UniversalTranslator.exe
  bergamot_translator.dll
  README.txt
  models/bergamot/           7 model files + config.zhen.yml + config.enzh.yml
  models/asr/sensevoice/     model.int8.onnx + tokens.txt
  ```

  verifies every required file is present and the fp32 model is absent, and zips
  it as `UniversalTranslator-windows-<version>-win-x64.zip`.
- Triggers: `workflow_dispatch` (input `version`, e.g. `0.1.0`) and `v*` tags;
  either one also publishes a GitHub Release with the zip attached
  (`softprops/action-gh-release@v2`). Dispatch without a version produces
  `0.0.0-dev` and no meaningful tag intent — pass a version for a real release.

Zero-argument run: `AppOptions` looks for `models/` beside the executable first
(short `asr/sensevoice/` folder, then the archive folder name), and
`NativeDlls` resolves `bergamot_translator.dll` from `AppPaths.ExeDirectory`
(`Environment.ProcessPath`, stable under `PublishSingleFile`) before the repo
paths. `UNIVERSAL_TRANSLATOR_MODELS` / `UT_BERGAMOT_DLL` still override.
`packaging/windows-README.txt` is the end-user README inside the zip.

## Android parity (M5)

Android leads; [docs/android-parity.md](docs/android-parity.md) tracks what has
come across and what hasn't.

- **Hands-free listening** (`Listening/ListeningEngine.cs`): mic (capture thread)
  → Silero VAD (detector thread, also writes the session WAV) → SenseVoice +
  Bergamot (one worker thread). Opening the app is listening; Space pauses.
  Speech in progress is re-transcribed about once a second while the worker is
  idle, so words show while they're spoken; "N s behind" shows if it lags.
- **Turns** (`Core/Turns.cs`, ported 1:1): utterances ≤ 2 s apart join one turn;
  a turn that sounds unfinished is held for the thinking pause (Off/3/5/8 s) with
  a draining bar; `SessionCut` ends a session at 45 s of quiet after 5 min, or at
  10 min of buffered audio.
- **Copy**: drag across any line to select part of it, or click / Ctrl / Shift /
  Ctrl+A to select lines. Right-click → *Copy*, *Copy Chinese*, *Copy English*,
  *Copy with pinyin over the characters* (Ctrl+Shift+C). Pinyin goes on the
  clipboard twice: HTML `<ruby>` (CF_HTML, so Word/OneNote/Outlook paste real
  ruby) and plain `你(nǐ)好(hǎo)` (`Core/CopyFormats.cs`).
- **Layouts**: Subtitles (default), Across top/bottom (far half upside down, for a
  tablet laid flat), Side by side, Transcript. Ctrl+= / Ctrl+- / Ctrl+0 text size;
  themes System / Light / Dark / Pure black.
- **History and pins** (`Storage/HistoryStore.cs`, `Core/History/`): each listening
  session is saved as it goes; pin phrases or conversations; History (Ctrl+H) has
  search, a pin browser, playback per line, rename, export and delete. Retention
  deletes old recordings, never transcripts, never pinned or starred ones.

## Model config

The two model YAMLs (`config.zhen.yml`, `config.enzh.yml`) are byte-for-byte the
structure used by the Android app's `downloadBundledBergamotModels` Gradle task
(`gemm-precision: int8shiftAlphaAll`, `alignment: soft`, etc.).
