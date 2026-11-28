using System.Runtime.Versioning;
using System.Text;
using Microsoft.Win32;

namespace ClipGoblin.Core;

/// <summary>Where the replays come from, so the UI can tell the user.</summary>
public enum ReplayFolderSource { UserSetting, NvidiaRegistry, Default }

public sealed record ReplayFolder(string Path, ReplayFolderSource Source);

/// <summary>
/// Finds the folder NVIDIA Instant Replay / ShadowPlay saves recordings to.
/// Order: user override → NVIDIA registry (Windows) → the user's Videos folder.
/// </summary>
public static class ReplayFolderLocator
{
    internal const string NvidiaCaptureKey = @"Software\NVIDIA Corporation\Global\ShadowPlay\NVSPCAPS";
    internal const string NvidiaPathValue = "DefaultPathW";

    public static ReplayFolder Resolve(string? userOverride = null)
    {
        if (!string.IsNullOrWhiteSpace(userOverride) && Directory.Exists(userOverride))
            return new ReplayFolder(userOverride, ReplayFolderSource.UserSetting);

        if (OperatingSystem.IsWindows() && TryGetNvidiaCapturePath() is { } nvidia && Directory.Exists(nvidia))
            return new ReplayFolder(nvidia, ReplayFolderSource.NvidiaRegistry);

        return new ReplayFolder(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), ReplayFolderSource.Default);
    }

    /// <summary>Reads the capture path configured in the NVIDIA App / GeForce Experience, if any.</summary>
    [SupportedOSPlatform("windows")]
    public static string? TryGetNvidiaCapturePath()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(NvidiaCaptureKey);
            return key?.GetValue(NvidiaPathValue) switch
            {
                byte[] raw => DecodeUtf16Path(raw),
                string s => NullIfEmpty(s),   // in case NVIDIA ever switches to REG_SZ
                _ => null,
            };
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return null;
        }
    }

    /// <summary>NVIDIA stores the path as REG_BINARY: UTF-16LE, null-terminated.</summary>
    internal static string? DecodeUtf16Path(byte[] raw)
    {
        var text = Encoding.Unicode.GetString(raw);
        var nul = text.IndexOf('\0');
        return NullIfEmpty(nul >= 0 ? text[..nul] : text);
    }

    private static string? NullIfEmpty(string s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
