using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using HaiDaoChuan.Transport;

namespace HaiDaoChuan.Updates;

public sealed record UpdatePackage(string Platform, string Name, long Size, string Sha256)
{
    public string Label => Platform switch
    {
        "win-x64" => "Windows x64",
        "osx-arm64" => "Mac · Apple 芯片",
        "osx-x64" => "Mac · Intel",
        "linux-deb-x64" => "Linux · DEB",
        "linux-x64" => "Linux · 解压版",
        "android" => "Android",
        _ => throw new InvalidDataException()
    };

    public static string LocalPlatform()
    {
        var cpu = RuntimeInformation.ProcessArchitecture;
        if (OperatingSystem.IsAndroid()) return "android";
        if (OperatingSystem.IsMacOS() && cpu == Architecture.Arm64) return "osx-arm64";
        if (cpu != Architecture.X64) return null;
        if (OperatingSystem.IsMacOS()) return "osx-x64";
        if (OperatingSystem.IsWindows()) return "win-x64";
        if (OperatingSystem.IsLinux())
            return AppContext.BaseDirectory.TrimEnd('/') == "/usr/lib/HaiDaoChuan" ? "linux-deb-x64" : "linux-x64";
        return null;
    }
}

internal sealed record ReleaseCatalog(int Schema, string App, string Version, string Tag, string Notes,
    UpdatePackage[] Packages)
{
    // 过渡版的 Signature 只供 1.2.0 使用；新版绝不回退到旧签名。
    private sealed record Envelope(string Payload, string SignatureV2);
    public const int MaxBytes = 32768;
    public Version Number => System.Version.Parse(Version);
    public string SignedText { get; private set; }
    public string Url(UpdatePackage package) =>
        $"https://github.com/kalixlee/HaiDaoChuan/releases/download/{Tag}/{package.Name}";

    // 按原始字节验签，不对来自网络的 JSON 重排或重新编码。
    public static ReleaseCatalog Verify(string text)
    {
        if (string.IsNullOrEmpty(text) || text.Length > MaxBytes) throw new InvalidDataException();
        var envelope = JsonSerializer.Deserialize<Envelope>(text) ?? throw new InvalidDataException();
        var payload = Convert.FromBase64String(envelope.Payload ?? "");
        using var stream = typeof(ReleaseCatalog).Assembly.GetManifestResourceStream("HaiDaoChuan.ReleaseKey");
        using var key = new StreamReader(stream);
        using var rsa = RSA.Create();
        rsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String(key.ReadToEnd()), out _);
        if (!rsa.VerifyData(payload, Convert.FromBase64String(envelope.SignatureV2 ?? ""),
                HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1))
            throw new InvalidDataException("更新签名无效。");

        var release = JsonSerializer.Deserialize<ReleaseCatalog>(payload) ?? throw new InvalidDataException();
        var v = release.Version;
        if (release.Schema != 1 || release.App != "io.github.kalixlee.haidaochuan" ||
            !System.Version.TryParse(v, out var number) || number.Build < 0 || number.ToString(3) != v ||
            !Regex.IsMatch(release.Tag ?? "", $@"\Av{Regex.Escape(v)}(-preview\.[1-9][0-9]*)?\z") ||
            release.Notes is not { Length: > 0 and <= 1200 } || release.Packages is not { Length: > 0 and <= 6 })
            throw new InvalidDataException();

        var names = new Dictionary<string, string>
        {
            ["win-x64"] = $"Windows-x64-{v}.msi",
            ["osx-arm64"] = $"macOS-Apple-Silicon-arm64-{v}.app.tar.gz",
            ["osx-x64"] = $"macOS-Intel-x64-{v}.app.tar.gz",
            ["linux-deb-x64"] = $"Linux-amd64-{v}.deb",
            ["linux-x64"] = $"Linux-x64-{v}.tar.gz",
            ["android"] = $"Android-{v}.apk"
        };
        foreach (var p in release.Packages)
        {
            if (p?.Platform == null || !names.Remove(p.Platform, out var file) || p.Name != "HaiDaoChuan-" + file ||
                p.Size is <= 0 or > 536870912 || !Protocol.IsHash(p.Sha256))
                throw new InvalidDataException("更新包信息无效。");
        }
        release.SignedText = text;
        return release;
    }
}
