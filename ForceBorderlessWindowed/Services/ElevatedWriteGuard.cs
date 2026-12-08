using System.IO;
using System.Runtime.InteropServices;

using Microsoft.Win32.SafeHandles;

using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Storage.FileSystem;

namespace ForceBorderlessWindowed.Services;

/// <summary>
/// Guards writes into the user's own folders (AppData) while the app runs as administrator.
/// Any program running as the user, even without admin rights, can replace a folder there with a junction
/// to e.g. C:\Windows\System32. An admin process writing "into AppData" would then really create or overwrite
/// files in that protected folder. Without admin rights we can't write anywhere the user couldn't anyway,
/// so the checks only apply when elevated.
///
/// As administrator, folders and files are created one name at a time, each relative to the open handle of the
/// folder above it, and Windows is told to follow no junction or link at all (OBJ_DONT_REPARSE). A folder that is
/// swapped while this runs doesn't matter: the handles stay on the real folders, and a link is refused before
/// anything is created behind it. Checking a path first and using it afterwards could be raced; this can't.
/// </summary>
internal static partial class ElevatedWriteGuard
{
    /// <summary>
    /// True if writing into <paramref name="folder"/> will work: the app isn't elevated, or neither the folder
    /// nor any folder above it is a junction or symbolic link (folders that don't exist yet are fine).
    /// Only a quick check for a clear message up front; <see cref="OpenForWrite"/> and <see cref="CreateFolder"/>
    /// enforce the rule themselves.
    /// </summary>
    public static bool IsSafeFolder(string folder)
    {
        if (!Environment.IsPrivilegedProcess)
        {
            return true;
        }

        for (var directory = new DirectoryInfo(Path.GetFullPath(folder)); directory is not null; directory = directory.Parent)
        {
            // Attributes of the link itself, not its target, so a dangling junction is caught too.
            // -1 = doesn't exist.
            var attributes = directory.Attributes;
            if ((int)attributes != -1 && attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Creates <paramref name="folder"/> and any missing folder above it. As administrator: through no junction or link.</summary>
    /// <exception cref="IOException">A junction or link on the way (as administrator), or it can't be created.</exception>
    public static void CreateFolder(string folder)
    {
        if (Environment.IsPrivilegedProcess)
        {
            OpenFolderNoLinks(Path.GetFullPath(folder)).Dispose();
        }
        else
        {
            Directory.CreateDirectory(folder);
        }
    }

    /// <summary>
    /// Opens <paramref name="path"/> for writing; the file and its folders are created if missing. As administrator,
    /// no junction or link is followed anywhere on the way (see the class summary), and a hard link is refused.
    /// The file is opened without truncating, so a refused file is left unchanged.
    /// </summary>
    /// <param name="append">Keep the content and write at the end (logs) instead of replacing it.</param>
    /// <exception cref="IOException">Not safe, or can't be opened.</exception>
    public static FileStream OpenForWrite(string path, bool append = false)
    {
        var fullPath = Path.GetFullPath(path);
        var folder = Path.GetDirectoryName(fullPath) ?? throw new IOException($"Not written: {fullPath} has no folder.");

        FileStream stream;
        if (Environment.IsPrivilegedProcess)
        {
            using var folderHandle = OpenFolderNoLinks(folder);
            var handle = NtOpen(folderHandle, Path.GetFileName(fullPath), fullPath,
                FileGenericWrite | FileReadAttributes, FileShareRead, FileOpenIf, FileNonDirectoryFile, followLinks: false);
            try
            {
                stream = new FileStream(handle, FileAccess.Write);
            }
            catch
            {
                handle.Dispose();   // the stream never took ownership
                throw;
            }
        }
        else
        {
            Directory.CreateDirectory(folder);
            stream = new FileStream(fullPath, FileMode.OpenOrCreate, FileAccess.Write, FileShare.Read);
        }

        try
        {
            if (Environment.IsPrivilegedProcess)
            {
                // Can't happen after the open above; checked anyway, it's cheap and catches a mistake in it
                VerifyHandle(stream.SafeFileHandle, fullPath);
            }

            if (append)
            {
                stream.Seek(0, SeekOrigin.End);
            }
            else
            {
                stream.SetLength(0);
            }

            return stream;
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Replaces the content of <paramref name="path"/> so that the file is always either the old or the complete new one:
    /// written to a new file in the same folder (a name nobody can have prepared, created only if it doesn't exist yet),
    /// then renamed over the target on the verified folder handle. Nothing is followed by path anywhere, and a link or
    /// hard link at the target is replaced, never written through.
    /// </summary>
    /// <returns>
    /// False if the rename was refused (e.g. a program holds the file open without allowing a rename): nothing has
    /// changed then, and the caller can write in place instead. The temporary file is gone in every case.
    /// </returns>
    /// <exception cref="IOException">Not safe (a junction or link on the way), or the new file can't be written.</exception>
    public static bool TryWriteAtomic(string path, ReadOnlySpan<byte> content) => TryWriteAtomic(path, content, afterOpen: null);

    /// <param name="afterOpen">For tests: runs once the temporary file is open, to make the write fail.</param>
    internal static bool TryWriteAtomic(string path, ReadOnlySpan<byte> content, Action? afterOpen)
    {
        var fullPath = Path.GetFullPath(path);
        var folder = Path.GetDirectoryName(fullPath) ?? throw new IOException($"Not written: {fullPath} has no folder.");
        var name = Path.GetFileName(fullPath);
        var tempName = $"{name}.{Guid.NewGuid():N}.tmp";
        var tempPath = Path.Join(folder, tempName);

        using var folderHandle = OpenFolderNoLinks(folder);
        var handle = NtOpen(folderHandle, tempName, tempPath, FileGenericWrite | FileReadAttributes | DeleteAccess,
            0 /* nobody else opens it */, FileCreate, FileNonDirectoryFile, followLinks: false);
        FileStream stream;
        try
        {
            stream = new FileStream(handle, FileAccess.Write);
        }
        catch
        {
            DeleteByHandle(handle);
            handle.Dispose();
            throw;
        }

        // The mark for deletion has to be set while the stream still holds the handle: disposing the stream closes it
        using (stream)
        {
            try
            {
                afterOpen?.Invoke();
                stream.Write(content);
                stream.Flush(flushToDisk: true);
                var renamed = RenameOver(handle, folderHandle, name);
                if (!renamed)
                {
                    DeleteByHandle(handle);
                }

                return renamed;
            }
            catch
            {
                DeleteByHandle(handle);
                throw;
            }
        }
    }

    private const uint DeleteAccess = 0x00010000;
    private const uint FileCreate = 2;   // create; fails if the name exists
    private const int FileDispositionInformationClass = 13;
    private const int FileRenameInformationExClass = 65;
    private const uint FileRenameReplaceIfExists = 0x1;
    private const uint FileRenamePosixSemantics = 0x2;   // the old file goes away even while others have it open

    /// <summary>Renames the open file to <paramref name="newName"/> in <paramref name="folder"/>, replacing a file of that name.</summary>
    private static unsafe bool RenameOver(SafeFileHandle file, SafeFileHandle folder, string newName)
    {
        // FILE_RENAME_INFORMATION_EX: ULONG Flags; HANDLE RootDirectory; ULONG FileNameLength; WCHAR FileName[]
        var rootOffset = nint.Size;
        var lengthOffset = rootOffset + nint.Size;
        var nameOffset = lengthOffset + sizeof(uint);
        var nameBytes = newName.Length * sizeof(char);
        var buffer = new byte[nameOffset + nameBytes];

        var fileRef = false;
        var folderRef = false;
        try
        {
            file.DangerousAddRef(ref fileRef);
            folder.DangerousAddRef(ref folderRef);
            fixed (byte* info = buffer)
            {
                *(uint*)info = FileRenameReplaceIfExists | FileRenamePosixSemantics;
                *(nint*)(info + rootOffset) = folder.DangerousGetHandle();
                *(uint*)(info + lengthOffset) = (uint)nameBytes;
                System.Text.Encoding.Unicode.GetBytes(newName, new Span<byte>(info + nameOffset, nameBytes));

                IoStatusBlock status;
                return NtSetInformationFile(file, &status, info, (uint)buffer.Length, FileRenameInformationExClass) >= 0;
            }
        }
        finally
        {
            if (fileRef)
            {
                file.DangerousRelease();
            }

            if (folderRef)
            {
                folder.DangerousRelease();
            }
        }
    }

    /// <summary>Marks the file to be deleted when its last handle closes. Best effort: a leftover temporary file is harmless.</summary>
    private static unsafe void DeleteByHandle(SafeFileHandle file)
    {
        try
        {
            if (file.IsClosed)
            {
                return;
            }

            byte deleteFile = 1;
            IoStatusBlock status;
            NtSetInformationFile(file, &status, &deleteFile, sizeof(byte), FileDispositionInformationClass);
        }
        catch (ObjectDisposedException)
        {
            // Already closed with the stream: nothing left to mark
        }
    }

    /// <summary>
    /// Opens an existing file for reading. As administrator, no junction or link is followed anywhere on the way and a
    /// hard link is refused, before anything is read: a plain open would follow a link in a user-writable folder first
    /// (to a network share or a device) and only a check afterwards would notice. Nothing is created.
    /// </summary>
    /// <exception cref="FileNotFoundException">The file doesn't exist.</exception>
    /// <exception cref="DirectoryNotFoundException">A folder on the way doesn't exist.</exception>
    /// <exception cref="IOException">Not safe (as administrator), or can't be opened.</exception>
    public static FileStream OpenForRead(string path)
    {
        var fullPath = Path.GetFullPath(path);
        if (!Environment.IsPrivilegedProcess)
        {
            return new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        }

        var folder = Path.GetDirectoryName(fullPath) ?? throw new IOException($"Not read: {fullPath} has no folder.");
        using var folderHandle = OpenFolderNoLinks(folder, create: false);
        var handle = NtOpen(folderHandle, Path.GetFileName(fullPath), fullPath,
            FileGenericRead, FileShareRead, FileOpen, FileNonDirectoryFile, followLinks: false);

        FileStream stream;
        try
        {
            stream = new FileStream(handle, FileAccess.Read);
        }
        catch
        {
            handle.Dispose();
            throw;
        }

        try
        {
            VerifyHandle(stream.SafeFileHandle, fullPath);
            return stream;
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Checks that an opened file really is <paramref name="expectedPath"/>: Windows says where the handle points,
    /// after all junctions and links were followed. And that it isn't a hard link: a hard link has no link to follow,
    /// it is another file (maybe a protected one) under a second name.
    /// </summary>
    /// <exception cref="IOException">It's somewhere else, a hard link, or can't be checked.</exception>
    public static void VerifyHandle(SafeFileHandle handle, string expectedPath)
    {
        var finalPath = GetFinalPath(handle)
            ?? throw new IOException($"Not used: could not check where {expectedPath} really is.");

        if (!string.Equals(finalPath, expectedPath, StringComparison.OrdinalIgnoreCase))
        {
            throw new IOException(
                $"Not used: {expectedPath} leads to {finalPath} (junction or link), which isn't safe while running as administrator.");
        }

        if (!PInvoke.GetFileInformationByHandle(handle, out var info) || info.nNumberOfLinks != 1)
        {
            throw new IOException(
                $"Not used: {expectedPath} is a hard link to another file, which isn't safe while running as administrator.");
        }
    }

    /// <summary>Where the handle really points (after all links), as a normal path; null if Windows can't say.</summary>
    public static unsafe string? GetFinalPath(SafeFileHandle handle)
    {
        var addedRef = false;
        try
        {
            // The raw handle, kept alive by the reference count while it's used
            handle.DangerousAddRef(ref addedRef);

            // 1024 characters are plenty for AppData and the app's folder; a longer path (a deep redirected profile) gets
            // the size Windows asks for, up to the 32767 characters a path can have
            var buffer = new char[1024];
            for (var attempt = 0; attempt < 2; attempt++)
            {
                uint length;
                fixed (char* chars = buffer)
                {
                    length = PInvoke.GetFinalPathNameByHandle(new HANDLE(handle.DangerousGetHandle()), chars, (uint)buffer.Length,
                        GETFINALPATHNAMEBYHANDLE_FLAGS.FILE_NAME_NORMALIZED | GETFINALPATHNAMEBYHANDLE_FLAGS.VOLUME_NAME_DOS);
                }

                // 0 = failed; not smaller than the buffer = it was too small and length is the size needed (with the end)
                if (length == 0 || length > MaxPathChars)
                {
                    return null;
                }

                if (length < buffer.Length)
                {
                    return StripLongPathPrefix(new string(buffer, 0, (int)length));
                }

                buffer = new char[length + 1];
            }

            return null;
        }
        finally
        {
            if (addedRef)
            {
                handle.DangerousRelease();
            }
        }
    }

    private const int MaxPathChars = 32768;

    /// <summary>
    /// Opens an existing folder by its full path, following links like any normal open (for the app's own folder,
    /// whose real location is then checked with <see cref="GetFinalPath"/>).
    /// </summary>
    public static SafeFileHandle OpenFolder(string fullPath) =>
        NtOpen(null, ToNtPath(fullPath), fullPath, FileTraverse | FileListDirectory, FileShareAll, FileOpen, FileDirectoryFile, followLinks: true);

    /// <summary>"\\?\C:\x" → "C:\x", "\\?\UNC\server\share" → "\\server\share" (redirected AppData).</summary>
    private static string StripLongPathPrefix(string path) =>
        path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase) ? @"\\" + path[8..]
        : path.StartsWith(@"\\?\", StringComparison.Ordinal) ? path[4..]
        : path;

    /// <summary>
    /// Opens <paramref name="folder"/> (a full path), creating missing folders: the drive or share root normally,
    /// then each folder below it relative to the one above, never through a junction or link.
    /// </summary>
    private static SafeFileHandle OpenFolderNoLinks(string folder, bool create = true)
    {
        var root = Path.GetPathRoot(folder);
        if (string.IsNullOrEmpty(root) || !Path.IsPathFullyQualified(folder))
        {
            throw new IOException($"Not written: {folder} is not a full path.");
        }

        // The root can't be a junction; opening it follows the drive letter (a link Windows itself manages)
        var current = OpenFolder(root);
        try
        {
            var path = root;
            foreach (var name in folder[root.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
            {
                path = Path.Join(path, name);
                var next = NtOpen(current, name, path, FileTraverse | FileListDirectory, FileShareAll, create ? FileOpenIf : FileOpen, FileDirectoryFile, followLinks: false);
                current.Dispose();
                current = next;
            }

            return current;
        }
        catch
        {
            current.Dispose();
            throw;
        }
    }

    /// <summary>"C:\x" → "\??\C:\x", "\\server\share\x" → "\??\UNC\server\share\x": the names NtCreateFile understands.</summary>
    private static string ToNtPath(string fullPath) =>
        fullPath.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase) ? @"\??\UNC\" + fullPath[8..]
        : fullPath.StartsWith(@"\\?\", StringComparison.Ordinal) ? @"\??\" + fullPath[4..]
        : fullPath.StartsWith(@"\\", StringComparison.Ordinal) ? @"\??\UNC\" + fullPath[2..]
        : @"\??\" + fullPath;

    // ---------- NtCreateFile: the only file API that can open a name relative to a folder handle ----------

    private const uint FileListDirectory = 0x0001;
    private const uint FileTraverse = 0x0020;
    private const uint FileReadAttributes = 0x0080;
    private const uint FileGenericWrite = 0x00120116;   // FILE_GENERIC_WRITE, includes SYNCHRONIZE
    private const uint FileGenericRead = 0x00120089;    // FILE_GENERIC_READ, includes SYNCHRONIZE
    private const uint Synchronize = 0x00100000;

    private const uint FileShareRead = 0x1;
    private const uint FileShareAll = 0x7;   // read, write, delete: folders stay usable for everyone else

    private const uint FileOpen = 1;
    private const uint FileOpenIf = 3;   // open, or create if missing

    private const uint FileDirectoryFile = 0x0001;
    private const uint FileNonDirectoryFile = 0x0040;
    private const uint FileSynchronousIoNonalert = 0x0020;

    private const uint ObjCaseInsensitive = 0x0040;
    private const uint ObjDontReparse = 0x1000;   // fail instead of following a junction, link or mount point

    private const int StatusReparsePointEncountered = unchecked((int)0xC000050B);
    private const int StatusObjectNameNotFound = unchecked((int)0xC0000034);
    private const int StatusObjectPathNotFound = unchecked((int)0xC000003A);

    /// <param name="root">The folder <paramref name="name"/> is in; null if <paramref name="name"/> is a full NT path.</param>
    /// <param name="displayPath">The normal path, for error messages.</param>
    private static unsafe SafeFileHandle NtOpen(
        SafeFileHandle? root, string name, string displayPath,
        uint access, uint share, uint disposition, uint options, bool followLinks)
    {
        var addedRef = false;
        try
        {
            root?.DangerousAddRef(ref addedRef);
            fixed (char* chars = name)
            {
                var objectName = new UnicodeString
                {
                    Length = checked((ushort)(name.Length * sizeof(char))),
                    MaximumLength = checked((ushort)(name.Length * sizeof(char))),
                    Buffer = chars,
                };
                var attributes = new ObjectAttributes
                {
                    Length = (uint)sizeof(ObjectAttributes),
                    RootDirectory = root?.DangerousGetHandle() ?? 0,
                    ObjectName = &objectName,
                    Attributes = ObjCaseInsensitive | (followLinks ? 0 : ObjDontReparse),
                };

                IoStatusBlock status;
                var result = NtCreateFile(out var handle, access | Synchronize, &attributes, &status, null,
                    0x80 /* FILE_ATTRIBUTE_NORMAL */, share, disposition, options | FileSynchronousIoNonalert, null, 0);

                if (result >= 0)
                {
                    return handle;
                }

                handle.Dispose();

                // The same exceptions a normal open throws: callers treat "missing" (fresh install) differently from "broken"
                throw result switch
                {
                    StatusReparsePointEncountered => new IOException($"Not used: {displayPath} is a junction or link, which isn't safe while running as administrator."),
                    StatusObjectNameNotFound => new FileNotFoundException($"{displayPath} doesn't exist.", displayPath),
                    StatusObjectPathNotFound => new DirectoryNotFoundException($"A folder of {displayPath} doesn't exist."),
                    _ => new IOException($"{displayPath} can't be opened (Win32 error {RtlNtStatusToDosError(result)}, NTSTATUS 0x{result:X8})."),
                };
            }
        }
        finally
        {
            if (addedRef)
            {
                root!.DangerousRelease();
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct UnicodeString
    {
        public ushort Length;
        public ushort MaximumLength;
        public char* Buffer;
    }

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct ObjectAttributes
    {
        public uint Length;
        public nint RootDirectory;
        public UnicodeString* ObjectName;
        public uint Attributes;
        public void* SecurityDescriptor;
        public void* SecurityQualityOfService;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IoStatusBlock
    {
        public nint Status;
        public nuint Information;
    }

    [LibraryImport("ntdll.dll")]
    private static unsafe partial int NtCreateFile(
        out SafeFileHandle fileHandle, uint desiredAccess, ObjectAttributes* objectAttributes, IoStatusBlock* ioStatusBlock,
        long* allocationSize, uint fileAttributes, uint shareAccess, uint createDisposition, uint createOptions,
        void* eaBuffer, uint eaLength);

    [LibraryImport("ntdll.dll")]
    private static unsafe partial int NtSetInformationFile(
        SafeFileHandle fileHandle, IoStatusBlock* ioStatusBlock, void* fileInformation, uint length, int fileInformationClass);

    [LibraryImport("ntdll.dll")]
    private static partial uint RtlNtStatusToDosError(int status);
}
