using System.Runtime.Versioning;
using System.Security;
using System.Text;
using Microsoft.Win32;

namespace ClipGoblin.Core;

/// <summary>Where the replay folder setting came from, so the UI can tell the user.</summary>
public enum ReplayFolderSource
{
    UserSetting,
    NvidiaRegistry,
    AmdRegistry,
    Default,
}

public sealed record ReplayFolder(string Path, ReplayFolderSource Source);

/// <summary>
/// Finds the folder Instant Replay saves recordings to (NVIDIA ShadowPlay or AMD ReLive).
/// Order: user override, then the NVIDIA and AMD registry values (Windows), then the user's Videos folder.
/// </summary>
public static class ReplayFolderLocator
{
    internal const string NvidiaCaptureKey = @"Software\NVIDIA Corporation\Global\ShadowPlay\NVSPCAPS";
    internal const string NvidiaPathValue = "DefaultPathW";
    internal const string AmdCaptureKey = @"Software\AMD\DVR";
    internal const string AmdPathValue = "CaptureFileOutput";

    public static ReplayFolder Resolve(string? userOverride = null)
    {
        if (!string.IsNullOrWhiteSpace(userOverride) && Directory.Exists(userOverride))
        {
            return new ReplayFolder(userOverride, ReplayFolderSource.UserSetting);
        }

        if (OperatingSystem.IsWindows())
        {
            string? nvidiaPath = TryGetNvidiaCapturePath();
            if (nvidiaPath is not null && Directory.Exists(nvidiaPath))
            {
                return new ReplayFolder(nvidiaPath, ReplayFolderSource.NvidiaRegistry);
            }

            string? amdPath = TryGetAmdCapturePath();
            if (amdPath is not null && Directory.Exists(amdPath))
            {
                return new ReplayFolder(amdPath, ReplayFolderSource.AmdRegistry);
            }
        }

        string videos = Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
        return new ReplayFolder(videos, ReplayFolderSource.Default);
    }

    /// <summary>Reads the capture path configured in the NVIDIA App / GeForce Experience, if any.</summary>
    [SupportedOSPlatform("windows")]
    public static string? TryGetNvidiaCapturePath()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(NvidiaCaptureKey);
            object? value = key?.GetValue(NvidiaPathValue);

            // NVIDIA stores REG_BINARY today; accept REG_SZ too in case that ever changes.
            return value switch
            {
                byte[] raw => DecodeUtf16Path(raw),
                string text => NullIfBlank(text),
                _ => null,
            };
        }
        catch (Exception e) when (e is SecurityException or UnauthorizedAccessException or IOException)
        {
            return null;
        }
    }

    /// <summary>Reads the recordings folder configured in AMD Software (Radeon ReLive), if any.</summary>
    [SupportedOSPlatform("windows")]
    public static string? TryGetAmdCapturePath()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(AmdCaptureKey);
            object? value = key?.GetValue(AmdPathValue);

            // AMD stores REG_SZ; anything else is not a path we understand.
            return value is string text ? NullIfBlank(text) : null;
        }
        catch (Exception e) when (e is SecurityException or UnauthorizedAccessException or IOException)
        {
            return null;
        }
    }

    /// <summary>Decodes NVIDIA's REG_BINARY path value: UTF-16LE text, terminated by a null character.</summary>
    internal static string? DecodeUtf16Path(byte[] raw)
    {
        string text = Encoding.Unicode.GetString(raw);
        int terminator = text.IndexOf('\0');
        if (terminator >= 0)
        {
            text = text[..terminator];
        }

        return NullIfBlank(text);
    }

    private static string? NullIfBlank(string text)
    {
        return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    }
}
