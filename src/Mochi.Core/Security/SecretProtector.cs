using System.Security.Cryptography;
using System.Text;

namespace Mochi.Core.Security;

public static class SecretProtector
{
    public static string Protect(string plainText)
    {
        if (string.IsNullOrEmpty(plainText))
        {
            return "";
        }

        var bytes = Encoding.UTF8.GetBytes(plainText);
        var protectedBytes = ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser);
        return Convert.ToBase64String(protectedBytes);
    }

    public static string Unprotect(string protectedText)
    {
        if (string.IsNullOrEmpty(protectedText))
        {
            return "";
        }

        var bytes = Convert.FromBase64String(protectedText);
        var plainBytes = ProtectedData.Unprotect(bytes, null, DataProtectionScope.CurrentUser);
        return Encoding.UTF8.GetString(plainBytes);
    }

    public static bool TryUnprotect(string protectedText, out string plainText, out string? error)
    {
        if (string.IsNullOrEmpty(protectedText))
        {
            plainText = "";
            error = null;
            return true;
        }

        try
        {
            plainText = Unprotect(protectedText);
            error = null;
            return true;
        }
        catch (Exception exception) when (exception is FormatException or CryptographicException)
        {
            plainText = "";
            error = "密钥无法解密（可能来自其他 Windows 账户或数据已损坏），请重新填写并保存。";
            return false;
        }
    }
}
