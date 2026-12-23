using System;
using System.IO;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace HaiDaoChuan.Transport
{
    public sealed class Identity : IDisposable
    {
        internal X509Certificate2 Certificate { get; }
        public string Fingerprint { get; }

        public Identity(string stateDirectory)
        {
            Directory.CreateDirectory(stateDirectory);
            var path = Path.Combine(stateDirectory, "device.bin");
            if (!File.Exists(path))
            {
                using (var key = RSA.Create(2048))
                {
                    var request = new CertificateRequest("CN=LinChuan", key, HashAlgorithmName.SHA256,
                        RSASignaturePadding.Pkcs1);
                    request.CertificateExtensions.Add(new X509KeyUsageExtension(
                        X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, true));
                    using (var cert = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1),
                               DateTimeOffset.UtcNow.AddYears(10)))
                    {
                        var secret = cert.Export(X509ContentType.Pfx);
                        var data = ProtectedData.Protect(secret, null, DataProtectionScope.CurrentUser);
                        File.WriteAllBytes(path + ".new", data);
                        File.Move(path + ".new", path);
                    }
                }
            }
            // 证书仅供本程序建立加密连接，不写入系统信任库。
            var pkcs12 = ProtectedData.Unprotect(File.ReadAllBytes(path), null, DataProtectionScope.CurrentUser);
            try
            {
                Certificate = X509CertificateLoader.LoadPkcs12(pkcs12, null, X509KeyStorageFlags.UserKeySet);
            }
            finally { CryptographicOperations.ZeroMemory(pkcs12); }
            Fingerprint = Protocol.Hash(Certificate.RawData);
        }

        public void Dispose() => Certificate.Dispose();
    }
}
