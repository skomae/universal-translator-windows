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

- `windows/native/` — CMake project + the thin DLL wrapper (`bergamot_translator.cpp`).
  - `windows/native/bergamot-translator/` — git submodule (browsermt/bergamot-translator).
- `windows/src/NativeSmoke/` — .NET 8 console smoke harness.
- `windows/native/fetch_models.ps1` — downloads the zh⇄en Bergamot models (Mozilla
  firefox-translations-models registry) and the sherpa-onnx ASR model at run
  time. Model binaries are never committed.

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
dotnet test src/Tests/Tests.csproj    # 79 tests
```

CI: `.github/workflows/core-tests.yml` runs the suite on `ubuntu-latest`.

## Model config

The two model YAMLs (`config.zhen.yml`, `config.enzh.yml`) are byte-for-byte the
structure used by the Android app's `downloadBundledBergamotModels` Gradle task
(`gemm-precision: int8shiftAlphaAll`, `alignment: soft`, etc.).
