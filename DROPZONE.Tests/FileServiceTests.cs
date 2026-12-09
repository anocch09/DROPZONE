using System.IO;
using DROPZONE.Services;

namespace DROPZONE.Tests;

public sealed class FileServiceTests : IDisposable
{
    private readonly string _tempRoot;
    private readonly FileService _fileService = new();

    public FileServiceTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), $"dropzone_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempRoot);
    }

    [Theory]
    [InlineData("../secret.txt")]
    [InlineData("..\\..\\Windows\\win.ini")]
    [InlineData("C:\\evil.txt")]
    [InlineData("/etc/passwd")]
    [InlineData("folder/../../escape.txt")]
    [InlineData("bad\0name.txt")]
    public void SanitizeRelativePath_RejectsDirectoryTraversalAndRootedPaths(string maliciousPath)
    {
        Assert.Throws<InvalidDataException>(() => _fileService.SanitizeRelativePath(maliciousPath));
    }

    [Fact]
    public void ResolveSafeDestinationPath_PreventsAccidentalOverwrites()
    {
        var destRoot = Path.Combine(_tempRoot, "recv");
        Directory.CreateDirectory(destRoot);
        var existingFile = Path.Combine(destRoot, "report.pdf");
        File.WriteAllText(existingFile, "original");

        var renamed = _fileService.ResolveSafeDestinationPath(destRoot, "report.pdf", autoRenameOnConflict: true);
        Assert.Equal(Path.Combine(destRoot, "report (1).pdf"), renamed);

        Assert.Throws<IOException>(() =>
            _fileService.ResolveSafeDestinationPath(destRoot, "report.pdf", autoRenameOnConflict: false));
    }

    [Fact]
    public void InspectAndExpandFolder_PreservesDirectoryStructureAndClassifiesTypes()
    {
        var srcFolder = Path.Combine(_tempRoot, "ProjectAssets");
        var subFolder = Path.Combine(srcFolder, "Docs");
        Directory.CreateDirectory(subFolder);

        File.WriteAllText(Path.Combine(srcFolder, "photo.png"), "pngdata");
        File.WriteAllText(Path.Combine(subFolder, "manual.pdf"), "pdfdata");

        var inspected = _fileService.InspectPaths([srcFolder]);
        Assert.Single(inspected);
        Assert.True(inspected[0].IsFolder);
        Assert.Equal("Folder", inspected[0].FileType);
        Assert.Equal(2, inspected[0].FileCount);

        var expanded = _fileService.ExpandQueuedItems(inspected);
        Assert.Equal(2, expanded.Count);
        Assert.Contains(expanded, f => f.RelativePath == Path.Combine("ProjectAssets", "photo.png") && f.FileType == "Image");
        Assert.Contains(expanded, f => f.RelativePath == Path.Combine("ProjectAssets", "Docs", "manual.pdf") && f.FileType == "PDF");
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempRoot, recursive: true); } catch { }
    }
}
