using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace HaiDaoChuan.Transport
{
    public sealed class Peer
    {
        public string Name { get; set; }
        public string Address { get; set; }
        public string Fingerprint { get; set; }
        public string Description => $"{Name}   {Address}";
    }

    public enum Stage { Preparing, Connecting, Waiting, Transferring, Verifying }

    public sealed class Update
    {
        public Stage Stage { get; }
        public long Position { get; }
        public long Offset { get; }
        public string Digest { get; }

        public Update(Stage stage, long position = 0, long offset = 0, string digest = null)
        {
            Stage = stage;
            Position = position;
            Offset = offset;
            Digest = digest;
        }
    }

    public sealed class TransferException : Exception
    {
        public TransferException(string message) : base(message) { }
    }

    internal enum Command : byte { Probe = 1, Offer = 2 }
    internal enum Reply : byte { Accept = 1, Refuse, Busy, Complete, Corrupt, Working, StorageError, Expired }

    internal static class Protocol
    {
        public const int Port = 42861;
        public const int Magic = 0x31434e4c; // LNC1
        public const int BlockSize = 256 * 1024;
        public static readonly Encoding Utf8 = new UTF8Encoding(false, true);

        public static string Hex(byte[] data) => BitConverter.ToString(data).Replace("-", "");

        public static string Hash(byte[] data)
        {
            using (var sha = SHA256.Create())
                return Hex(sha.ComputeHash(data));
        }

        public static string Hash(Stream stream, CancellationToken token, Action<long> progress)
        {
            using (var sha = SHA256.Create())
            {
                var buffer = new byte[BlockSize];
                int n;
                while ((n = stream.Read(buffer, 0, buffer.Length)) > 0)
                {
                    token.ThrowIfCancellationRequested();
                    sha.TransformBlock(buffer, 0, n, null, 0);
                    progress(stream.Position);
                }
                sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
                return Hex(sha.Hash);
            }
        }

        public static bool IsHash(string text) =>
            text != null && text.Length == 64 && text.All(c => c >= '0' && c <= '9' || c >= 'A' && c <= 'F');

        public static bool IsName(string text) =>
            !string.IsNullOrWhiteSpace(text) && text.Length <= 63 &&
            text.All(c => char.IsLetterOrDigit(c) || c == '-' || c == '_' || c == '.');

        public static void CheckFileName(string name)
        {
            // 只接受单个 Windows 文件名，禁止设备名、备用数据流和可隐藏后缀的方向控制符。
            if (string.IsNullOrWhiteSpace(name) || name.Length > 255 ||
                name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                name.IndexOfAny("<>:\"/\\|?*".ToCharArray()) >= 0 ||
                name.Any(c => char.GetUnicodeCategory(c) == UnicodeCategory.Format || char.IsControl(c)) ||
                name.EndsWith(" ", StringComparison.Ordinal) || name.EndsWith(".", StringComparison.Ordinal) ||
                name.StartsWith(".linchuan-", StringComparison.OrdinalIgnoreCase) ||
                Regex.IsMatch(name.Split('.')[0].TrimEnd(), @"^(CON|PRN|AUX|NUL|CONIN\$|CONOUT\$|COM[0-9¹²³]|LPT[0-9¹²³])$",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                throw new TransferException("文件名不适用于 Windows，请重命名后再发送。");
        }

        public static void WriteText(BinaryWriter writer, string value)
        {
            var bytes = Utf8.GetBytes(value);
            writer.Write(checked((ushort)bytes.Length));
            writer.Write(bytes);
        }

        public static string ReadText(BinaryReader reader, int maxLength)
        {
            var count = reader.ReadUInt16();
            if (count > maxLength) throw new InvalidDataException();
            var bytes = reader.ReadBytes(count);
            if (bytes.Length != count) throw new EndOfStreamException();
            return Utf8.GetString(bytes);
        }
    }
}
