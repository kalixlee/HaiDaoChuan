using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Threading;
using System.Threading.Tasks;

namespace HaiDaoChuan.Transport
{
    public sealed class Incoming
    {
        public string Address { get; internal set; }
        public string Computer { get; internal set; }
        public string FileName { get; internal set; }
        public string Folder { get; internal set; }
        public string Digest { get; internal set; }
        public long Length { get; internal set; }
        public long Existing { get; internal set; }
        internal string Partial { get; set; }
        internal readonly TaskCompletionSource<bool> Decision = new TaskCompletionSource<bool>();
        internal readonly CancellationTokenSource Stop = new CancellationTokenSource();

        public bool Respond(bool accept) => Decision.TrySetResult(accept);
        public void Pause() => Stop.Cancel();
    }

    public sealed class Receiver : IDisposable
    {
        private readonly TcpListener _listener;
        private readonly Identity _identity;
        private readonly Func<string> _folder;
        private readonly CancellationTokenSource _shutdown = new CancellationTokenSource();
        private const int Capacity = 8;
        private readonly SemaphoreSlim _slots = new SemaphoreSlim(Capacity);
        private readonly object _admission = new object();
        private bool _installing;
        internal Action<byte, BinaryReader, BinaryWriter> ShareUpdate { get; set; }
        internal bool IsIdle => _slots.CurrentCount == Capacity;

        // 连接从握手直到最终应答写完都占用名额，检查空闲与禁止新连接必须原子完成。
        public bool TryBeginInstall()
        {
            lock (_admission)
            {
                if (_installing || !IsIdle || _shutdown.IsCancellationRequested) return false;
                return _installing = true;
            }
        }

        public void CancelInstall() { lock (_admission) _installing = false; }
        private readonly ConcurrentDictionary<string, byte> _busy = new ConcurrentDictionary<string, byte>();
        public event Action<Incoming> Requested;
        public event Action<Incoming, Update> Progressed;
        public event Action<Incoming, string, Exception> Finished;
        public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

        public Receiver(Identity identity, Func<string> folder, int port = Protocol.Port, IPAddress bind = null)
        {
            _identity = identity;
            _folder = folder;
            _listener = new TcpListener(bind ?? IPAddress.Any, port) { ExclusiveAddressUse = true };
        }

        public void Start()
        {
            _listener.Start(12);
            Task.Run(AcceptLoop);
        }

        private void AcceptLoop()
        {
            while (!_shutdown.IsCancellationRequested)
            {
                try
                {
                    var client = _listener.AcceptTcpClient();
                    lock (_admission)
                    {
                        if (_installing || !_slots.Wait(0)) { client.Close(); continue; }
                    }
                    Task.Run(() =>
                    {
                        try
                        {
                            using (client)
                            using (_shutdown.Token.Register(client.Close))
                                Serve(client);
                        }
                        catch (Exception ex) when (ex is IOException || ex is AuthenticationException ||
                            ex is SocketException || ex is ArgumentException || ex is ObjectDisposedException ||
                            ex is InvalidOperationException || ex is TransferException || ex is InvalidDataException ||
                            ex is System.Net.NetworkInformation.NetworkInformationException)
                        {
                            // 握手阶段断开或报文不合法，不创建传输记录。
                        }
                        finally { _slots.Release(); }
                    });
                }
                catch (ObjectDisposedException) { break; }
                catch (SocketException) { if (!_shutdown.IsCancellationRequested) Thread.Sleep(100); }
            }
        }

        private void Serve(TcpClient client)
        {
            var address = ((IPEndPoint)client.Client.RemoteEndPoint).Address;
            if (!Lan.Allows(address, Lan.Interfaces())) return;
            client.NoDelay = true;
            client.SendTimeout = client.ReceiveTimeout = 10000;
            using (var tls = new SslStream(client.GetStream(), false))
            {
                tls.AuthenticateAsServer(_identity.Certificate, false, SslProtocols.Tls12, false);
                using (var reader = new BinaryReader(tls, Protocol.Utf8, true))
                using (var writer = new BinaryWriter(tls, Protocol.Utf8, true))
                {
                    writer.Write(Protocol.Magic);
                    Protocol.WriteText(writer, Lan.DeviceName);
                    var command = reader.ReadByte();
                    if (command != (byte)Command.Offer)
                    {
                        ShareUpdate?.Invoke(command, reader, writer);
                        return;
                    }
                    var offer = new Incoming
                    {
                        Address = address.ToString(),
                        Computer = Protocol.ReadText(reader, 256),
                        FileName = Protocol.ReadText(reader, 1024),
                        Length = reader.ReadInt64(),
                        Digest = Protocol.ReadText(reader, 64),
                        Folder = _folder()
                    };
                    if (!Protocol.IsName(offer.Computer) || offer.Length < 0 || !Protocol.IsHash(offer.Digest)) return;
                    Protocol.CheckFileName(offer.FileName);
                    var key = Protocol.Hash(Protocol.Utf8.GetBytes(offer.Digest + ":" + offer.FileName));
                    offer.Partial = Path.Combine(offer.Folder, ".linchuan-" + key + ".part");
                    if (!_busy.TryAdd(key, 0))
                    {
                        writer.Write((byte)Reply.Busy);
                        return;
                    }

                    string result = null;
                    Exception error = null;
                    try
                    {
                        var partial = new FileInfo(offer.Partial);
                        if (partial.Exists && partial.Length <= offer.Length) offer.Existing = partial.Length;
                        Requested?.Invoke(offer);
                        using (var stop = CancellationTokenSource.CreateLinkedTokenSource(_shutdown.Token, offer.Stop.Token))
                        using (stop.Token.Register(client.Close))
                        {
                            var watch = Stopwatch.StartNew();
                            while (!offer.Decision.Task.Wait(250))
                            {
                                stop.Token.ThrowIfCancellationRequested();
                                if (client.Client.Poll(0, SelectMode.SelectRead) && client.Client.Available == 0)
                                    throw new EndOfStreamException();
                                if (watch.Elapsed.TotalSeconds >= 120)
                                {
                                    writer.Write((byte)Reply.Expired);
                                    throw new TransferException("请求已超时");
                                }
                            }
                            if (!offer.Decision.Task.Result)
                            {
                                writer.Write((byte)Reply.Refuse);
                                return;
                            }
                            client.ReceiveTimeout = 45000;
                            result = Receive(offer, tls, writer, stop.Token);
                            writer.Write((byte)Reply.Complete);
                        }
                    }
                    catch (Exception ex)
                    {
                        if (result == null)
                        {
                            error = offer.Stop.IsCancellationRequested ? new OperationCanceledException() : ex;
                            try { writer.Write((byte)Reply.StorageError); }
                            catch (Exception e) when (e is IOException || e is ObjectDisposedException || e is SocketException) { }
                        }
                    }
                    finally
                    {
                        _busy.TryRemove(key, out _);
                        offer.Respond(false);
                        Finished?.Invoke(offer, result, error);
                    }
                }
            }
        }

