using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace ClipGoblin.Core.Platform;

/// <summary>File operations that differ per OS: recycle bin, "show in file manager", renaming.</summary>
public static partial class FileActions
{
    /// <summary>True if deleted files can be restored (Recycle Bin). Otherwise deletion is permanent.</summary>
    public static bool HasRecycleBin => OperatingSystem.IsWindows();

    /// <summary>Moves files to the Recycle Bin on Windows; deletes them permanently elsewhere (for now).</summary>
    public static void Delete(IReadOnlyCollection<string> paths)
    {
        if (paths.Count == 0) return;
        if (OperatingSystem.IsWindows()) RecycleWindows(paths);
        else foreach (var p in paths) File.Delete(p);
    }

    /// <summary>Opens the file manager with the file selected.</summary>
    public static void Reveal(string path)
    {
        if (OperatingSystem.IsWindows())
            Process.Start(new ProcessStartInfo("explorer.exe") { Arguments = $"/select,\"{path}\"", UseShellExecute = false });
        else if (OperatingSystem.IsMacOS())
            Process.Start("open", ["-R", path]);
        else
            Process.Start("xdg-open", [Path.GetDirectoryName(path) ?? path]);
    }

    /// <summary>
    /// Renames a file within its folder, keeping the extension. Returns the new full path.
    /// </summary>
    /// <exception cref="ArgumentException">The name is empty or contains invalid characters.</exception>
    /// <exception cref="IOException">A file with that name already exists.</exception>
    public static string Rename(string path, string newNameWithoutExtension)
    {
        var name = newNameWithoutExtension.Trim();
        if (name.Length == 0) throw new ArgumentException("The name must not be empty.");
        if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.EndsWith('.'))
            throw new ArgumentException("The name contains characters that aren't allowed in file names.");

        var target = Path.Combine(Path.GetDirectoryName(path)!, name + Path.GetExtension(path));
        if (string.Equals(target, path, StringComparison.Ordinal)) return path;
        File.Move(path, target, overwrite: false);
        return target;
    }

    // ---- Windows: SHFileOperation with FOF_ALLOWUNDO sends files to the Recycle Bin ----

    private const uint FO_DELETE = 0x3;
    private const ushort FOF_SILENT = 0x4, FOF_NOCONFIRMATION = 0x10, FOF_ALLOWUNDO = 0x40, FOF_NOERRORUI = 0x400;

    [StructLayout(LayoutKind.Sequential)]
    private struct ShFileOpStruct
    {
        public nint Hwnd;
        public uint Func;
        public nint From;   // double-null-terminated list of paths
        public nint To;
        public ushort Flags;
        public int AnyOperationsAborted;
        public nint NameMappings;
        public nint ProgressTitle;
    }

    [LibraryImport("shell32.dll", EntryPoint = "SHFileOperationW")]
    private static partial int SHFileOperation(ref ShFileOpStruct op);

    [SupportedOSPlatform("windows")]
    private static unsafe void RecycleWindows(IReadOnlyCollection<string> paths)
    {
        var list = string.Join('\0', paths.Select(Path.GetFullPath)) + "\0\0";
        fixed (char* from = list)
        {
            var op = new ShFileOpStruct
            {
                Func = FO_DELETE,
                From = (nint)from,
                Flags = FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT | FOF_NOERRORUI,
            };
            var rc = SHFileOperation(ref op);
            if (rc != 0) throw new IOException($"Moving to the Recycle Bin failed (code 0x{rc:X}).");
            if (op.AnyOperationsAborted != 0) throw new OperationCanceledException("Deleting was cancelled.");
        }
    }
}
