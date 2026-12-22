using HaiDaoChuan.Transport;

namespace HaiDaoChuan;

public sealed class LocalFiles
{
    public string DirectoryPath { get; }
    private readonly string _outbox;

    public LocalFiles(string directory)
    {
        DirectoryPath = Path.GetFullPath(directory);
        _outbox = Path.Combine(DirectoryPath, "outbox");
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(DirectoryPath);
        else Directory.CreateDirectory(DirectoryPath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    public Preferences Load()
    {
        var settings = Preferences.Load(DirectoryPath);
        if (OperatingSystem.IsAndroid()) settings.Folder = Path.Combine(DirectoryPath, "received");
        return settings;
    }

    public static StagedFile Select(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists) throw new FileNotFoundException();
        Protocol.CheckFileName(info.Name);
        return new StagedFile { Path = info.FullName, Length = info.Length };
    }

    // 安卓的文档 URI 可能不可定位且授权会到期。流式暂存，确保应用重启后仍能续传。
    public async Task<StagedFile> ImportAsync(string name, Stream input, CancellationToken token)
    {
        Protocol.CheckFileName(name);
        var dir = Path.Combine(_outbox, Guid.NewGuid().ToString("N"));
        var path = Path.Combine(dir, name);
        Directory.CreateDirectory(dir);
        try
        {
            await using (var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                Protocol.BlockSize, FileOptions.Asynchronous | FileOptions.SequentialScan))
                await input.CopyToAsync(output, Protocol.BlockSize, token).ConfigureAwait(false);
            return Select(path);
        }
        catch
        {
            ReleaseCopy(path);
            throw;
        }
    }

    public void ReleaseCopy(string path)
    {
        if (string.IsNullOrEmpty(path)) return;
        var parent = Path.GetDirectoryName(Path.GetFullPath(path));
        if (parent == null || Path.GetDirectoryName(parent) != _outbox ||
            !Guid.TryParseExact(Path.GetFileName(parent), "N", out _)) return;
        try
        {
            if (!Directory.Exists(parent) || (File.GetAttributes(parent) & FileAttributes.ReparsePoint) != 0) return;
            File.Delete(path);
            Directory.Delete(parent);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
