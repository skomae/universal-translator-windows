using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace UniversalTranslator;

/// <summary>
/// Downloads required native assets (bergamot_translator.dll + translation/ASR
/// models) on first run. Idempotent — skips files already present.
/// </summary>
public static class AssetDownloader
{
    private static readonly (string Name, string Url)[] BergamotFiles =
    {
        ("model.enzh.intgemm.alphas.bin",
         "https://storage.googleapis.com/moz-fx-translations-data--303e-prod-translations-data/models/en-zh/cjk_split_vocab_e3B-g-FeQSyTW33DUj2Btw/exported/model.enzh.intgemm.alphas.bin.gz"),
        ("srcvocab.enzh.spm",
         "https://storage.googleapis.com/moz-fx-translations-data--303e-prod-translations-data/models/en-zh/cjk_split_vocab_e3B-g-FeQSyTW33DUj2Btw/exported/srcvocab.enzh.spm.gz"),
        ("trgvocab.enzh.spm",
         "https://storage.googleapis.com/moz-fx-translations-data--303e-prod-translations-data/models/en-zh/cjk_split_vocab_e3B-g-FeQSyTW33DUj2Btw/exported/trgvocab.enzh.spm.gz"),
        ("lex.50.50.enzh.s2t.bin",
         "https://storage.googleapis.com/moz-fx-translations-data--303e-prod-translations-data/models/en-zh/cjk_split_vocab_e3B-g-FeQSyTW33DUj2Btw/exported/lex.50.50.enzh.s2t.bin.gz"),
        ("model.zhen.intgemm.alphas.bin",
         "https://storage.googleapis.com/moz-fx-translations-data--303e-prod-translations-data/models/zh-en/cjk_icu_base_LQeOIbF7Sbq3XA8lsRPotw/exported/model.zhen.intgemm.alphas.bin.gz"),
        ("vocab.zhen.spm",
         "https://storage.googleapis.com/moz-fx-translations-data--303e-prod-translations-data/models/zh-en/cjk_icu_base_LQeOIbF7Sbq3XA8lsRPotw/exported/vocab.zhen.spm.gz"),
        ("lex.50.50.zhen.s2t.bin",
         "https://storage.googleapis.com/moz-fx-translations-data--303e-prod-translations-data/models/zh-en/cjk_icu_base_LQeOIbF7Sbq3XA8lsRPotw/exported/lex.50.50.zhen.s2t.bin.gz"),
    };

    private const string EnZhYaml =
        "models:\n  - model.enzh.intgemm.alphas.bin\nvocabs:\n  - srcvocab.enzh.spm\n  - trgvocab.enzh.spm\nshortlist:\n  - lex.50.50.enzh.s2t.bin\n  - false\nbeam-size: 1\nnormalize: 1.0\nword-penalty: 0\nmax-length-break: 128\nmini-batch-words: 1024\nworkspace: 128\nmax-length-factor: 2.0\nskip-cost: true\ncpu-threads: 0\nquiet: false\nquiet-translation: false\ngemm-precision: int8shiftAlphaAll\nalignment: soft\n";
    private const string ZhEnYaml =
        "models:\n  - model.zhen.intgemm.alphas.bin\nvocabs:\n  - vocab.zhen.spm\n  - vocab.zhen.spm\nshortlist:\n  - lex.50.50.zhen.s2t.bin\n  - false\nbeam-size: 1\nnormalize: 1.0\nword-penalty: 0\nmax-length-break: 128\nmini-batch-words: 1024\nworkspace: 128\nmax-length-factor: 2.0\nskip-cost: true\ncpu-threads: 0\nquiet: false\nquiet-translation: false\ngemm-precision: int8shiftAlphaAll\nalignment: soft\n";

