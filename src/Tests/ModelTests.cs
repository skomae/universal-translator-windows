using System.Formats.Tar;
using System.Text;
using UniversalTranslator.Core;
using Xunit;

namespace UniversalTranslator.Core.Tests;

internal sealed class TempDir : IDisposable
{
    public TempDir() => Path = System.IO.Directory.CreateTempSubdirectory("ut-core-").FullName;

    public string Path { get; }

    public void Dispose()
    {
        try
        {
            System.IO.Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
            // Best effort: the OS cleans the scratch dir.
        }
    }
}

/// <summary>
/// New tests for the Android <c>ModelManager</c> file rules (Kotlin has no unit test for
/// it because it needs a Context; the port keeps the logic platform-free so it can be tested).
/// </summary>
public class ModelManagerTests
{
    private static MemoryStream Tar(params (string Name, string Content)[] entries)
    {
        var stream = new MemoryStream();
        using (var writer = new TarWriter(stream, TarEntryFormat.Pax, leaveOpen: true))
        {
            foreach (var (name, content) in entries)
            {
                writer.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, name)
                {
                    DataStream = new MemoryStream(Encoding.UTF8.GetBytes(content)),
                });
            }
        }

        stream.Position = 0;
        return stream;
    }

    [Fact]
    public void WantedKeepsOnlyTokensAndInt8Models()
    {
        Assert.True(ModelManager.Wanted("tokens.txt"));
        Assert.True(ModelManager.Wanted("model.int8.onnx"));
        Assert.False(ModelManager.Wanted("model.onnx"));
        Assert.False(ModelManager.Wanted("README.md"));
    }

    [Fact]
    public void InstallFlattensFoldersKeepsWantedEntriesAndWritesTheMarker()
    {
        using var temp = new TempDir();
        var manager = new ModelManager(temp.Path);

        using var tar = Tar(
            ("sub/tokens.txt", "tokens"),
            ("sub/model.int8.onnx", "onnx"),
            ("sub/README.md", "ignored"));

        manager.Install("sherpa-onnx-test", tar);

        var dir = manager.Directory("sherpa-onnx-test");
        Assert.True(File.Exists(Path.Combine(dir, "tokens.txt")));
        Assert.True(File.Exists(Path.Combine(dir, "model.int8.onnx")));
        Assert.False(File.Exists(Path.Combine(dir, "README.md")));
        Assert.True(manager.IsInstalled("sherpa-onnx-test"));
        Assert.Equal("sherpa-onnx-test", File.ReadAllText(Path.Combine(dir, ".complete")));
    }

    [Fact]
    public void InstallShortCircuitsWhenTheMarkerExists()
    {
        using var temp = new TempDir();
        var manager = new ModelManager(temp.Path);
        manager.Install("m", Tar(("tokens.txt", "a")));

        var tokens = Path.Combine(manager.Directory("m"), "tokens.txt");
        File.Delete(tokens);

        manager.Install("m", Tar(("tokens.txt", "b")));
        Assert.False(File.Exists(tokens));
    }

    [Fact]
    public void InstallReplacesAStaleFolder()
    {
        using var temp = new TempDir();
        var manager = new ModelManager(temp.Path);
        System.IO.Directory.CreateDirectory(manager.Directory("m"));
        File.WriteAllText(Path.Combine(manager.Directory("m"), "stale.bin"), "x");

        manager.Install("m", Tar(("tokens.txt", "a")));

        Assert.False(File.Exists(Path.Combine(manager.Directory("m"), "stale.bin")));
        Assert.True(manager.IsInstalled("m"));
    }

    [Fact]
    public void DiscardRemovesTheFolder()
    {
        using var temp = new TempDir();
        var manager = new ModelManager(temp.Path);
        manager.Install("m", Tar(("tokens.txt", "a")));
        manager.Discard("m");
        Assert.False(manager.IsInstalled("m"));
        Assert.False(System.IO.Directory.Exists(manager.Directory("m")));
    }

    [Fact]
    public void InstallReportsCompletion()
    {
        using var temp = new TempDir();
        var manager = new ModelManager(temp.Path);
        var reported = new List<double>();
        manager.Install("m", Tar(("tokens.txt", "a")), progress: reported.Add);
        Assert.Equal(1.0, reported[^1]);
    }

    [Fact]
    public void InstallFromFilesUsesTheSameRules()
    {
        using var temp = new TempDir();
        var manager = new ModelManager(temp.Path);
        var files = new (string, Func<Stream>)[]
        {
            ("tokens.txt", () => new MemoryStream(Encoding.UTF8.GetBytes("t"))),
            ("notes.txt", () => new MemoryStream(Encoding.UTF8.GetBytes("n"))),
        };

        manager.InstallFromFiles("m", files);

        Assert.True(File.Exists(Path.Combine(manager.Directory("m"), "tokens.txt")));
        Assert.False(File.Exists(Path.Combine(manager.Directory("m"), "notes.txt")));
        Assert.True(manager.IsInstalled("m"));
    }
}

/// <summary>New tests for <c>BergamotModels</c> unpack/marker/path rules.</summary>
public class BergamotModelsTests
{
    private static (string, Func<Stream>) Asset(string name, string content) =>
        (name, () => new MemoryStream(Encoding.UTF8.GetBytes(content)));

    [Fact]
    public async Task EmptyBundleUnpacksNothing()
    {
        using var temp = new TempDir();
        var models = new BergamotModels(temp.Path);
        Assert.False(await models.EnsureUnpackedAsync(Array.Empty<(string, Func<Stream>)>()));
        Assert.False(models.IsUnpacked);
    }

    [Fact]
    public async Task UnpackCopiesFilesAndWritesTheMarker()
    {
        using var temp = new TempDir();
        var models = new BergamotModels(temp.Path);

        var ok = await models.EnsureUnpackedAsync(new[] { Asset("model.bin", "m"), Asset("config.zhen.yml", "y") });

        Assert.True(ok);
        Assert.True(models.IsUnpacked);
        Assert.Equal("m", File.ReadAllText(Path.Combine(models.Dir, "model.bin")));
        Assert.Equal("unpacked", File.ReadAllText(Path.Combine(models.Dir, ".complete")));
    }

    [Fact]
    public async Task AMarkerShortCircuitsLaterCalls()
    {
        using var temp = new TempDir();
        var models = new BergamotModels(temp.Path);
        await models.EnsureUnpackedAsync(new[] { Asset("a", "1") });

        Assert.True(await models.EnsureUnpackedAsync(Array.Empty<(string, Func<Stream>)>()));
    }

    [Fact]
    public async Task AvailabilityFollowsTheMarkerOrBundledAssets()
    {
        using var temp = new TempDir();
        var models = new BergamotModels(temp.Path);
        Assert.False(models.IsAvailable(assetsBundled: false));
        Assert.True(models.IsAvailable(assetsBundled: true));
        await models.EnsureUnpackedAsync(new[] { Asset("a", "1") });
        Assert.True(models.IsAvailable(assetsBundled: false));
    }

    [Fact]
    public void ConfigPathResolvesAgainstTheModelDir()
    {
        using var temp = new TempDir();
        var models = new BergamotModels(temp.Path);
        Assert.Equal(
            Path.GetFullPath(Path.Combine(models.Dir, "config.enzh.yml")),
            models.ConfigPath("enzh"));
    }
}
