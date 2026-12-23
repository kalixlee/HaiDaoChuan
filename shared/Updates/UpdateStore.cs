using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using HaiDaoChuan.Transport;

namespace HaiDaoChuan.Updates;

internal sealed class UpdateStore
{
    private readonly string _directory;
    private readonly string _index;
    private readonly string _disabled;
    private volatile ReleaseCatalog _catalog;
    private volatile bool _sharing;
    private readonly SemaphoreSlim _uploads = new(2);
    internal const byte Query = 3, Fetch = 4;
    public ReleaseCatalog Catalog => _catalog;
    public bool Sharing => _sharing;

    public UpdateStore(string directory)
    {
        _directory = Path.GetFullPath(directory);
        _index = Path.Combine(_directory, "updates.json");
        _disabled = Path.Combine(_directory, "share.off");
        _sharing = !File.Exists(_disabled);
    }

    public void SetSharing(bool on)
    {
        Directory.CreateDirectory(_directory);
        if (on) File.Delete(_disabled);
        else File.WriteAllText(_disabled, "");
        _sharing = on;
    }

    public void Load(Version current)
    {
        var file = new FileInfo(_index);
        if (!file.Exists || file.Length > ReleaseCatalog.MaxBytes ||
            (file.Attributes & FileAttributes.ReparsePoint) != 0) return;
        var saved = ReleaseCatalog.Verify(File.ReadAllText(_index));
        if (saved.Number >= current) _catalog = saved;
    }

    public void Commit(ReleaseCatalog release)
    {
        var old = _catalog;
        if (old != null && old.Number >= release.Number) return;
        Directory.CreateDirectory(_directory);
        var tmp = _index + "." + Guid.NewGuid().ToString("N");
        try
        {
            using (var writer = new StreamWriter(new FileStream(tmp, FileMode.CreateNew, FileAccess.Write)))
                writer.Write(release.SignedText);
            File.Move(tmp, _index, true);
            _catalog = release;
        }
        finally { TryDelete(tmp); }
        if (old == null) return;
        foreach (var p in old.Packages) TryDelete(PathFor(p));
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    public string PathFor(UpdatePackage package) => Path.Combine(_directory, package.Name);

    public bool Cached(UpdatePackage package)
    {
        var file = new FileInfo(PathFor(package));
        return file.Exists && file.Length == package.Size && (file.Attributes & FileAttributes.ReparsePoint) == 0;
    }

    // 保持同一个只读句柄，校验的字节就是实际共享或交给安装器的字节。
    public FileStream OpenVerified(UpdatePackage package, CancellationToken token)
    {
        if (_catalog?.Packages.Contains(package) != true || !Cached(package)) return null;
        var file = File.Open(PathFor(package), FileMode.Open, FileAccess.Read, FileShare.Read);
        try
        {
            if (file.Length == package.Size && Protocol.Hash(file, token, static _ => { }) == package.Sha256)
            {
                file.Position = 0;
                return file;
            }
        }
        catch { file.Dispose(); throw; }
        file.Dispose();
        return null;
    }

    public async Task SaveAsync(UpdatePackage package, Stream source, Action<int> progress, CancellationToken token)
    {
        if (_catalog?.Packages.Contains(package) != true) throw new InvalidDataException();
        var path = PathFor(package);
        var tmp = path + "." + Guid.NewGuid().ToString("N") + ".part";
        try
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using (var output = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                65536, FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                var buffer = new byte[131072];
                long done = 0;
                int last = -1;
                while (done < package.Size)
                {
                    var count = (int)Math.Min(buffer.Length, package.Size - done);
                    var n = await source.ReadAsync(buffer.AsMemory(0, count), token).ConfigureAwait(false);
                    if (n == 0) throw new EndOfStreamException();
                    await output.WriteAsync(buffer.AsMemory(0, n), token).ConfigureAwait(false);
                    hash.AppendData(buffer, 0, n);
                    done += n;
                    int value = (int)(100 * done / package.Size);
                    if (value != last) progress(last = value);
                }
                if (Convert.ToHexString(hash.GetHashAndReset()) != package.Sha256)
                    throw new InvalidDataException("更新包校验失败。");
            }
            token.ThrowIfCancellationRequested();
            File.Move(tmp, path, true);
        }
        finally { TryDelete(tmp); }
    }

    // 沿用已验证对端指纹的传输连接，网络请求只有摘要，没有可由对方指定的路径。
    public void Serve(byte command, BinaryReader reader, BinaryWriter writer)
    {
        var release = _catalog;
        if (!_sharing || release == null || command is not (Query or Fetch)) return;
        try
        {
            if (command == Query)
            {
                Protocol.WriteText(writer, release.SignedText);
                Protocol.WriteText(writer, string.Join(",", release.Packages.Where(Cached).Select(p => p.Sha256)));
                return;
            }
            var digest = Protocol.ReadText(reader, 64);
            var package = release.Packages.FirstOrDefault(p => p.Sha256 == digest);
            if (package == null || !_uploads.Wait(0)) return;
            try
            {
                using var file = OpenVerified(package, CancellationToken.None);
                if (file == null) return;
                writer.Write(file.Length);
                file.CopyTo(writer.BaseStream, 131072);
            }
            finally { _uploads.Release(); }
        }
        catch (UnauthorizedAccessException) { /* 不提供无法读取的缓存。 */ }
        catch (CryptographicException) { }
    }
}
