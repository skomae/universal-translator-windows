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
dotnet test src/Tests/Tests.csproj    # 84 tests (79 core + 5 the app's tag parser)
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
  `translate_shutdown`, same marshalling as `src/NativeSmoke`) → `config.zhen.yml`,
  and only when `Core.EngineResolver.IsZhEnPair(lang, "en")`. English turns are
  shown untranslated; ja/ko say so in the meta line.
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

## Model config

The two model YAMLs (`config.zhen.yml`, `config.enzh.yml`) are byte-for-byte the
structure used by the Android app's `downloadBundledBergamotModels` Gradle task
(`gemm-precision: int8shiftAlphaAll`, `alignment: soft`, etc.).
