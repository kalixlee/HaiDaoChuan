using System;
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
    public static class Sender
    {
        public static Task<Peer> ProbeAsync(string address, CancellationToken token, int port = Protocol.Port) =>
            Task.Run(() => Connect(address, port, null, token, (peer, reader, writer) =>
            {
                writer.Write((byte)Command.Probe);
                return peer;
            }), token);

        public static Task SendAsync(Peer target, string path, long expectedLength, string expectedDigest,
            Action<Update> report, CancellationToken token, int port = Protocol.Port) =>
            Task.Run(() =>
            {
                var name = Path.GetFileName(path);
                Protocol.CheckFileName(name);
                if (!Protocol.IsHash(target.Fingerprint)) throw new TransferException("请重新选择设备。");

                // 校验与传输使用同一个只读句柄；重试时不允许替换原任务的内容。
                using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
                           Protocol.BlockSize, FileOptions.SequentialScan))
                {
                    if (file.Length != expectedLength) throw new TransferException("源文件已变化，请重新添加。");
                    report(new Update(Stage.Preparing));
                    var timer = Stopwatch.StartNew();
                    var hash = Protocol.Hash(file, token, position =>
                    {
                        if (timer.ElapsedMilliseconds < 160) return;
                        report(new Update(Stage.Preparing, position));
                        timer.Restart();
                    });
                    if (!string.IsNullOrEmpty(expectedDigest) && hash != expectedDigest)
                        throw new TransferException("源文件已变化，请重新添加。");
                    token.ThrowIfCancellationRequested();
                    report(new Update(Stage.Connecting, digest: hash));
                    Connect(target.Address, port, target.Fingerprint, token, (peer, reader, writer) =>
                    {
                        writer.Write((byte)Command.Offer);
                        Protocol.WriteText(writer, Environment.MachineName);
                        Protocol.WriteText(writer, name);
                        writer.Write(file.Length);
                        Protocol.WriteText(writer, hash);
                        report(new Update(Stage.Waiting));
                        Expect(reader, Reply.Accept);
                        var offset = reader.ReadInt64();
                        if (offset < 0 || offset > file.Length)
                            throw new TransferException("对方返回的续传位置无效。");
                        file.Position = offset;
                        report(new Update(Stage.Transferring, offset, offset));
                        timer.Restart();
                        var buffer = new byte[Protocol.BlockSize];
                        int n;
                        while ((n = file.Read(buffer, 0, buffer.Length)) > 0)
                        {
                            token.ThrowIfCancellationRequested();
                            writer.Write(buffer, 0, n);
                            if (timer.ElapsedMilliseconds < 160) continue;
                            report(new Update(Stage.Transferring, file.Position, offset));
                            timer.Restart();
                        }
                        report(new Update(Stage.Verifying, file.Length, offset));
                        Expect(reader, Reply.Complete);
                        return true;
                    });
                }
            }, token);

        private static void Expect(BinaryReader reader, Reply expected)
        {
            Reply reply;
            do { reply = (Reply)reader.ReadByte(); } while (reply == Reply.Working);
            if (reply == expected) return;
            switch (reply)
            {
                case Reply.Refuse: throw new TransferException("对方已拒绝");
                case Reply.Busy: throw new TransferException("对方正接收同一文件，请稍后重试。");
                case Reply.Expired: throw new TransferException("等待对方确认超时");
                case Reply.Corrupt: throw new TransferException("校验失败，请重新传输。");
                case Reply.StorageError: throw new TransferException("对方无法写入文件，请检查接收目录和可用空间。");
                default: throw new TransferException("对方的协议版本不匹配。");
            }
        }

        internal static T Connect<T>(string address, int port, string expectedFingerprint, CancellationToken token,
            Func<Peer, BinaryReader, BinaryWriter, T> exchange)
        {
            if (!IPAddress.TryParse(address, out var ip) || ip.ToString() != address ||
                !Lan.Allows(ip, Lan.Interfaces())) throw new TransferException("请输入有效的局域网 IPv4 地址。");

            using (var client = new TcpClient(AddressFamily.InterNetwork) { NoDelay = true })
            using (token.Register(client.Close))
            {
                token.ThrowIfCancellationRequested();
                var connect = client.ConnectAsync(ip, port);
                if (Task.WhenAny(connect, Task.Delay(5000, token)).GetAwaiter().GetResult() != connect)
                {
                    token.ThrowIfCancellationRequested();
                    throw new TransferException("连接超时，请确认对方已打开海盗传。");
                }
                connect.GetAwaiter().GetResult();
                client.SendTimeout = client.ReceiveTimeout = 10000;
                string fingerprint = null;
                // 手动探测只取设备信息，实际发送前必须匹配选择设备时记录的证书。
                using (var tls = new SslStream(client.GetStream(), false, (sender, cert, chain, errors) =>
                {
                    if (cert == null) return false;
                    fingerprint = Protocol.Hash(cert.GetRawCertData());
                    return expectedFingerprint == null || fingerprint == expectedFingerprint;
                }))
                {
                    try { tls.AuthenticateAsClient("LinChuan", null, SslProtocols.Tls12, false); }
                    catch (AuthenticationException) when (fingerprint != null && fingerprint != expectedFingerprint)
                    {
                        throw new TransferException("目标设备身份已变化，请核对后重新选择。");
                    }
                    using (var reader = new BinaryReader(tls, Protocol.Utf8, true))
                    using (var writer = new BinaryWriter(tls, Protocol.Utf8, true))
                    {
                        if (reader.ReadInt32() != Protocol.Magic) throw new TransferException("对方未运行兼容版本的海盗传。");
                        var name = Protocol.ReadText(reader, 256);
                        if (!Protocol.IsName(name)) throw new TransferException("对方计算机名无效。");
                        client.ReceiveTimeout = 165000;
                        client.SendTimeout = 45000;
                        return exchange(new Peer { Address = address, Name = name, Fingerprint = fingerprint },
                            reader, writer);
                    }
                }
            }
        }
    }
}
