using System.Collections.ObjectModel;
using System.Net;
using System.Net.Sockets;
using HaiDaoChuan.Transport;

namespace HaiDaoChuan;

// 所有集合及状态变更均回到同一界面线程，传输和校验在后台运行。
public sealed class TransferSession : IDisposable
{
    private readonly Action<Action> _dispatch;
    private readonly LocalFiles _files;
    private readonly Preferences _settings;
    private readonly Identity _identity;
    private readonly Receiver _receiver;
    private readonly CancellationTokenSource _closed = new();
    private readonly Dictionary<string, DateTime> _seen = new();
    private readonly HashSet<string> _direct = new();
    private readonly List<Incoming> _pending = new();
    private readonly Dictionary<Incoming, Job> _incoming = new();
    private readonly Queue<Job> _queue = new();
    private Discovery _discovery;
    private CancellationTokenSource _sending;
    private Job _current;
    private bool _scanning;
    private bool _disposed;

    public ObservableCollection<Peer> Peers { get; } = new();
    public ObservableCollection<Job> Jobs { get; }
    public Incoming Request => _pending.FirstOrDefault();
    public string Folder => _settings.Folder;
    public bool CanDiscover => _discovery != null;
    public bool Transferring => _current != null || _queue.Count > 0 || _incoming.Count > 0 ||
        _pending.Count > 0 || Jobs.Any(j => j.Active);
    public void AttachUpdates(Updates.UpdateController updates) => updates.Attach(_receiver);
    public string[] Addresses { get; private set; } = Array.Empty<string>();
    public event Action Changed;
    public event Action<string> Error;

    public TransferSession(LocalFiles files, Action<Action> dispatch, int port = 42861)
    {
        _dispatch = dispatch;
        _files = files;
        _settings = files.Load();
        Jobs = new ObservableCollection<Job>(_settings.History);
        _identity = new Identity(files.DirectoryPath);
        _receiver = new Receiver(_identity, () => Folder, port);
        _receiver.Requested += offer => Post(() => { _pending.Add(offer); Changed?.Invoke(); });
        _receiver.Progressed += (offer, update) => Post(() =>
        {
            if (_incoming.TryGetValue(offer, out var job)) job.Apply(update);
        });
        _receiver.Finished += (offer, path, error) => Post(() => Finish(offer, path, error));
    }

    public void Start()
    {
        var interfaces = Lan.Interfaces();
        _receiver.Start();
        _discovery = new Discovery(_identity.Fingerprint, Lan.DeviceName, _receiver.Port);
        _discovery.Found += (peer, online) => Post(() => UpdatePeer(peer, online));
        try { _discovery.Start(interfaces); }
        catch (SocketException)
        {
            _discovery.Dispose();
            _discovery = null;
        }
        SetAddresses(interfaces);
    }

    private void Post(Action action) => _dispatch(() => { if (!_disposed) action(); });

    private void SetAddresses(LanAddress[] interfaces)
    {
        Addresses = interfaces.Select(a => a.Address.ToString()).Distinct().ToArray();
        Changed?.Invoke();
    }

    private void UpdatePeer(Peer peer, bool online)
    {
        if (peer.Fingerprint == _identity.Fingerprint) return;
        var previous = Peers.FirstOrDefault(p => p.Address == peer.Address);
        if (online)
        {
            _seen[peer.Address] = DateTime.UtcNow;
            if (previous?.Fingerprint == peer.Fingerprint && previous.Name == peer.Name) return;
            if (previous != null) Peers.Remove(previous);
            Peers.Add(peer);
        }
        else
        {
            if (previous?.Fingerprint != peer.Fingerprint) return;
            _direct.Remove(peer.Address);
            _seen.Remove(peer.Address);
            Peers.Remove(previous);
        }
        Changed?.Invoke();
    }

    public async Task<Peer> ConnectAsync(string address)
    {
        if (!IPAddress.TryParse(address, out var ip) || ip.ToString() != address ||
            !Lan.Allows(ip, Lan.Interfaces()) || IPAddress.IsLoopback(ip) || Addresses.Contains(address))
            throw new TransferException("请输入对方的局域网 IPv4 地址。");
        var peer = await Sender.ProbeAsync(address, _closed.Token, _receiver.Port);
        _closed.Token.ThrowIfCancellationRequested();
        if (peer.Fingerprint == _identity.Fingerprint) throw new TransferException("不能连接本机。");
        _direct.Add(address);
        UpdatePeer(peer, true);
        return Peers.First(p => p.Address == address);
    }

    public async Task RefreshAsync(bool query)
    {
        if (_scanning || _disposed) return;
        _scanning = true;
        try
        {
            var interfaces = await Task.Run(Lan.Interfaces);
            if (_disposed) return;
            SetAddresses(interfaces);
            _discovery?.Announce(interfaces, query);
            await Task.WhenAll(Peers.Where(p => _direct.Contains(p.Address)).ToArray().Select(async peer =>
            {
                try
                {
                    var found = await Sender.ProbeAsync(peer.Address, _closed.Token, _receiver.Port);
                    if (!_disposed && found.Fingerprint == peer.Fingerprint) UpdatePeer(found, true);
                }
                catch (Exception) { /* 连续失联的设备由下方统一移除。 */ }
            }));
            if (!_disposed)
                foreach (var peer in Peers.ToArray())
                    if ((DateTime.UtcNow - _seen[peer.Address]).TotalSeconds > 26) UpdatePeer(peer, false);
        }
        catch (Exception ex) { if (!_disposed) Error?.Invoke(Display.Message(ex)); }
        finally { _scanning = false; }
    }

