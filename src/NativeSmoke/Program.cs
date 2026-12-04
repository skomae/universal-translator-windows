// M0 native smoke harness.
//
// Proves three things on a single Windows runner:
//   1. bergamot_translator.dll (built from bergamot-translator + marian-nmt via
//      CMake/MSVC) exports `translate` and P/Invoke round-trips UTF-8 text.
//   2. zh->en and en->zh translation through that DLL.
//   3. Offline ASR through the official sherpa-onnx .NET bindings (Moonshine).
//
// Exits non-zero if any of the three outputs is empty, so a green CI run is
// real proof that the plumbing works.
using System.Runtime.InteropServices;
using SherpaOnnx;

class NativeSmoke
{
    // Exported as the undecorated name `translate` on x64 MSVC.
    // UTF-8 marshalling for both input params (LPUTF8Str), and the return value
    // is read back manually so the CLR never tries to free the static buffer.
    [DllImport("bergamot_translator.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr translate(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string configYamlPath,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string utf8Text);

    // Tear the marian AsyncService down cleanly; destroying it as a DLL static
    // during process exit faults (0xC0000005) on Windows.
    [DllImport("bergamot_translator.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern void translate_shutdown();

    const string DllExportSymbol = "translate";

    static string Translate(string configYamlPath, string text)
    {
        IntPtr p = translate(configYamlPath, text);
        if (p == IntPtr.Zero)
            throw new Exception("translate() returned a null pointer");
        return Marshal.PtrToStringUTF8(p) ?? "";
    }

    static int Main(string[] args)
    {
        string modelsDir = args.Length > 0 ? args[0] : "models/bergamot";
        string asrDir = args.Length > 1 ? args[1] : "models/asr/sherpa-onnx-moonshine-tiny-en-int8";
        string wavPath = args.Length > 2 ? args[2] : "models/asr/sherpa-onnx-moonshine-tiny-en-int8/test_wavs/0.wav";

        int failures = 0;

        // --- 1) zh -> en -----------------------------------------------------
        string zhEn = "";
        try
        {
            zhEn = Translate(Path.Combine(modelsDir, "config.zhen.yml"), "今天天气很好");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"ZH_EN_ERROR={ex.Message}");
        }
        Console.WriteLine($"ZH_EN={zhEn}");
        if (string.IsNullOrWhiteSpace(zhEn)) failures++;

        // --- 2) en -> zh -----------------------------------------------------
        string enZh = "";
        try
        {
            enZh = Translate(Path.Combine(modelsDir, "config.enzh.yml"), "Hello, how are you?");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"EN_ZH_ERROR={ex.Message}");
        }
        Console.WriteLine($"EN_ZH={enZh}");
        if (string.IsNullOrWhiteSpace(enZh)) failures++;

        // --- 3) ASR via sherpa-onnx -----------------------------------------
        string asr = "";
        try
        {
            asr = Transcribe(asrDir, wavPath);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"ASR_ERROR={ex.Message}");
        }
        Console.WriteLine($"ASR={asr}");
        if (string.IsNullOrWhiteSpace(asr)) failures++;

        // --- 4) proof metadata ----------------------------------------------
        Console.WriteLine($"DLL_EXPORT={DllExportSymbol}");
        Console.WriteLine($"MODEL_AND_PKG=sherpa-onnx-moonshine-tiny-en-int8;org.k2fsa.sherpa.onnx 2.0.3");

        // Tear down the native service before exit so the process ends cleanly
        // (the DLL's static destructors fault on Windows).
        try { translate_shutdown(); } catch { /* teardown is best-effort */ }

        return failures == 0 ? 0 : 1;
    }

    static string Transcribe(string asrDir, string wavPath)
    {
        var config = new OfflineRecognizerConfig();
        config.FeatConfig.SampleRate = 16000;
        config.FeatConfig.FeatureDim = 80;
        config.ModelConfig.Tokens = Path.Combine(asrDir, "tokens.txt");
        config.ModelConfig.Moonshine.Preprocessor = Path.Combine(asrDir, "preprocess.onnx");
        config.ModelConfig.Moonshine.Encoder = Path.Combine(asrDir, "encode.int8.onnx");
        config.ModelConfig.Moonshine.UncachedDecoder = Path.Combine(asrDir, "uncached_decode.int8.onnx");
        config.ModelConfig.Moonshine.CachedDecoder = Path.Combine(asrDir, "cached_decode.int8.onnx");
        config.ModelConfig.NumThreads = 2;
        config.ModelConfig.Debug = 0;
        config.DecodingMethod = "greedy_search";

        using var recognizer = new OfflineRecognizer(config);
        using var stream = recognizer.CreateStream();

        var (sampleRate, samples) = ReadWav(wavPath);
        stream.AcceptWaveform(sampleRate, samples);
        recognizer.Decode(stream);
        return stream.Result?.Text ?? "";
    }

    // Minimal 16-bit PCM WAV reader (handles the fmt / data chunks and any
    // extra chunks before the data chunk).
    static (int SampleRate, float[] Samples) ReadWav(string path)
    {
        using var fs = File.OpenRead(path);
        using var br = new BinaryReader(fs);

        if (new string(br.ReadChars(4)) != "RIFF") throw new Exception("not a RIFF/WAV file");
        br.ReadInt32(); // riff size
        if (new string(br.ReadChars(4)) != "WAVE") throw new Exception("not a WAVE file");

        int sampleRate = 16000;
        short bitsPerSample = 16;
        byte[]? data = null;

        while (br.BaseStream.Position < br.BaseStream.Length)
        {
            string id = new string(br.ReadChars(4));
            int size = br.ReadInt32();
            long chunkStart = br.BaseStream.Position;
            if (id == "fmt ")
            {
                br.ReadInt16();                       // audio format
                br.ReadInt16();                       // channels
                sampleRate = br.ReadInt32();
                br.ReadInt32();                       // byte rate
                br.ReadInt16();                       // block align
                bitsPerSample = br.ReadInt16();
                br.BaseStream.Seek(chunkStart + size, SeekOrigin.Begin);
            }
            else if (id == "data")
            {
                data = br.ReadBytes(size);
            }
            else
            {
                br.BaseStream.Seek(chunkStart + size, SeekOrigin.Begin);
            }
        }

        if (data == null) throw new Exception("no data chunk in WAV");
        int bytesPerSample = bitsPerSample / 8;
        int count = data.Length / bytesPerSample;
        var samples = new float[count];
        for (int i = 0; i < count; i++)
        {
            short s = BitConverter.ToInt16(data, i * bytesPerSample);
            samples[i] = s / 32768.0f;
        }
        return (sampleRate, samples);
    }
}
