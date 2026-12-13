#!/usr/bin/env bash
# Fetch the offline zh<->en translation models (Mozilla firefox-translations-models
# registry) and the small sherpa-onnx Moonshine ASR model used by the M0 smoke test.
#
# Mirrors native/fetch_models.ps1, but for Linux: the GCS model URLs download
# reliably on ubuntu-latest (the Android CI fetches the same files), whereas the
# Windows runner stalls on them. The Windows job pulls the result back as an
# artifact, so this script only ever runs on Linux.
#
# Usage: bash native/fetch_models.sh [outdir]
set -euo pipefail

OUT_DIR="${1:-models}"
mkdir -p "$OUT_DIR/bergamot" "$OUT_DIR/asr"

curl_args=(-sSL --connect-timeout 30 --max-time 900 --retry 3 --retry-all-errors)

# --- Bergamot zh<->en models (name -> download URL of a .gz) -----------------
fetch_gz() {
  local name="$1" url="$2"
  local dest="$OUT_DIR/bergamot/$name"
  if [ -s "$dest" ]; then return; fi
  echo "Downloading $name"
  curl "${curl_args[@]}" -o "$dest.gz" "$url"
  gunzip -f "$dest.gz"
}

fetch_gz "model.enzh.intgemm.alphas.bin" "https://storage.googleapis.com/moz-fx-translations-data--303e-prod-translations-data/models/en-zh/cjk_split_vocab_e3B-g-FeQSyTW33DUj2Btw/exported/model.enzh.intgemm.alphas.bin.gz"
fetch_gz "srcvocab.enzh.spm"             "https://storage.googleapis.com/moz-fx-translations-data--303e-prod-translations-data/models/en-zh/cjk_split_vocab_e3B-g-FeQSyTW33DUj2Btw/exported/srcvocab.enzh.spm.gz"
fetch_gz "trgvocab.enzh.spm"             "https://storage.googleapis.com/moz-fx-translations-data--303e-prod-translations-data/models/en-zh/cjk_split_vocab_e3B-g-FeQSyTW33DUj2Btw/exported/trgvocab.enzh.spm.gz"
fetch_gz "lex.50.50.enzh.s2t.bin"        "https://storage.googleapis.com/moz-fx-translations-data--303e-prod-translations-data/models/en-zh/cjk_split_vocab_e3B-g-FeQSyTW33DUj2Btw/exported/lex.50.50.enzh.s2t.bin.gz"
fetch_gz "model.zhen.intgemm.alphas.bin" "https://storage.googleapis.com/moz-fx-translations-data--303e-prod-translations-data/models/zh-en/cjk_icu_base_LQeOIbF7Sbq3XA8lsRPotw/exported/model.zhen.intgemm.alphas.bin.gz"
fetch_gz "vocab.zhen.spm"                "https://storage.googleapis.com/moz-fx-translations-data--303e-prod-translations-data/models/zh-en/cjk_icu_base_LQeOIbF7Sbq3XA8lsRPotw/exported/vocab.zhen.spm.gz"
fetch_gz "lex.50.50.zhen.s2t.bin"        "https://storage.googleapis.com/moz-fx-translations-data--303e-prod-translations-data/models/zh-en/cjk_icu_base_LQeOIbF7Sbq3XA8lsRPotw/exported/lex.50.50.zhen.s2t.bin.gz"

# --- Two model config YAMLs (exact structure from the Android app) -----------
cat > "$OUT_DIR/bergamot/config.enzh.yml" <<'EOF'
models:
  - model.enzh.intgemm.alphas.bin
vocabs:
  - srcvocab.enzh.spm
  - trgvocab.enzh.spm
shortlist:
  - lex.50.50.enzh.s2t.bin
  - false
beam-size: 1
normalize: 1.0
word-penalty: 0
max-length-break: 128
mini-batch-words: 1024
workspace: 128
max-length-factor: 2.0
skip-cost: true
cpu-threads: 0
quiet: false
quiet-translation: false
gemm-precision: int8shiftAlphaAll
alignment: soft
EOF

cat > "$OUT_DIR/bergamot/config.zhen.yml" <<'EOF'
models:
  - model.zhen.intgemm.alphas.bin
vocabs:
  - vocab.zhen.spm
  - vocab.zhen.spm
