using System.Security.Cryptography;
using System.Text;

namespace ClipGoblin.Core.YouTube;

/// <summary>
/// Proof Key for Code Exchange (RFC 7636): the sign-in sends a hash of a random secret and later
/// proves it knows the secret, so an intercepted authorization code is useless on its own.
/// </summary>
public sealed record Pkce(string Verifier, string Challenge)
{
    /// <summary>32 random bytes give a 43-character verifier, the minimum length RFC 7636 allows.</summary>
    private const int VerifierBytes = 32;

    public const string Method = "S256";

    public static Pkce Create()
    {
        string verifier = Base64Url(RandomNumberGenerator.GetBytes(VerifierBytes));
        return new Pkce(verifier, ChallengeFor(verifier));
    }

    public static string ChallengeFor(string verifier)
    {
        return Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
    }

    /// <summary>A random value that ties the browser's answer to this sign-in attempt.</summary>
    public static string CreateState()
    {
        return Base64Url(RandomNumberGenerator.GetBytes(16));
    }

    private static string Base64Url(byte[] bytes)
    {
        return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }
}
