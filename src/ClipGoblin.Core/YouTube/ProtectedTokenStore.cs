using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text.Json;

namespace ClipGoblin.Core.YouTube;

/// <summary>Keeps the YouTube tokens between app starts.</summary>
public interface ITokenStore
{
    OAuthTokens? Load();

    void Save(OAuthTokens tokens);

    void Delete();
}

/// <summary>
/// Stores the tokens in a file encrypted with Windows DPAPI for the current user, so another user
/// account or a copied file cannot use the refresh token.
/// </summary>
public sealed partial class ProtectedTokenStore(string path) : ITokenStore
{
    private const int CryptProtectUiForbidden = 0x1;

    public OAuthTokens? Load()
    {
        if (!OperatingSystem.IsWindows() || !File.Exists(path))
        {
            return null;
        }

        try
        {
            byte[] json = Unprotect(File.ReadAllBytes(path));
            return JsonSerializer.Deserialize(json, YouTubeJsonContext.Default.OAuthTokens);
        }
        catch (Exception exception) when (exception is IOException or JsonException or CryptographicFailureException)
        {
            // An unreadable token file only means signing in again.
            return null;
        }
    }

    public void Save(OAuthTokens tokens)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("Storing YouTube tokens is only supported on Windows.");
        }

        byte[] json = JsonSerializer.SerializeToUtf8Bytes(tokens, YouTubeJsonContext.Default.OAuthTokens);
        string temporaryPath = path + ".tmp";
        File.WriteAllBytes(temporaryPath, Protect(json));
        File.Move(temporaryPath, path, overwrite: true);
    }

    public void Delete()
    {
        File.Delete(path);
    }

    [SupportedOSPlatform("windows")]
    private static unsafe byte[] Protect(byte[] data)
    {
        fixed (byte* input = data)
        {
            var inputBlob = new DataBlob(data.Length, (nint)input);
            if (!CryptProtectData(inputBlob, 0, 0, 0, 0, CryptProtectUiForbidden, out DataBlob output))
            {
                throw new CryptographicFailureException($"Encrypting the YouTube tokens failed (error {Marshal.GetLastPInvokeError()}).");
            }

            return TakeBlob(output);
        }
    }

    [SupportedOSPlatform("windows")]
    private static unsafe byte[] Unprotect(byte[] data)
    {
        fixed (byte* input = data)
        {
            var inputBlob = new DataBlob(data.Length, (nint)input);
            if (!CryptUnprotectData(inputBlob, 0, 0, 0, 0, CryptProtectUiForbidden, out DataBlob output))
            {
                throw new CryptographicFailureException($"Decrypting the YouTube tokens failed (error {Marshal.GetLastPInvokeError()}).");
            }

            return TakeBlob(output);
        }
    }

    /// <summary>Copies a buffer DPAPI allocated and frees it.</summary>
    [SupportedOSPlatform("windows")]
    private static byte[] TakeBlob(DataBlob blob)
    {
        try
        {
            byte[] bytes = new byte[blob.Size];
            Marshal.Copy(blob.Data, bytes, 0, blob.Size);
            return bytes;
        }
        finally
        {
            LocalFree(blob.Data);
        }
    }

    /// <summary>Mirrors the Win32 DATA_BLOB structure.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private readonly struct DataBlob(int size, nint data)
    {
        public readonly int Size = size;
        public readonly nint Data = data;
    }

    [LibraryImport("crypt32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    [SupportedOSPlatform("windows")]
    private static partial bool CryptProtectData(
        in DataBlob dataIn, nint description, nint optionalEntropy, nint reserved, nint prompt, int flags, out DataBlob dataOut);

    [LibraryImport("crypt32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    [SupportedOSPlatform("windows")]
    private static partial bool CryptUnprotectData(
        in DataBlob dataIn, nint description, nint optionalEntropy, nint reserved, nint prompt, int flags, out DataBlob dataOut);

    [LibraryImport("kernel32.dll")]
    [SupportedOSPlatform("windows")]
    private static partial nint LocalFree(nint memory);

    private sealed class CryptographicFailureException(string message) : Exception(message);
}
