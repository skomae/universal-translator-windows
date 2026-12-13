# Fetch the offline zh<->en translation models (Mozilla firefox-translations-models
# registry) and the small sherpa-onnx Moonshine ASR model used by the M0 smoke test.
#
# Reuses the exact URLs / sha256 / YAML logic from the Android app's
# `downloadBundledBergamotModels` Gradle task.
#
# Usage:  pwsh -File native/fetch_models.ps1 -OutDir models
param(
  [string]$OutDir = "models",
  # The release bundle ships SenseVoice only; skip the Moonshine spike model.
  [switch]$SkipMoonshine
)
$ErrorActionPreference = "Stop"

New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
$bergamotDir = Join-Path $OutDir "bergamot"
New-Item -ItemType Directory -Force -Path $bergamotDir | Out-Null

function Decompress-Gz($gzPath, $destPath) {
  $src = [System.IO.File]::OpenRead($gzPath)
  $out = [System.IO.File]::Create($destPath)
  try {
    $gzs = New-Object System.IO.Compression.GZipStream($src, [System.IO.Compression.CompressionMode]::Decompress)
    try { $gzs.CopyTo($out) } finally { $gzs.Dispose() }
  } finally {
    $out.Dispose()
    $src.Dispose()
  }
}

# --- Bergamot zh<->en models (name -> download URL of a .gz) -----------------
$bergamotFiles = [ordered]@{
  "model.enzh.intgemm.alphas.bin" = "https://storage.googleapis.com/moz-fx-translations-data--303e-prod-translations-data/models/en-zh/cjk_split_vocab_e3B-g-FeQSyTW33DUj2Btw/exported/model.enzh.intgemm.alphas.bin.gz"
  "srcvocab.enzh.spm"             = "https://storage.googleapis.com/moz-fx-translations-data--303e-prod-translations-data/models/en-zh/cjk_split_vocab_e3B-g-FeQSyTW33DUj2Btw/exported/srcvocab.enzh.spm.gz"
  "trgvocab.enzh.spm"             = "https://storage.googleapis.com/moz-fx-translations-data--303e-prod-translations-data/models/en-zh/cjk_split_vocab_e3B-g-FeQSyTW33DUj2Btw/exported/trgvocab.enzh.spm.gz"
  "lex.50.50.enzh.s2t.bin"        = "https://storage.googleapis.com/moz-fx-translations-data--303e-prod-translations-data/models/en-zh/cjk_split_vocab_e3B-g-FeQSyTW33DUj2Btw/exported/lex.50.50.enzh.s2t.bin.gz"
  "model.zhen.intgemm.alphas.bin" = "https://storage.googleapis.com/moz-fx-translations-data--303e-prod-translations-data/models/zh-en/cjk_icu_base_LQeOIbF7Sbq3XA8lsRPotw/exported/model.zhen.intgemm.alphas.bin.gz"
  "vocab.zhen.spm"                = "https://storage.googleapis.com/moz-fx-translations-data--303e-prod-translations-data/models/zh-en/cjk_icu_base_LQeOIbF7Sbq3XA8lsRPotw/exported/vocab.zhen.spm.gz"
  "lex.50.50.zhen.s2t.bin"        = "https://storage.googleapis.com/moz-fx-translations-data--303e-prod-translations-data/models/zh-en/cjk_icu_base_LQeOIbF7Sbq3XA8lsRPotw/exported/lex.50.50.zhen.s2t.bin.gz"
}

foreach ($name in $bergamotFiles.Keys) {
  $dest = Join-Path $bergamotDir $name
  if ((Test-Path $dest) -and ((Get-Item $dest).Length -gt 0)) { continue }
  $gz = "$dest.gz.part"
  Write-Host "Downloading $name"
  curl.exe -sSL --connect-timeout 30 --max-time 900 --retry 3 --retry-all-errors -o $gz $bergamotFiles[$name]
  if ($LASTEXITCODE -ne 0) { throw "curl failed for $name" }
  Decompress-Gz $gz $dest
  Remove-Item $gz
}

# --- Two model config YAMLs (exact structure from the Android app) -----------
$configEnzh = @"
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
"@

$configZhen = @"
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
"@

