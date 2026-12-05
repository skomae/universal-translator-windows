using UniversalTranslator;
using Xunit;

namespace UniversalTranslator.Core.Tests;

/// <summary>
/// The release zip puts the exe, the DLL and <c>models\</c> in one folder, and
/// the app must resolve all of it with no arguments and no env vars.
/// </summary>
public class AppOptionsTests
{
    [Fact]
    public void FlatSenseVoiceFolderWinsWhenPresent()
    {
        using var temp = new TempDir();
        var asr = Path.Combine(temp.Path, "asr", "sensevoice");
        Directory.CreateDirectory(asr);
        File.WriteAllText(Path.Combine(asr, "model.int8.onnx"), "onnx");
        File.WriteAllText(Path.Combine(asr, "tokens.txt"), "tokens");

        var options = new AppOptions(temp.Path);

        Assert.Equal(asr, options.AsrModelDir);
        Assert.Equal(Path.Combine(temp.Path, "bergamot"), options.BergamotDir);
        Assert.Equal(Path.Combine(temp.Path, "bergamot", "config.zhen.yml"), options.ZhEnConfig);
        Assert.Equal(Path.Combine(temp.Path, "bergamot", "config.enzh.yml"), options.EnZhConfig);
    }

    [Fact]
    public void ArchiveFolderLayoutStillWorks()
    {
        using var temp = new TempDir();
        var asr = Path.Combine(temp.Path, "asr", AppOptions.SenseVoiceFolder);
        Directory.CreateDirectory(asr);
        File.WriteAllText(Path.Combine(asr, "model.int8.onnx"), "onnx");

        Assert.Equal(asr, new AppOptions(temp.Path).AsrModelDir);
    }

    [Fact]
    public void MissingModelsFallBackToTheShortFolder()
    {
        using var temp = new TempDir();

        Assert.Equal(
            Path.Combine(temp.Path, "asr", AppOptions.SenseVoiceShortFolder),
            new AppOptions(temp.Path).AsrModelDir);
    }
}
