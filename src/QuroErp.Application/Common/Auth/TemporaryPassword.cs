using System.Security.Cryptography;
using QuroErp.Domain.Common.Auth;

namespace QuroErp.Application.Common.Auth;

/// <summary>
/// A random password for a new account that must be changed at first sign-in. It has all four character kinds and at least
/// 16 characters, or the policy minimum when that is longer (BC-BR-059), so every password policy accepts it.
/// </summary>
public static class TemporaryPassword
{
    public const int MinLength = 16;

    // No look-alike characters (0/O, 1/l/I), so the password can be read out
    private const string Upper = "ABCDEFGHJKLMNPQRSTUVWXYZ";
    private const string Lower = "abcdefghijkmnopqrstuvwxyz";
    private const string Digits = "23456789";
    private const string Symbols = "!#$%*+-=?@";

    public static string Create(AuthSetting setting)
    {
        var length = Math.Max(MinLength, setting.PasswordMinLength);
        string[] kinds = [Upper, Lower, Digits, Symbols];
        var chars = new char[length];
        for (var i = 0; i < length; i++)
        {
            // One of each kind first, then any kind
            var kind = i < kinds.Length ? kinds[i] : kinds[RandomNumberGenerator.GetInt32(kinds.Length)];
            chars[i] = kind[RandomNumberGenerator.GetInt32(kind.Length)];
        }
        RandomNumberGenerator.Shuffle(chars.AsSpan());
        return new string(chars);
    }
}
