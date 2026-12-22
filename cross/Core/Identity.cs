using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace HaiDaoChuan.Transport;

public sealed class Identity : IDisposable
{
    internal X509Certificate2 Certificate { get; }
    public string Fingerprint { get; }

    public Identity(string stateDirectory)
    {
        Directory.CreateDirectory(stateDirectory);
        var path = Path.Combine(stateDirectory, "device.pfx");
        if (!File.Exists(path))
        {
            using var key = RSA.Create(2048);
            var request = new CertificateRequest("CN=LinChuan", key, HashAlgorithmName.SHA256,
                RSASignaturePadding.Pkcs1);
            request.CertificateExtensions.Add(new X509KeyUsageExtension(
                X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, true));
            using var cert = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1),
                DateTimeOffset.UtcNow.AddYears(10));
            // 只写入本用户的私有目录。先以 0600 创建，再原子发布，避免半写入或短暂暴露私钥。
            var temp = path + "." + Guid.NewGuid().ToString("N");
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
            if (!OperatingSystem.IsWindows())
                options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            try
            {
                using (var output = new FileStream(temp, options))
                    output.Write(cert.Export(X509ContentType.Pfx));
                File.Move(temp, path);
            }
            finally { File.Delete(temp); }
        }
        Certificate = X509CertificateLoader.LoadPkcs12FromFile(path, null);
        Fingerprint = Protocol.Hash(Certificate.RawData);
    }

    public void Dispose() => Certificate.Dispose();
}
