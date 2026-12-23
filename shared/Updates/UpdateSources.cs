using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using HaiDaoChuan.Transport;

namespace HaiDaoChuan.Updates;

internal sealed class UpdateSources
{
    private sealed record Source(ReleaseCatalog Catalog, Peer Peer, string[] Digests);
    private readonly UpdateStore _store;
    private readonly int _port;
    private readonly HttpClient _http;
    private Source[] _available = [];
    private static readonly HttpClient GitHub = new()
    {
        Timeout = Timeout.InfiniteTimeSpan,
        MaxResponseContentBufferSize = ReleaseCatalog.MaxBytes
    };

    public UpdateSources(UpdateStore store, int port = Protocol.Port, HttpClient http = null)
    {
        _store = store;
        _port = port;
        _http = http ?? GitHub;
    }

    private static HttpRequestMessage Request(string url)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.ParseAdd("HaiDaoChuan-Updater/1");
        return request;
    }

    private async Task<Source> OnlineAsync(CancellationToken token)
    {
        // 仓库中的签名索引也覆盖试用版，不依赖只返回正式版的 releases/latest。
        foreach (string url in new[]
        {
            "https://raw.githubusercontent.com/kalixlee/HaiDaoChuan/main/updates.json",
            "https://api.github.com/repos/kalixlee/HaiDaoChuan/contents/updates.json?ref=main"
        })
        {
            token.ThrowIfCancellationRequested();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(5));
            try
            {
                using var request = Request(url);
                request.Headers.Accept.ParseAdd("application/vnd.github.raw+json");
                using var response = await _http.SendAsync(request, timeout.Token).ConfigureAwait(false);
                response.EnsureSuccessStatusCode();
                var text = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
                return new Source(ReleaseCatalog.Verify(text), null, []);
            }
            catch (Exception) when (!token.IsCancellationRequested) { /* 另一入口或局域网仍可能可用。 */ }
        }
        return null;
    }

    private Source Query(Peer peer, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(3));
        try
        {
            return Sender.Connect(peer.Address, _port, peer.Fingerprint, timeout.Token, (_, reader, writer) =>
            {
                writer.Write(UpdateStore.Query);
                var text = Protocol.ReadText(reader, ReleaseCatalog.MaxBytes);
                var digests = Protocol.ReadText(reader, 512).Split(',');
                return new Source(ReleaseCatalog.Verify(text), peer, digests);
            });
        }
        catch (Exception) when (!token.IsCancellationRequested) { return null; }
    }

    public async Task<string> CheckAsync(Peer[] peers, Version current, CancellationToken token)
    {
        if (_store.Catalog == null)
        {
            try { _store.Load(current); }
            catch (Exception) { /* 缓存异常时只信任重新验证的来源。 */ }
        }
        var online = OnlineAsync(token);
        var sources = new List<Source>();
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(token);
        budget.CancelAfter(TimeSpan.FromSeconds(8));
        foreach (var batch in peers.Where(p => Protocol.IsHash(p.Fingerprint)).DistinctBy(p => p.Address).Chunk(4))
        {
            if (budget.IsCancellationRequested) break;
            try
            {
                var results = await Task.WhenAll(batch.Select(p => Task.Run(() => Query(p, budget.Token), budget.Token)));
                sources.AddRange(results.Where(s => s != null));
            }
            catch (Exception) when (budget.IsCancellationRequested) { break; }
        }
        var remote = await online;
        token.ThrowIfCancellationRequested();
        if (remote != null) sources.Add(remote);
        var newest = sources.OrderByDescending(s => s.Catalog.Number).FirstOrDefault();
        if (newest != null && newest.Catalog.Number >= current) _store.Commit(newest.Catalog);
        _available = sources.Where(s => s.Peer != null && s.Catalog.Version == _store.Catalog?.Version).ToArray();
        if (newest == null) return _store.Catalog == null ? "未能获取有效清单，请稍后重试" : "离线 · 使用已签名的本地清单";
        var origin = remote == null ? "局域网" : _available.Length == 0 ? "GitHub" : "GitHub 和局域网";
        return $"已检查：{origin}";
    }

    private void FetchPeer(Peer peer, UpdatePackage package, Action<int> progress, CancellationToken token)
    {
        Sender.Connect(peer.Address, _port, peer.Fingerprint, token, (_, reader, writer) =>
        {
            writer.Write(UpdateStore.Fetch);
            Protocol.WriteText(writer, package.Sha256);
            if (reader.ReadInt64() != package.Size) throw new InvalidDataException();
            _store.SaveAsync(package, reader.BaseStream, progress, token).GetAwaiter().GetResult();
            return true;
        });
    }

    public async Task<string> DownloadAsync(UpdatePackage package, Action<string, int> progress, CancellationToken token)
    {
        using (var existing = _store.OpenVerified(package, token))
            if (existing != null) return "本地缓存";
        foreach (var source in _available.Where(s => s.Digests.Contains(package.Sha256)).Take(3))
        {
            token.ThrowIfCancellationRequested();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(12));
            try
            {
                var name = "局域网 · " + source.Peer.Address;
                progress(name, 0);
                FetchPeer(source.Peer, package, value =>
                {
                    timeout.CancelAfter(TimeSpan.FromSeconds(30));
                    progress(name, value);
                }, timeout.Token);
                return name;
            }
            catch (Exception) when (!token.IsCancellationRequested) { /* 同伴离线或缓存无效，换源。 */ }
        }
        token.ThrowIfCancellationRequested();
        progress("GitHub", 0);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromSeconds(45));
        using var request = Request(_store.Catalog.Url(package));
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, limit.Token);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength is long length && length != package.Size)
            throw new InvalidDataException("更新包大小不符。");
        await using var stream = await response.Content.ReadAsStreamAsync(limit.Token);
        await _store.SaveAsync(package, stream, value =>
        {
            limit.CancelAfter(TimeSpan.FromMinutes(2));
            progress("GitHub", value);
        }, limit.Token);
        return "GitHub";
    }
}
