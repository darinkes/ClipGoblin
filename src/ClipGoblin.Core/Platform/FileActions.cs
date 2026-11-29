using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using ClipGoblin.Core.Resources;

namespace ClipGoblin.Core.Platform;

/// <summary>File operations that differ per OS: recycle bin, "show in file manager", renaming.</summary>
public static partial class FileActions
{
    /// <summary>True if deleted files can be restored (Recycle Bin). Otherwise deletion is permanent.</summary>
    public static bool HasRecycleBin => OperatingSystem.IsWindows();

    /// <summary>Moves files to the Recycle Bin on Windows; deletes them permanently elsewhere (for now).</summary>
    public static void Delete(IReadOnlyCollection<string> paths)
    {
        if (paths.Count == 0)
        {
            return;
        }

        if (OperatingSystem.IsWindows())
        {
            MoveToRecycleBin(paths);
            return;
        }

        foreach (string path in paths)
        {
            File.Delete(path);
        }
    }

    /// <summary>Opens the file manager with the file selected.</summary>
    public static void Reveal(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            var startInfo = new ProcessStartInfo("explorer.exe")
            {
                Arguments = $"/select,\"{path}\"",
                UseShellExecute = false,
            };
            Process.Start(startInfo);
        }
        else if (OperatingSystem.IsMacOS())
        {
            Process.Start("open", ["-R", path]);
        }
        else
        {
            string folder = Path.GetDirectoryName(path) ?? path;
            Process.Start("xdg-open", [folder]);
        }
    }

    /// <summary>Renames a file within its folder, keeping the extension.</summary>
    /// <returns>The new full path.</returns>
    /// <exception cref="ArgumentException">The name is empty or contains invalid characters.</exception>
    /// <exception cref="IOException">A file with that name already exists.</exception>
    public static string Rename(string path, string newNameWithoutExtension)
    {
        string name = newNameWithoutExtension.Trim();
        if (name.Length == 0)
        {
            throw new ArgumentException("The name must not be empty.");
        }

        bool hasInvalidCharacters = name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0;
        if (hasInvalidCharacters || name.EndsWith('.'))
        {
            throw new ArgumentException("The name contains characters that aren't allowed in file names.");
        }

        string folder = Path.GetDirectoryName(path)!;
        string target = Path.Combine(folder, name + Path.GetExtension(path));
        if (string.Equals(target, path, StringComparison.Ordinal))
        {
            return path;
        }

        File.Move(path, target, overwrite: false);
        return target;
    }

    // Windows: SHFileOperation with FOF_ALLOWUNDO sends files to the Recycle Bin.
    private const uint FoDelete = 0x3;
    private const ushort FofSilent = 0x4;
    private const ushort FofNoConfirmation = 0x10;
    private const ushort FofAllowUndo = 0x40;
    private const ushort FofNoErrorUi = 0x400;

    /// <summary>Mirrors the Win32 SHFILEOPSTRUCTW structure.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct ShFileOpStruct
    {
        public nint Hwnd;
        public uint Func;

        /// <summary>List of paths, separated and terminated by null characters, ending with two nulls.</summary>
        public nint From;
        public nint To;
        public ushort Flags;
        public int AnyOperationsAborted;
        public nint NameMappings;
        public nint ProgressTitle;
    }

    [LibraryImport("shell32.dll", EntryPoint = "SHFileOperationW")]
    private static partial int SHFileOperation(ref ShFileOpStruct operation);

    [SupportedOSPlatform("windows")]
    private static unsafe void MoveToRecycleBin(IReadOnlyCollection<string> paths)
    {
        string pathList = string.Join('\0', paths.Select(Path.GetFullPath)) + "\0\0";
        fixed (char* pathListPointer = pathList)
        {
            var operation = new ShFileOpStruct
            {
                Func = FoDelete,
                From = (nint)pathListPointer,
                Flags = FofAllowUndo | FofNoConfirmation | FofSilent | FofNoErrorUi,
            };

            int result = SHFileOperation(ref operation);
            if (result != 0)
            {
                throw new IOException(Texts.Format(CoreStrings.RecycleBinFailed, result));
            }

            if (operation.AnyOperationsAborted != 0)
            {
                throw new OperationCanceledException("Deleting was cancelled.");
            }
        }
    }
}