        private string Receive(Incoming offer, Stream input, BinaryWriter writer, CancellationToken token)
        {
            Directory.CreateDirectory(offer.Folder);
            if (File.Exists(offer.Partial) && (File.GetAttributes(offer.Partial) & FileAttributes.ReparsePoint) != 0)
                throw new TransferException("临时文件不能是链接。");
            var timer = Stopwatch.StartNew();
            string actual;
            using (var file = new FileStream(offer.Partial, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None,
                       Protocol.BlockSize, FileOptions.SequentialScan))
            {
                if (file.Length > offer.Length) file.SetLength(0);
                var offset = file.Length;
                var root = Path.GetPathRoot(offer.Folder);
                var drive = root == "/" ? offer.Folder : root.Length >= 2 && root[1] == ':' ? root : null;
                if (drive != null && new DriveInfo(drive).AvailableFreeSpace < offer.Length - offset)
                    throw new TransferException("剩余磁盘空间不足。");
                file.Position = offset;
                writer.Write((byte)Reply.Accept);
                writer.Write(offset);
                Progressed?.Invoke(offer, new Update(Stage.Transferring, offset, offset));
                var buffer = new byte[Protocol.BlockSize];
                while (file.Position < offer.Length)
                {
                    token.ThrowIfCancellationRequested();
                    var n = input.Read(buffer, 0, (int)Math.Min(buffer.Length, offer.Length - file.Position));
                    if (n == 0) throw new EndOfStreamException();
                    file.Write(buffer, 0, n);
                    if (timer.ElapsedMilliseconds < 160) continue;
                    Progressed?.Invoke(offer, new Update(Stage.Transferring, file.Position, offset));
                    timer.Restart();
                }
                file.Flush(true);
                file.Position = 0;
                Progressed?.Invoke(offer, new Update(Stage.Verifying, 0, offset));
                var heartbeat = Stopwatch.StartNew();
                actual = Protocol.Hash(file, token, position =>
                {
                    if (timer.ElapsedMilliseconds >= 160)
                    {
                        Progressed?.Invoke(offer, new Update(Stage.Verifying, position, offset));
                        timer.Restart();
                    }
                    if (heartbeat.Elapsed.TotalSeconds < 10) return;
                    writer.Write((byte)Reply.Working);
                    heartbeat.Restart();
                });
            }
            token.ThrowIfCancellationRequested();
            if (actual != offer.Digest)
            {
                File.Delete(offer.Partial);
                writer.Write((byte)Reply.Corrupt);
                throw new TransferException("文件校验失败，请对方重新发送。");
            }
            return Commit(offer);
        }

        private static string Commit(Incoming offer)
        {
            var extension = Path.GetExtension(offer.FileName);
            var stem = Path.GetFileNameWithoutExtension(offer.FileName);
            for (int i = 0; i < 10000; i++)
            {
                var suffix = i == 0 ? "" : $" ({i})";
                int length = Math.Min(stem.Length, 255 - extension.Length - suffix.Length);
                if (length < 0) break;
                if (length > 0 && char.IsHighSurrogate(stem[length - 1])) length--;
                var name = i == 0 ? offer.FileName : stem.Substring(0, length) + suffix + extension;
                var path = Path.Combine(offer.Folder, name);
                try
                {
                    // 同卷移动且不覆盖，避免并发接收同名文件时发生检查与写入竞态。
                    File.Move(offer.Partial, path);
                    return path;
                }
                catch (IOException) when (File.Exists(path) || Directory.Exists(path)) { }
            }
            throw new TransferException("同名文件过多，请更换接收目录。");
        }

        public void Dispose()
        {
            _shutdown.Cancel();
            _listener.Stop();
        }
    }
}
