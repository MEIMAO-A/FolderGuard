using System;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace FolderGuard.Security;

/// <summary>
/// 激活密钥校验：代码中只保存合法密钥的 SHA-256 哈希，不保存任何明文密钥。
/// 密钥本身不进入开源仓库。
/// </summary>
internal static class LicenseManager
{
    // 合法激活密钥的 SHA-256（大写十六进制）；明文密钥不写入源码/仓库。
    private static readonly string[] ValidHashes =
    {
        "DF512A7905C46D01BE7F9ADE870B359A155D737A4E4EBA1AE1A678558CB1AB7C",
        "07C5A492311F7DCC57B8B6C3CCD0DAE23AC3C76C7AF24F2923D42ABE2D6E6CE4",
        "C081022280FA300DAE25DECBE81A04C589401549DB150AE61F76A1753B741D5C"
    };

    public static bool IsActivated(string? storedHash)
    {
        if (string.IsNullOrWhiteSpace(storedHash)) return false;
        return ValidHashes.Any(h => string.Equals(h, storedHash.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>校验输入密钥；成功返回应保存的哈希，失败返回 null。</summary>
    public static string? TryActivate(string? input)
    {
        string hash = Hash(input);
        if (hash.Length == 0) return null;
        return ValidHashes.Contains(hash, StringComparer.OrdinalIgnoreCase) ? hash : null;
    }

    private static string Hash(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return string.Empty;
        // 忽略空格/连字符/大小写，方便用户输入。
        string canonical = new string(input.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
        if (canonical.Length == 0) return string.Empty;
        byte[] bytes = SHA256.HashData(Encoding.UTF8.GetBytes(canonical));
        return Convert.ToHexString(bytes);
    }
}
