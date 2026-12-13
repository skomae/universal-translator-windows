Universal Translator __VERSION__ (Windows x64)
==============================================

Offline speech translation: Chinese <-> English, with SenseVoice recognition
for Chinese, English, Japanese, Korean and Cantonese. No internet after
download, no .NET runtime to install - everything ships in this folder.

Run it
------
1. Extract this whole folder somewhere writable, e.g.
   %LOCALAPPDATA%\UniversalTranslator
   Keep UniversalTranslator.exe, bergamot_translator.dll and the models\ folder
   together: the app finds both next to the exe with no setup.
2. Double-click UniversalTranslator.exe.
3. It starts listening on its own: just talk, Chinese or English. Each
   sentence appears with its translation. Space (or the microphone button)
   pauses. Right-click a line to copy it as Chinese, English or with pinyin
   over the characters, or to pin it. Ctrl+H opens history and pins.

Microphone permission
---------------------
Windows may ask the first time. If the app never hears you, enable:
  Settings > Privacy & security > Microphone
    - "Microphone access" = On
    - "Let desktop apps access your microphone" = On

Unsigned build
--------------
SmartScreen may say "Windows protected your PC". Click "More info" ->
"Run anyway". This exe is not code-signed.

Contents
--------
UniversalTranslator.exe        self-contained app (no .NET runtime needed)
bergamot_translator.dll        Bergamot/Marian translation engine
models\bergamot\               zh<->en models + config.zhen.yml / config.enzh.yml
models\asr\sensevoice\         SenseVoice int8 model + tokens.txt

Overrides (optional)
--------------------
UNIVERSAL_TRANSLATOR_MODELS   models folder to use instead of .\models
UT_BERGAMOT_DLL               bergamot_translator.dll to load instead of the sibling
The defaults need neither.