    private const string SenseVoiceUrl =
        "https://github.com/k2-fsa/sherpa-onnx/releases/download/asr-models/" +
        "sherpa-onnx-sense-voice-zh-en-ja-ko-yue-int8-2024-07-17.tar.bz2";
    // The int8-only archive (163 MB) carries the same model.int8.onnx the app
    // loads, without the 760 MB fp32 model the full archive adds.
    private const string SenseVoiceFolder =
        "sherpa-onnx-sense-voice-zh-en-ja-ko-yue-int8-2024-07-17";
    /// <summary>Silero VAD, as sherpa-onnx publishes it (the same file Android bundles).</summary>
    public const string SileroVadUrl =
        "https://github.com/k2-fsa/sherpa-onnx/releases/download/asr-models/silero_vad.onnx";
    private const string BergamotDllUrl =
        "https://github.com/skomae/universal-translator-windows/releases/latest/download/" +
        "bergamot_translator.dll";

    public sealed record ProgressInfo(string Stage, string File, long Downloaded, long? Total);

    /// <summary>Download all missing assets. Idempotent.</summary>
    public static async Task RunAsync(
        string modelsRoot,
        IProgress<ProgressInfo>? progress = null,
        bool fetchDll = true,
        CancellationToken ct = default)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
        http.DefaultRequestHeaders.UserAgent.Add(
            new ProductInfoHeaderValue("UniversalTranslator", "1.0"));

        var bergDir = Path.Combine(modelsRoot, "bergamot");

        // 1. Bergamot translation models (gzip, decompress in-place)
        progress?.Report(new ProgressInfo("bergamot-models", "", 0, null));
        Directory.CreateDirectory(bergDir);

        foreach (var (name, url) in BergamotFiles)
        {
            var dest = Path.Combine(bergDir, name);
            if (File.Exists(dest) && new FileInfo(dest).Length > 0)
                continue;

            var gzDest = dest + ".gz";
            await DownloadFileAsync(http, url, gzDest, progress, name, ct);
            ct.ThrowIfCancellationRequested();

            var tmp = dest + ".tmp";
            using (var src = new FileStream(gzDest, FileMode.Open, FileAccess.Read))
            using (var dst = new FileStream(tmp, FileMode.Create, FileAccess.Write))
            using (var gz = new GZipStream(src, CompressionMode.Decompress))
                await gz.CopyToAsync(dst, ct);
            File.Delete(gzDest);
            File.Move(tmp, dest);
        }

        WriteIfMissing(Path.Combine(bergDir, "config.enzh.yml"), EnZhYaml);
        WriteIfMissing(Path.Combine(bergDir, "config.zhen.yml"), ZhEnYaml);

        // 2. SenseVoice ASR model (tar.bz2 from GitHub)
        var asrFlat = Path.Combine(modelsRoot, "asr", AppOptions.SenseVoiceShortFolder);
        Directory.CreateDirectory(asrFlat);

        var int8 = Path.Combine(asrFlat, "model.int8.onnx");
        var tokens = Path.Combine(asrFlat, "tokens.txt");

        if (!File.Exists(int8) || !File.Exists(tokens))
        {
            progress?.Report(new ProgressInfo("sensevoice", "", 0, null));
            var archive = Path.GetTempFileName() + ".tar.bz2";
            try
            {
                await DownloadFileAsync(http, SenseVoiceUrl, archive, progress, "sense-voice-int8.tar.bz2 (163 MB)", ct);
                ct.ThrowIfCancellationRequested();

                progress?.Report(new ProgressInfo("sensevoice", "Extracting", 0, null));
                ExtractTarBz2(archive, Path.Combine(modelsRoot, "asr"));

                // Flatten into asr/sensevoice/
                var srcDir = Path.Combine(modelsRoot, "asr", SenseVoiceFolder);
                foreach (var f in new[] { "model.int8.onnx", "tokens.txt" })
                {
                    var found = Path.Combine(srcDir, f);
                    if (File.Exists(found))
                        File.Copy(found, Path.Combine(asrFlat, f), overwrite: true);
                }

                if (Directory.Exists(srcDir))
                    Directory.Delete(srcDir, recursive: true);
            }
            finally
            {
                try { File.Delete(archive); } catch { /* best effort */ }
            }
        }

