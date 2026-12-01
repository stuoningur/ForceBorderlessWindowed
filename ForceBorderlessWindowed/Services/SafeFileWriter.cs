using System.IO;

namespace ForceBorderlessWindowed.Services;

/// <summary>
/// How the app's small JSON files (settings, changed windows, window placements) are written. The content is built
/// in memory first, so nothing is emptied before it is complete.
/// </summary>
internal static class SafeFileWriter
{
    /// <summary>Replaces the file's content with <paramref name="content"/>, creating the folder if needed.</summary>
    /// <exception cref="IOException">It couldn't be written (as administrator also: a junction or link in the path).</exception>
    /// <exception cref="UnauthorizedAccessException">Access to the folder or file is denied.</exception>
    public static void Write(string path, ReadOnlySpan<byte> content)
    {
        if (Environment.IsPrivilegedProcess)
        {
            // Never File.Delete or move by path: as administrator anything by path would follow a junction. The guard
            // writes a new file next to it and renames it on the folder handle, so a crash never leaves a broken file.
            if (ElevatedWriteGuard.TryWriteAtomic(path, content))
            {
                return;
            }

            // The rename was refused (a program holds the file open without allowing it): write in place instead.
            // Trade-off: a crash during this single write leaves a broken file, which is read as empty at the next start.
            using var stream = ElevatedWriteGuard.OpenForWrite(path);
            stream.Write(content);
            stream.Flush(flushToDisk: true);
            return;
        }

        // Temp file + move: the file is always either the old or the new content, never half written.
        // CreateNew: a fresh file, never one someone else has prepared under that name.
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var tempPath = path + ".tmp";
        File.Delete(tempPath);
        try
        {
            using (var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write))
            {
                stream.Write(content);

                // On disk before the move: otherwise a power cut right after it can leave an empty file under the
                // new name (the rename is journaled, the content may not be written yet)
                stream.Flush(flushToDisk: true);
            }

            File.Move(tempPath, path, overwrite: true);
        }
        catch
        {
            // Not left behind: the next write would only delete it again. Best effort, the original error is what counts.
            try
            {
                File.Delete(tempPath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }

            throw;
        }
    }
}
