using System.Security.Cryptography;
using System.Text;

namespace Mochi.Core.Security;

public sealed class SecretBox
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("Mochi.Desktop.SecretBox.v1");

    public string Protect(string plaintext)
    {
        if (string.IsNullOrEmpty(plaintext))
        {
            return "";
        }

        var raw = Encoding.UTF8.GetBytes(plaintext);
        var encrypted = ProtectedData.Protect(raw, Entropy, DataProtectionScope.CurrentUser);
        return Convert.ToBase64String(encrypted);
    }

    public bool TryUnprotect(string? protectedValue, out string plaintext, out string? error)
    {
        if (string.IsNullOrEmpty(protectedValue))
        {
            plaintext = "";
            error = null;
            return true;
        }

        try
        {
            var encrypted = Convert.FromBase64String(protectedValue);
            var raw = ProtectedData.Unprotect(encrypted, Entropy, DataProtectionScope.CurrentUser);
            plaintext = Encoding.UTF8.GetString(raw);
            error = null;
            return true;
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException)
        {
            plaintext = "";
            error = "密钥无法使用当前 Windows 用户凭据解密，请重新配置。";
            return false;
        }
    }

    public string Unprotect(string? protectedValue)
    {
        if (!TryUnprotect(protectedValue, out var plaintext, out var error))
        {
            throw new InvalidOperationException(error);
        }

        return plaintext;
    }
}