Set-Content -Path (Join-Path $bergamotDir "config.enzh.yml") -Value $configEnzh -Encoding utf8
Set-Content -Path (Join-Path $bergamotDir "config.zhen.yml") -Value $configZhen -Encoding utf8

# --- sherpa-onnx Moonshine tiny en int8 (small + fast for the spike) ---------
# The release pipeline only ships SenseVoice; pass -SkipMoonshine there.
$asrDir = Join-Path $OutDir "asr"
New-Item -ItemType Directory -Force -Path $asrDir | Out-Null
if (-not $SkipMoonshine) {
  $moonTar = Join-Path $asrDir "sherpa-onnx-moonshine-tiny-en-int8.tar.bz2"
  if (-not (Test-Path (Join-Path $asrDir "sherpa-onnx-moonshine-tiny-en-int8"))) {
    Write-Host "Downloading sherpa-onnx-moonshine-tiny-en-int8"
    curl.exe -sSL --connect-timeout 30 --max-time 900 --retry 3 --retry-all-errors -o $moonTar "https://github.com/k2-fsa/sherpa-onnx/releases/download/asr-models/sherpa-onnx-moonshine-tiny-en-int8.tar.bz2"
    if ($LASTEXITCODE -ne 0) { throw "curl failed for moonshine model" }
    tar.exe -xjf $moonTar -C $asrDir
    Remove-Item $moonTar
  }
}

# --- sherpa-onnx SenseVoice (M2 app ASR: zh/en/ja/ko/yue, language auto) -----
# int8-only archive (~163 MB): model.int8.onnx + tokens.txt (+ test wavs).
# Keep only the two files the app loads, flat under asr\sensevoice (the release
# zip layout), and delete the rest.
$senseDir = Join-Path $asrDir "sherpa-onnx-sense-voice-zh-en-ja-ko-yue-int8-2024-07-17"
$senseFlat = Join-Path $asrDir "sensevoice"
if (-not ((Test-Path (Join-Path $senseFlat "model.int8.onnx")) -and (Test-Path (Join-Path $senseFlat "tokens.txt")))) {
  if (-not (Test-Path $senseDir)) {
    $senseTar = Join-Path $asrDir "sense-voice.tar.bz2"
    Write-Host "Downloading sherpa-onnx-sense-voice-zh-en-ja-ko-yue-int8-2024-07-17 (~163 MB)"
    curl.exe -sSL --connect-timeout 30 --max-time 3600 --retry 3 --retry-all-errors -o $senseTar "https://github.com/k2-fsa/sherpa-onnx/releases/download/asr-models/sherpa-onnx-sense-voice-zh-en-ja-ko-yue-int8-2024-07-17.tar.bz2"
    if ($LASTEXITCODE -ne 0) { throw "curl failed for sense-voice model" }
    tar.exe -xjf $senseTar -C $asrDir
    Remove-Item $senseTar
  }
  New-Item -ItemType Directory -Force -Path $senseFlat | Out-Null
  Copy-Item (Join-Path $senseDir "model.int8.onnx") (Join-Path $senseFlat "model.int8.onnx") -Force
  Copy-Item (Join-Path $senseDir "tokens.txt") (Join-Path $senseFlat "tokens.txt") -Force
  Remove-Item -Recurse -Force $senseDir
}

# --- Silero VAD (hands-free listening finds speech with it; ~2 MB) ------------
$vadDir = Join-Path $OutDir "vad"
New-Item -ItemType Directory -Force -Path $vadDir | Out-Null
$vad = Join-Path $vadDir "silero_vad.onnx"
if (-not (Test-Path $vad)) {
  Write-Host "Downloading silero_vad.onnx"
  curl.exe -sSL --connect-timeout 30 --max-time 600 --retry 3 --retry-all-errors -o $vad "https://github.com/k2-fsa/sherpa-onnx/releases/download/asr-models/silero_vad.onnx"
  if ($LASTEXITCODE -ne 0) { throw "curl failed for silero_vad.onnx" }
}

Write-Host "SenseVoice (int8 only):"
Get-ChildItem $senseFlat | Format-Table Name, Length
Write-Host "Models ready under $OutDir"
