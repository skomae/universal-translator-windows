using System.Formats.Tar;
// The class exposes a Directory(archive) accessor, which shadows System.IO.Directory
// inside its own body; alias the type so the file-system calls still compile.
using IODir = System.IO.Directory;

namespace UniversalTranslator.Core;

/// <summary>
/// Downloads and unpacks sherpa-onnx model archives into app storage — the pure file
/// half (Kotlin's <c>ModelManager</c> minus the Android asset manager, HTTP client and
/// bzip2 stream, which are I/O/native concerns M2 provides).
///
/// Layout and marker rules are ported exactly: one folder per release asset under
/// <c>&lt;filesDir&gt;/models</c>, a <c>.complete</c> file holding the archive name marks an
/// installed model, folders are flattened on unpack, and only <c>tokens.txt</c> and
/// <c>*.int8.onnx</c> are kept.
/// </summary>
public sealed class ModelManager
{
    public const string MarkerFile = ".complete";
    private const string ModelsFolder = "models";

    private readonly string _modelsDir;

    public ModelManager(string filesDir)
    {
        _modelsDir = Path.Combine(filesDir, ModelsFolder);
        IODir.CreateDirectory(_modelsDir);
    }

    public string ModelsDir => _modelsDir;

    /// <summary>Folder of the model unpacked from the release asset <paramref name="archive"/>.</summary>
    public string Directory(string archive) => Path.Combine(_modelsDir, archive);

    public bool IsInstalled(string archive) => File.Exists(Path.Combine(Directory(archive), MarkerFile));

    /// <summary>Deletes an archive's model folder (e.g. after it failed to load) so it downloads fresh.</summary>
    public void Discard(string archive)
    {
        var dir = Directory(archive);
        if (IODir.Exists(dir)) IODir.Delete(dir, recursive: true);
    }

    /// <summary>Which entries inside an archive are kept (by file name; folders are flattened).</summary>
    public static bool Wanted(string name) =>
        name.EndsWith("tokens.txt", StringComparison.Ordinal)
        || name.EndsWith(".int8.onnx", StringComparison.Ordinal);

    /// <summary>
    /// Streams the (already decompressed) tar at <paramref name="tarStream"/> straight into the
    /// folder for <paramref name="archive"/>, keeping only the files <paramref name="keep"/>
    /// accepts (by name; folders inside the archive are flattened). <paramref name="progress"/>
    /// reports 0..1. Already-installed archives short-circuit.
    /// </summary>
    public void Install(
        string archive,
        Stream tarStream,
        Func<string, bool>? keep = null,
        Action<double>? progress = null)
    {
        keep ??= Wanted;
        progress ??= _ => { };

        if (IsInstalled(archive))
        {
            progress(1.0);
            return;
        }

        var target = Directory(archive);
        if (IODir.Exists(target)) IODir.Delete(target, recursive: true);
        IODir.CreateDirectory(target);

        var counting = new CountingStream(tarStream, read =>
        {
            var total = tarStream.CanSeek ? tarStream.Length : 0;
            if (total > 0) progress(Math.Min(read / (double)total, 0.999));
        });

        using (var tar = new TarReader(counting))
        {
            while (tar.GetNextEntry() is { } entry)
            {
                if (entry.EntryType == TarEntryType.Directory) continue;
                var name = entry.Name.Replace('\\', '/');
                var file = name[(name.LastIndexOf('/') + 1)..];
                if (!keep(file)) continue;
                entry.ExtractToFile(Path.Combine(target, file), overwrite: true);
            }
        }

        File.WriteAllText(Path.Combine(target, MarkerFile), archive);
        progress(1.0);
    }

    /// <summary>
    /// Unpacks from an in-app asset/bundle listing (name → stream) without a tar, mirroring the
    /// Android path where <c>assets.list</c> already names the files.
    /// </summary>
    public void InstallFromFiles(
        string archive,
        IEnumerable<(string Name, Func<Stream> Open)> files,
        Func<string, bool>? keep = null,
        Action<double>? progress = null)
    {
        keep ??= Wanted;
        progress ??= _ => { };

        if (IsInstalled(archive))
        {
            progress(1.0);
            return;
        }

        var target = Directory(archive);
        if (IODir.Exists(target)) IODir.Delete(target, recursive: true);
        IODir.CreateDirectory(target);

        var list = files.ToList();
        for (var i = 0; i < list.Count; i++)
        {
            var (name, open) = list[i];
            if (keep(name))
            {
                using var input = open();
                using var output = File.Create(Path.Combine(target, Path.GetFileName(name)));
                input.CopyTo(output, 1 << 16);
            }

            progress((i + 1.0) / list.Count * 0.999);
        }

        File.WriteAllText(Path.Combine(target, MarkerFile), archive);
        progress(1.0);
    }

    /// <summary>Counts bytes read and reports progress in coarse (~512 KB) steps, like Kotlin.</summary>
    private sealed class CountingStream : Stream
    {
        private readonly Stream _inner;
        private readonly Action<long> _onRead;
        private long _count;
        private long _lastReported;

        public CountingStream(Stream inner, Action<long> onRead)
        {
            _inner = inner;
            _onRead = onRead;
        }

        public override bool CanRead => _inner.CanRead;
        public override bool CanSeek => _inner.CanSeek;
        public override bool CanWrite => false;
        public override long Length => _inner.Length;

        public override long Position
        {
            get => _inner.Position;
            set => _inner.Position = value;
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            var n = _inner.Read(buffer, offset, count);
            if (n > 0) Advance(n);
            return n;
        }

        public override int Read(Span<byte> buffer)
        {
            var n = _inner.Read(buffer);
            if (n > 0) Advance(n);
            return n;
        }

        public override void Flush() => _inner.Flush();
        public override long Seek(long offset, SeekOrigin origin) => _inner.Seek(offset, origin);
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        private void Advance(long n)
        {
            _count += n;
            if (_count - _lastReported > 512 * 1024)
            {
                _lastReported = _count;
                _onRead(_count);
            }
        }
    }
}
