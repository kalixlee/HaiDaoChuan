using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using HaiDaoChuan.Transport;

namespace HaiDaoChuan.Updates;

// 与发送队列共用界面线程。网络、验签和文件校验在后台完成。
public sealed class UpdateController : IDisposable
{
    private readonly UpdateStore _store;
    private readonly UpdateSources _sources;
    private readonly Func<Peer[]> _peers;
    private readonly Func<bool> _busy;
    private readonly Action<string, UpdatePackage> _install;
    private readonly CancellationTokenSource _closed = new();
    private CancellationTokenSource _operation;
    private readonly Version _current;
    private Receiver _receiver;
    private readonly string _platform;
    public event Action Changed;
    public event Action Found;
    public string Status { get; private set; } = "尚未检查";
    public int Progress { get; private set; } = -1;
    public bool Working => _operation != null;
    public bool Sharing => _store.Sharing;
    public UpdatePackage[] Packages => _store.Catalog?.Packages ?? [];
    public UpdatePackage Local => Packages.FirstOrDefault(p => p.Platform == _platform);
    public bool Available => Local != null && _store.Catalog.Number > _current;
    public string Heading => _store.Catalog == null ? $"当前版本 {_current}" :
        Available ? $"发现新版本 {_store.Catalog.Version}" :
        Local == null ? "此平台暂无安装包" : $"当前版本 {_current}";
    public string Details => _store.Catalog == null ? "" : _store.Catalog.Notes +
        (Local == null ? "" : $"\n{Local.Label}  ·  {Display.Bytes(Local.Size)}");
    public string[] Options => Packages.Select(p =>
        $"{p.Label}  ·  {Display.Bytes(p.Size)}{(_store.Cached(p) ? "  已缓存" : "")}").ToArray();

    public UpdateController(string directory, Func<Peer[]> peers, Func<bool> busy,
        Action<string, UpdatePackage> install)
    {
        _store = new UpdateStore(directory);
        _sources = new UpdateSources(_store);
        _peers = peers;
        _busy = busy;
        _install = install;
        _platform = UpdatePackage.LocalPlatform();
        _current = new Version(typeof(UpdateController).Assembly.GetName().Version.ToString(3));
    }

    public void Attach(Receiver receiver)
    {
        _receiver = receiver;
        receiver.ShareUpdate = _store.Serve;
    }

    public async Task WatchAsync()
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(4), _closed.Token);
            while (!_closed.IsCancellationRequested)
            {
                if (!Working) await CheckAsync();
                await Task.Delay(TimeSpan.FromHours(6), _closed.Token);
            }
        }
        catch (OperationCanceledException) when (_closed.IsCancellationRequested) { }
    }

    private void Report(string text, int progress = -1)
    {
        Status = text;
        Progress = progress;
        if (!_closed.IsCancellationRequested) Changed?.Invoke();
    }

    public void SetSharing(bool enabled)
    {
        if (enabled == Sharing) return;
        try { _store.SetSharing(enabled); Changed?.Invoke(); }
        catch (Exception) { Report("无法保存共享设置，请检查缓存目录。"); }
    }

    public Task CheckAsync() => RunAsync(async token =>
    {
        var peers = _peers();
        var previous = _store.Catalog?.Version;
        Report("正在检查 GitHub 和局域网…");
        var result = await Task.Run(() => _sources.CheckAsync(peers, _current, token), token);
        token.ThrowIfCancellationRequested();
        Report(result);
        if (Available && previous != _store.Catalog.Version) Found?.Invoke();
    });

    public Task CacheAsync(int index) => index < 0 || index >= Packages.Length
        ? Task.CompletedTask : DownloadAsync(Packages[index], false);
    public Task UpdateAsync() => Available ? DownloadAsync(Local, true) : Task.CompletedTask;
    public void Cancel() => _operation?.Cancel();

    private Task DownloadAsync(UpdatePackage package, bool install) => RunAsync(async token =>
    {
        Report("正在核对缓存…");
        var active = _operation;
        IProgress<(string Source, int Value)> progress = new Progress<(string Source, int Value)>(p =>
        {
            if (_operation == active && !token.IsCancellationRequested && Progress >= 0)
                Report($"{p.Source} · {p.Value}%", p.Value);
        });
        Report("准备下载…", 0);
        var source = await Task.Run(() => _sources.DownloadAsync(package, (s, v) => progress.Report((s, v)), token), token);
        token.ThrowIfCancellationRequested();
        Report($"{source} · 已验证并缓存 {package.Label}");
        if (!install) return;
        if (package != Local || !Available) throw new InvalidDataException();

        Report("已验证，等待收发、排队和文件操作结束。待发文件请先发送或移除。");
        while (true)
        {
            token.ThrowIfCancellationRequested();
            if (!_busy() && (_receiver == null || _receiver.IsIdle))
            {
                using var file = await Task.Run(() => _store.OpenVerified(package, token), token);
                if (file == null) throw new InvalidDataException();
                token.ThrowIfCancellationRequested();
                // 最后一次空闲判断和系统安装器交接之间不异步让出界面线程。
                if (!_busy() && (_receiver == null || _receiver.TryBeginInstall()))
                {
                    try { _install(file.Name, package); }
                    catch
                    {
                        _receiver?.CancelInstall();
                        throw;
                    }
                    return;
                }
            }
            await Task.Delay(600, token);
        }
    });

    private async Task RunAsync(Func<CancellationToken, Task> run)
    {
        if (Working || _closed.IsCancellationRequested) return;
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(_closed.Token);
        _operation = operation;
        try { await run(operation.Token); }
        catch (Exception) when (operation.IsCancellationRequested) { Report("已取消"); }
        catch (TransferException ex) { Report(ex.Message); }
        catch (InvalidDataException) { Report("更新包未通过校验，已阻止安装。"); }
        catch (Exception) { Report("更新未完成，请检查网络、存储空间或系统安装权限后重试。"); }
        finally
        {
            _operation = null;
            if (!_closed.IsCancellationRequested) Changed?.Invoke();
        }
    }

    public void Dispose()
    {
        if (_closed.IsCancellationRequested) return;
        _closed.Cancel();
        if (_receiver != null) _receiver.ShareUpdate = null;
    }
}
