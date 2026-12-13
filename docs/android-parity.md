# Android → Windows parity

Android (`skomae/universal-translator-interface`, main at 0962281) leads. This
lists what Windows (`skomae/universal-translator-windows`, main at 910f325)
lacks, and how each item lands on Windows so it feels native there rather than
like a phone screen in a window.

Status: ✅ in this branch (`claude/project-thread-ihvsgb`) · 🔜 next · ⏸ later / needs hardware · ✖ phone-only

## P0 — the core experience

| # | Android | Windows today | Windows plan | Status |
|---|---|---|---|---|
| 1 | Hands-free listening: open = listening, Silero VAD splits utterances at pauses | Hold a button, 20 s cap | Continuous WASAPI capture → sherpa-onnx `VoiceActivityDetector` (Silero) → one turn per utterance; mic button pauses/resumes; Space toggles | ✅ |
| 2 | Turns merge across short gaps (≤2 s, ≤240 chars) and never split a speaker mid-thought | Each hold = a turn | `Core.Turns` ported 1:1 | ✅ |
| 3 | Thinking pause (Off/3/5/8 s): unfinished sentences held open, ring drains | — | `Turns.LooksUnfinished` + held state, setting in Settings | ✅ |
| 4 | Session cut at long pause / 10 min buffer so RAM can't run out | — | `Core.SessionCut` ported; buffer trimmed per utterance | ✅ |
| 5 | "Listening · N s behind" when the recogniser lags | — | Backlog counter in status line | ✅ |
| 6 | Copy (Windows-first, requested): zh only, en only, pinyin over zh | — | Select turns (click / Ctrl / Shift / Ctrl+A); Ctrl+C, context menu: *Copy Chinese*, *Copy English*, *Copy with pinyin* (HTML `<ruby>` for Word/OneNote/Outlook + plain-text `汉(hàn)` fallback) | ✅ |
| 7 | Layouts: Subtitles (default), Across top/bottom, Across left/right, Side by side, Transcript; layout button cycles | Transcript only | Subtitles, Side by side, Transcript, Across (top/bottom flips the far half for a tablet/2-in-1 laid flat) | ✅ |
| 8 | Text size 18–96 | fixed | Ctrl+= / Ctrl+- / Ctrl+0 and a slider | ✅ |
| 9 | Theme: System / Light / Dark / Pure black | dark only | Same four, System follows Windows | ✅ |
| 10 | Clear the screen | — | button + Ctrl+L | ✅ |

## P1 — speech and translation coverage

| # | Android | Windows today | Windows plan | Status |
|---|---|---|---|---|
| 11 | Universal mode: Parakeet v3 (25 European langs) + SenseVoice, "Western + 中文 → English" | SenseVoice only | Add Parakeet TDT v3 int8 (sherpa-onnx, same binding); route per utterance like `AutoEngine` | 🔜 |
| 12 | Translation for any language → English (ML Kit) | Bergamot zh⇄en only | More Bergamot packs from Mozilla's registry (de/fr/es/it/pt/ru/ja/ko/…→en, all offline) — native-offline instead of ML Kit | 🔜 |
| 13 | Read translations aloud (Kitten en, MeloTTS zh, phone TTS otherwise); mic ignores own voice | — | Windows' own voices (`Windows.Media.SpeechSynthesis`) first; Kitten/MeloTTS via sherpa-onnx `OfflineTts` as opt-in; mute VAD while speaking | 🔜 |
| 14 | Speech-model picker + Lite mode | fixed SenseVoice | Picker in Settings listing installed/downloadable models with sizes | 🔜 |
| 15 | Model folder / local cache / install from dropped `.tar.bz2` (PR 7) | auto-download only | Settings → Model folder; scan for archives and unpack instead of downloading | 🔜 |
| 16 | Swap languages, You speak / They speak, language names instead of You/Them | — | Pair picker in the header | 🔜 |

## P2 — history and robustness

| # | Android | Windows today | Windows plan | Status |
|---|---|---|---|---|
| 17 | History: every listening stretch saved (audio + transcript + translations), star, play | — | Sessions saved under `%LOCALAPPDATA%\UniversalTranslator\history` (JSON + WAV, atomic writes with `.bak`); History window: search (incl. toneless pinyin), pinned first, star, play whole or per line, rename, export Markdown, delete | ✅ |
| 18 | Retention: delete recordings after N, keep transcripts; starred keep audio (PR 3) | — | Same rule (Settings → Keep recordings), run at startup | ✅ |
| 19 | Crash guard + crash report with Copy/Share | — | Guard file around native steps; report dialog with Copy | 🔜 |
| 17b | Pins (new on both, Stephen's ask): pin a phrase or a whole conversation, pin browser | — | Right-click → Pin this phrase, ☆ on each line, 📌 Pin in the top bar / history; History → Pins: phrases newest first + pinned conversations, big phrase card (non-English side large with pinyin), open its conversation. `pins.json` uses Android's shape and same-words rule | ✅ |
| 20 | Full Chinese UI | English only | `.resx` zh-Hans, follows Windows display language | 🔜 |
| 21 | Microphone choice | default device | WASAPI device list in Settings; falls back to the default when unplugged, and restarts on the default if the device disappears mid-session | ✅ |

## P3 — needs more design or hardware

| # | Android | Windows plan | Status |
|---|---|---|---|
| 22 | Tell voices apart (CAM++), multi-channel mics | `SpeakerClustering` already ported; needs embedder + UI | ⏸ |
| 23 | Floating widget (off / while translating / always, pinyin) | Always-on-top compact caption window (Windows' "mini player" idiom) | ⏸ |
| 24 | Even Realities G1 glasses (BLE) | WinRT Bluetooth LE can drive it; needs glasses to test | ⏸ |
| 25 | Keeps listening when locked (foreground service) | Desktop keeps running; tray icon to hide window while listening | ⏸ |
| 26 | Cover screen, open on unfold | — | ✖ |
| 27 | Knock-to-pair two phones / bump mode (PR 4, unmerged) | Accelerometer + phone-to-phone; no laptop analogue | ✖ |

## Shared core

`skomae/voicepad-core` holds one Rust rule today (transcript guard) and is not
built for Windows yet. Windows keeps its 1:1 C# port (`Core/TranscriptGuard.cs`)
until voicepad-core ships a win-x64 build; switching then is a drop-in, since
the fixtures are the same.

## Also in this branch

- SenseVoice now downloads as the int8-only archive (163 MB instead of ~1 GB); same `model.int8.onnx`.
- Whole-word pinyin (银行 yín háng) from Android's `PINYIN_WORDS`, used by the ruby line and copy.
- Silero VAD (`models/vad/silero_vad.onnx`) is fetched by the downloader, the fetch scripts and the release bundle.