        // 3. Silero voice-activity detector (finds speech for hands-free listening)
        var vad = Path.Combine(modelsRoot, "vad", "silero_vad.onnx");
        if (!File.Exists(vad))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(vad)!);
            progress?.Report(new ProgressInfo("vad", "silero_vad.onnx", 0, null));
            await DownloadFileAsync(http, SileroVadUrl, vad + ".tmp", progress, "silero_vad.onnx", ct);
            File.Move(vad + ".tmp", vad, overwrite: true);
        }

        // 4. bergamot_translator.dll
        if (fetchDll)
        {
            var dllPath = Path.Combine(AppPaths.ExeDirectory, NativeDlls.BergamotDll);
            if (!File.Exists(dllPath))
            {
                progress?.Report(new ProgressInfo("dll", NativeDlls.BergamotDll, 0, null));
                await DownloadFileAsync(http, BergamotDllUrl, dllPath, progress, NativeDlls.BergamotDll, ct);
            }
        }

        progress?.Report(new ProgressInfo("done", "All assets ready", 0, null));
    }

    /// <summary>True when any required file is missing.</summary>
    public static bool IsMissing(string modelsRoot, bool checkDll = true)
    {
        var bergDir = Path.Combine(modelsRoot, "bergamot");
        if (BergamotFiles.Any(f => !File.Exists(Path.Combine(bergDir, f.Name))))
            return true;

        var asrFlat = Path.Combine(modelsRoot, "asr", AppOptions.SenseVoiceShortFolder);
        if (!File.Exists(Path.Combine(asrFlat, "model.int8.onnx")) ||
            !File.Exists(Path.Combine(asrFlat, "tokens.txt")))
            return true;

        if (!File.Exists(Path.Combine(modelsRoot, "vad", "silero_vad.onnx")))
            return true;

        if (checkDll && NativeDlls.LocatedBergamotPath == null)
            return true;

        return false;
    }

    private static async Task DownloadFileAsync(
        HttpClient http, string url, string dest,
        IProgress<ProgressInfo>? progress, string label, CancellationToken ct)
    {
        using var resp = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        resp.EnsureSuccessStatusCode();
        var total = resp.Content.Headers.ContentLength;

        await using var src = await resp.Content.ReadAsStreamAsync(ct);
        await using var dst = new FileStream(dest, FileMode.Create, FileAccess.Write, FileShare.None);

        var buf = new byte[81920];
        long read = 0;
        int n;
        while ((n = await src.ReadAsync(buf, ct)) > 0)
        {
            await dst.WriteAsync(buf.AsMemory(0, n), ct);
            read += n;
            progress?.Report(new ProgressInfo("downloading", label, read, total));
        }
    }

    private static void WriteIfMissing(string path, string content)
    {
        if (!File.Exists(path))
            File.WriteAllText(path, content);
    }

    private static void ExtractTarBz2(string archive, string outputDir)
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            RunProcess("tar", new[] { "-xjf", archive, "-C", outputDir });
        }
        else
        {
            // macOS / Linux: bsdtar handles bz2 natively
            var tool = File.Exists("/usr/bin/bsdtar") ? "bsdtar" : "tar";
            RunProcess(tool, new[] { "-xjf", archive, "-C", outputDir });
        }
    }

    private static void RunProcess(string exe, string[] args)
    {
        var psi = new ProcessStartInfo(exe, string.Join(" ", args.Select(a =>
        {
            if (a.Contains(' ') || a.Contains('"'))
                return "\"" + a.Replace("\"", "\\\"") + "\"";
            return a;
        })))
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        using var p = Process.Start(psi);
        if (p == null) throw new InvalidOperationException($"Could not start {exe}.");
        p.WaitForExit();
        if (p.ExitCode != 0)
        {
            var err = p.StandardError.ReadToEnd();
            throw new InvalidOperationException($"{exe} exited {p.ExitCode}: {err}");
        }
    }
}