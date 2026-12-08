using System.IO;
using System.Text;

using ForceBorderlessWindowed.Services;

namespace ForceBorderlessWindowed.Tests;

public sealed class SafeFileWriterTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "FBW-Tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    // The elevated way of writing (new file next to it, renamed over the target on the folder handle) also works without
    // elevation, so it can be tested here
    [Fact]
    public void TryWriteAtomic_ReplacesAnExistingFile_AndLeavesNoTempFile()
    {
        var path = Path.Combine(_folder, "settings.json");
        SafeFileWriter.Write(path, Encoding.UTF8.GetBytes("a long first version of the content"));

        var written = ElevatedWriteGuard.TryWriteAtomic(path, "short"u8);

        Assert.True(written);
        Assert.Equal("short", File.ReadAllText(path));
        Assert.Equal([path], Directory.GetFiles(_folder));
    }

    [Fact]
    public void TryWriteAtomic_CreatesFolderAndFile_WhenMissing()
    {
        var path = Path.Combine(_folder, "new", "settings.json");

        Assert.True(ElevatedWriteGuard.TryWriteAtomic(path, "{}"u8));

        Assert.Equal("{}", File.ReadAllText(path));
    }

    [Fact]
    public void TryWriteAtomic_WhenAnotherProgramHoldsTheFileWithoutShareDelete_ChangesNothing_AndLeavesNoTempFile()
    {
        var path = Path.Combine(_folder, "settings.json");
        SafeFileWriter.Write(path, "old"u8);
        using var holder = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);

        var written = ElevatedWriteGuard.TryWriteAtomic(path, "new"u8);

        Assert.False(written);
        Assert.Equal(["settings.json"], Directory.GetFiles(_folder).Select(Path.GetFileName));
        holder.Dispose();
        Assert.Equal("old", File.ReadAllText(path));
    }

    [Fact]
    public void TryWriteAtomic_WhenWritingFails_LeavesTheOldFileAndNoTempFile()
    {
        var path = Path.Combine(_folder, "settings.json");
        SafeFileWriter.Write(path, "old"u8);

        Assert.Throws<IOException>(() => ElevatedWriteGuard.TryWriteAtomic(path, "new"u8, afterOpen: () => throw new IOException("disk full")));

        Assert.Equal(["settings.json"], Directory.GetFiles(_folder).Select(Path.GetFileName));
        Assert.Equal("old", File.ReadAllText(path));
    }

    [Fact]
    public void Write_CreatesTheFolderAndTheFile()
    {
        var path = Path.Combine(_folder, "sub", "file.json");

        SafeFileWriter.Write(path, "{}"u8);

        Assert.Equal("{}", File.ReadAllText(path));
    }

    [Fact]
    public void Write_ReplacesTheContent_AndLeavesNoTempFile()
    {
        var path = Path.Combine(_folder, "file.json");
        SafeFileWriter.Write(path, Encoding.UTF8.GetBytes("a long first version of the content"));

        SafeFileWriter.Write(path, "short"u8);

        Assert.Equal("short", File.ReadAllText(path));
        Assert.False(File.Exists(path + ".tmp"));
    }

    [Fact]
    public void Write_ReplacesALeftoverTempFile()
    {
        var path = Path.Combine(_folder, "file.json");
        Directory.CreateDirectory(_folder);
        File.WriteAllText(path + ".tmp", "left over from a crash");

        SafeFileWriter.Write(path, "new"u8);

        Assert.Equal("new", File.ReadAllText(path));

        // As administrator the content is written in place: no temporary file is used, so a leftover one is not touched
        if (!Environment.IsPrivilegedProcess)
        {
            Assert.False(File.Exists(path + ".tmp"));
        }
    }

    [Fact]
    public void Write_EmptyContent_LeavesAnEmptyFile()
    {
        var path = Path.Combine(_folder, "file.json");
        SafeFileWriter.Write(path, "something"u8);

        SafeFileWriter.Write(path, ReadOnlySpan<byte>.Empty);

        Assert.Empty(File.ReadAllBytes(path));
        Assert.False(File.Exists(path + ".tmp"));
    }
}