    public void SetFolder(string path)
    {
        if (!Path.IsPathFullyQualified(path) || !Directory.Exists(path))
            throw new DirectoryNotFoundException();
        _settings.Folder = path;
        Save();
    }

    public void Respond(bool accept)
    {
        var offer = Request;
        if (offer == null) return;
        _pending.RemoveAt(0);
        if (offer.Respond(accept) && accept)
        {
            var previous = Jobs.FirstOrDefault(j => j.Receiving && !j.Active && !j.Completed &&
                j.FileName == offer.FileName && j.Digest == offer.Digest && j.LocalPath == offer.Folder);
            if (previous != null) Jobs.Remove(previous);
            var job = new Job
            {
                Receiving = true, Peer = new Peer { Name = offer.Computer, Address = offer.Address },
                LocalPath = offer.Folder, FileName = offer.FileName, Length = offer.Length,
                Digest = offer.Digest, Transferred = offer.Existing, Status = JobStatus.Moving
            };
            _incoming.Add(offer, job);
            Jobs.Insert(0, job);
            Save();
        }
        Changed?.Invoke();
    }

    private void Finish(Incoming offer, string path, Exception error)
    {
        _pending.Remove(offer);
        if (_incoming.Remove(offer, out var job))
        {
            if (path != null)
            {
                job.LocalPath = path;
                job.FileName = Path.GetFileName(path);
                job.Transferred = job.Length;
                job.Status = JobStatus.Done;
            }
            else
            {
                job.Status = error is IOException or SocketException or OperationCanceledException
                    ? JobStatus.Interrupted : JobStatus.Failed;
                job.Problem = error == null ? "传输中断" : Display.Message(error);
            }
            job.Refresh();
            Save();
        }
        Changed?.Invoke();
    }

    public void Send(Peer peer, IEnumerable<StagedFile> files)
    {
        foreach (var file in files)
        {
            var job = new Job { FileName = file.Name, LocalPath = file.Path, Length = file.Length, Peer = peer };
            Jobs.Insert(0, job);
            _queue.Enqueue(job);
        }
        Save();
        ProcessQueue();
    }

    public void Pause(Job job)
    {
        if (job.Receiving) _incoming.FirstOrDefault(pair => pair.Value == job).Key?.Pause();
        else if (job == _current) _sending?.Cancel();
        else if (job.Status == JobStatus.Queued)
        {
            job.Status = JobStatus.Paused;
            job.Refresh();
            Save();
        }
    }

    public void Resume(Job job)
    {
        if (!job.CanContinue) return;
        job.Peer = Peers.FirstOrDefault(p => p.Fingerprint == job.Peer.Fingerprint) ?? job.Peer;
        job.Status = JobStatus.Queued;
        job.Problem = null;
        job.Refresh();
        if (!_queue.Contains(job)) _queue.Enqueue(job);
        Save();
        ProcessQueue();
    }

    public void Remove(Job job)
    {
        if (job.Active) return;
        Jobs.Remove(job);
        if (!job.Receiving && OperatingSystem.IsAndroid()) _files.ReleaseCopy(job.LocalPath);
        Save();
    }

    private async void ProcessQueue()
    {
        if (_current != null) return;
        while (!_disposed && _queue.TryDequeue(out var job))
        {
            if (!Jobs.Contains(job) || job.Status != JobStatus.Queued) continue;
            _current = job;
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(_closed.Token);
            _sending = cts;
            try
            {
                await Sender.SendAsync(job.Peer, job.LocalPath, job.Length, job.Digest, update => Post(() =>
                {
                    if (_sending != cts || cts.IsCancellationRequested) return;
                    job.Apply(update);
                    if (update.Stage == Stage.Connecting) Save();
                }), cts.Token, _receiver.Port);
                job.Transferred = job.Length;
                job.Status = JobStatus.Done;
                if (OperatingSystem.IsAndroid()) _files.ReleaseCopy(job.LocalPath);
            }
            catch (Exception ex)
            {
                job.Status = cts.IsCancellationRequested ? JobStatus.Paused : JobStatus.Failed;
                job.Problem = cts.IsCancellationRequested ? null : Display.Message(ex);
            }
            finally
            {
                _sending = null;
                _current = null;
                job.Refresh();
                if (!_disposed) Save();
            }
        }
    }

    private void Save()
    {
        try
        {
            _settings.History = Jobs.ToList();
            _settings.Save(_files.DirectoryPath);
        }
        catch (Exception ex) { Error?.Invoke("无法保存任务：" + ex.Message); }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _closed.Cancel();
        foreach (var offer in _pending) offer.Respond(false);
        _discovery?.Dispose();
        _receiver.Dispose();
        _identity.Dispose();
    }
}