shortlist:
  - lex.50.50.zhen.s2t.bin
  - false
beam-size: 1
normalize: 1.0
word-penalty: 0
max-length-break: 128
mini-batch-words: 1024
workspace: 128
max-length-factor: 2.0
skip-cost: true
cpu-threads: 0
quiet: false
quiet-translation: false
gemm-precision: int8shiftAlphaAll
alignment: soft
EOF

# --- sherpa-onnx Moonshine tiny en int8 (small + fast for the M0 spike) ------
# The release pipeline only ships SenseVoice, so it sets FETCH_MOONSHINE=0.
if [ "${FETCH_MOONSHINE:-1}" = "1" ]; then
  MOON_DIR="$OUT_DIR/asr/sherpa-onnx-moonshine-tiny-en-int8"
  if [ ! -d "$MOON_DIR" ]; then
    echo "Downloading sherpa-onnx-moonshine-tiny-en-int8"
    curl "${curl_args[@]}" -o "$OUT_DIR/asr/moonshine.tar.bz2" \
      "https://github.com/k2-fsa/sherpa-onnx/releases/download/asr-models/sherpa-onnx-moonshine-tiny-en-int8.tar.bz2"
    tar -xjf "$OUT_DIR/asr/moonshine.tar.bz2" -C "$OUT_DIR/asr"
    rm -f "$OUT_DIR/asr/moonshine.tar.bz2"
  fi
fi

# --- sherpa-onnx SenseVoice (M2 app ASR: zh/en/ja/ko/yue, language auto) -----
# The int8-only archive (~163 MB) carries model.int8.onnx, the only model the app
# loads (the full archive adds a ~760 MB fp32 model it never uses). Keep
# just that plus tokens.txt in a flat `asr/sensevoice/` folder (the layout the
# release zip uses) and throw the rest away instead of shipping dead weight.
SENSE_DIR="$OUT_DIR/asr/sherpa-onnx-sense-voice-zh-en-ja-ko-yue-int8-2024-07-17"
SENSE_FLAT="$OUT_DIR/asr/sensevoice"
if [ ! -s "$SENSE_FLAT/model.int8.onnx" ] || [ ! -s "$SENSE_FLAT/tokens.txt" ]; then
  if [ ! -d "$SENSE_DIR" ]; then
    echo "Downloading sherpa-onnx-sense-voice-zh-en-ja-ko-yue-int8-2024-07-17 (~163 MB)"
    curl "${curl_args[@]}" --max-time 3600 -o "$OUT_DIR/asr/sense-voice.tar.bz2" \
      "https://github.com/k2-fsa/sherpa-onnx/releases/download/asr-models/sherpa-onnx-sense-voice-zh-en-ja-ko-yue-int8-2024-07-17.tar.bz2"
    tar -xjf "$OUT_DIR/asr/sense-voice.tar.bz2" -C "$OUT_DIR/asr"
    rm -f "$OUT_DIR/asr/sense-voice.tar.bz2"
  fi
  mkdir -p "$SENSE_FLAT"
  cp -f "$SENSE_DIR/model.int8.onnx" "$SENSE_FLAT/model.int8.onnx"
  cp -f "$SENSE_DIR/tokens.txt" "$SENSE_FLAT/tokens.txt"
  # Drop the archive folder (test wavs, scripts and a duplicate int8 copy).
  rm -rf "$SENSE_DIR"
fi

# --- Silero VAD (hands-free listening finds speech with it; ~2 MB) ------------
mkdir -p "$OUT_DIR/vad"
if [ ! -s "$OUT_DIR/vad/silero_vad.onnx" ]; then
  echo "Downloading silero_vad.onnx"
  curl "${curl_args[@]}" --max-time 600 -o "$OUT_DIR/vad/silero_vad.onnx" \
    "https://github.com/k2-fsa/sherpa-onnx/releases/download/asr-models/silero_vad.onnx"
fi

# --- Size report (the release job logs this) --------------------------------
echo "SenseVoice (int8 only):"
ls -lh "$SENSE_FLAT/model.int8.onnx" "$SENSE_FLAT/tokens.txt"
du -sh "$OUT_DIR" "$OUT_DIR/bergamot" "$OUT_DIR/asr"
