using Clipora.Core.Models;

namespace Clipora.FFmpeg.Tests;

public sealed class OutputFileServiceTests : IDisposable
{
    private readonly string _temporaryDirectory = Path.Combine(
        Path.GetTempPath(),
        "Clipora.Tests",
        Guid.NewGuid().ToString("N"));

    private readonly OutputFileService _service = new();

    [Theory]
    [InlineData("ролик.mp4", EncodeMode.TrimAndCompress, "ролик_фрагмент.tmp.mp4", "ролик_фрагмент.mp4")]
    [InlineData("ролик.avi", EncodeMode.Compress, "ролик_фрагмент.tmp.mp4", "ролик_фрагмент.mp4")]
    [InlineData("ролик.avi", EncodeMode.Copy, "ролик_фрагмент.tmp.avi", "ролик_фрагмент.avi")]
    public void CreatePlan_UsesSuffixAndTemporaryName(
        string sourceName,
        EncodeMode mode,
        string expectedTemporaryName,
        string expectedFinalName)
    {
        string sourcePath = CreateFile(sourceName, "source");

        OutputFilePlan plan = _service.CreatePlan(sourcePath, mode, "_фрагмент");

        Assert.Equal(sourcePath, plan.SourcePath);
        Assert.Equal(Path.Combine(_temporaryDirectory, expectedTemporaryName), plan.TemporaryPath);
        Assert.Equal(Path.Combine(_temporaryDirectory, expectedFinalName), plan.FinalPath);
        Assert.False(string.Equals(
            sourcePath,
            plan.TemporaryPath,
            StringComparison.OrdinalIgnoreCase));
        Assert.False(string.Equals(
            sourcePath,
            plan.FinalPath,
            StringComparison.OrdinalIgnoreCase));
    }

    // Копия без сжатия готовится, пока сжатый файл ещё лежит рядом, но имя результата должно остаться тем же.
    [Fact]
    public async Task CreateAlternativePlan_KeepsFinalNameWhileFirstVersionExists()
    {
        string sourcePath = CreateFile("ролик.mp4", "source");
        OutputFilePlan encoded = _service.CreatePlan(sourcePath, EncodeMode.Compress, "_фрагмент");
        File.WriteAllText(encoded.TemporaryPath, "encoded");

        OutputFilePlan original = _service.CreateAlternativePlan(encoded, EncodeMode.Copy, "_фрагмент");
        File.WriteAllText(original.TemporaryPath, "original");
        await _service.FinalizeAsync(original, CancellationToken.None);

        Assert.Equal(encoded.FinalPath, original.FinalPath);
        Assert.NotEqual(encoded.TemporaryPath, original.TemporaryPath);
        Assert.Equal("original", File.ReadAllText(original.FinalPath));
    }

    [Fact]
    public void CreateAlternativePlan_UsesSourceContainer()
    {
        string sourcePath = CreateFile("ролик.avi", "source");
        OutputFilePlan encoded = _service.CreatePlan(sourcePath, EncodeMode.Compress, "_фрагмент");

        OutputFilePlan original = _service.CreateAlternativePlan(encoded, EncodeMode.Copy, "_фрагмент");

        Assert.Equal(Path.Combine(_temporaryDirectory, "ролик_фрагмент.avi"), original.FinalPath);
    }

    [Fact]
    public void CreatePlan_ResolvesFinalAndTemporaryCollisions()
    {
        string sourcePath = CreateFile("video.mp4", "source");
        CreateFile("video_compressed.mp4", "existing final");
        CreateFile("video_compressed_2.tmp.mp4", "existing temporary");

        OutputFilePlan plan = _service.CreatePlan(sourcePath, EncodeMode.Compress, "_compressed");

        Assert.Equal(Path.Combine(_temporaryDirectory, "video_compressed_3.tmp.mp4"), plan.TemporaryPath);
        Assert.Equal(Path.Combine(_temporaryDirectory, "video_compressed_3.mp4"), plan.FinalPath);
    }

    [Fact]
    public void CreatePlan_ResolvesDirectoryCollisions()
    {
        string sourcePath = CreateFile("video.mp4", "source");
        Directory.CreateDirectory(Path.Combine(_temporaryDirectory, "video_compressed.mp4"));
        Directory.CreateDirectory(Path.Combine(_temporaryDirectory, "video_compressed_2.tmp.mp4"));

        OutputFilePlan plan = _service.CreatePlan(sourcePath, EncodeMode.Compress, "_compressed");

        Assert.Equal(Path.Combine(_temporaryDirectory, "video_compressed_3.tmp.mp4"), plan.TemporaryPath);
        Assert.Equal(Path.Combine(_temporaryDirectory, "video_compressed_3.mp4"), plan.FinalPath);
    }

    [Fact]
    public void CreatePlan_SupportsCustomDirectoryWithUnicodeAndSpaces()
    {
        string sourcePath = CreateFile("video.mkv", "source");
        string outputDirectory = Path.Combine(_temporaryDirectory, "Готовые видео");

        OutputFilePlan plan = _service.CreatePlan(
            sourcePath,
            EncodeMode.Compress,
            "_compressed",
            outputDirectory);

        Assert.True(Directory.Exists(outputDirectory));
        Assert.Equal(Path.Combine(outputDirectory, "video_compressed.tmp.mkv"), plan.TemporaryPath);
        Assert.Equal(Path.Combine(outputDirectory, "video_compressed.mkv"), plan.FinalPath);
    }

    [Fact]
    public async Task FinalizeAsync_MovesTemporaryFileWithoutChangingSource()
    {
        string sourcePath = CreateFile("video.mov", "immutable source");
        OutputFilePlan plan = _service.CreatePlan(sourcePath, EncodeMode.Compress, "_compressed");
        File.WriteAllText(plan.TemporaryPath, "encoded output");

        await _service.FinalizeAsync(plan, CancellationToken.None);

        Assert.False(File.Exists(plan.TemporaryPath));
        Assert.Equal("encoded output", File.ReadAllText(plan.FinalPath));
        Assert.Equal("immutable source", File.ReadAllText(sourcePath));
    }

    [Fact]
    public async Task FinalizeAsync_DoesNotOverwriteExistingFinalFile()
    {
        string sourcePath = CreateFile("video.mp4", "source");
        OutputFilePlan plan = _service.CreatePlan(sourcePath, EncodeMode.Compress, "_compressed");
        File.WriteAllText(plan.TemporaryPath, "new output");
        File.WriteAllText(plan.FinalPath, "existing output");

        await Assert.ThrowsAsync<IOException>(
            () => _service.FinalizeAsync(plan, CancellationToken.None));

        Assert.Equal("new output", File.ReadAllText(plan.TemporaryPath));
        Assert.Equal("existing output", File.ReadAllText(plan.FinalPath));
        Assert.Equal("source", File.ReadAllText(sourcePath));
    }

    [Fact]
    public async Task FinalizeAsync_HonorsCancellationAndLeavesTemporaryFile()
    {
        string sourcePath = CreateFile("video.mp4", "source");
        OutputFilePlan plan = _service.CreatePlan(sourcePath, EncodeMode.Compress, "_compressed");
        File.WriteAllText(plan.TemporaryPath, "new output");
        using CancellationTokenSource cancellation = new();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => _service.FinalizeAsync(plan, cancellation.Token));

        Assert.True(File.Exists(plan.TemporaryPath));
        Assert.False(File.Exists(plan.FinalPath));
        Assert.True(File.Exists(sourcePath));
    }

    [Fact]
    public void DeleteTemporaryFile_DeletesOnlyTemporaryFile()
    {
        string sourcePath = CreateFile("video.mp4", "source");
        OutputFilePlan plan = _service.CreatePlan(sourcePath, EncodeMode.Compress, "_compressed");
        File.WriteAllText(plan.TemporaryPath, "temporary");
        File.WriteAllText(plan.FinalPath, "final");

        _service.DeleteTemporaryFile(plan);

        Assert.False(File.Exists(plan.TemporaryPath));
        Assert.Equal("final", File.ReadAllText(plan.FinalPath));
        Assert.Equal("source", File.ReadAllText(sourcePath));
    }

    [Fact]
    public void DeleteTemporaryFile_RejectsPathThatIsNotDerivedFromFinalName()
    {
        string unrelatedPath = CreateFile("unrelated.mp4", "keep");
        string finalPath = Path.Combine(_temporaryDirectory, "video_compressed.mp4");
        string sourcePath = CreateFile("source.mp4", "source");
        OutputFilePlan invalidPlan = new(sourcePath, unrelatedPath, finalPath);

        Assert.Throws<ArgumentException>(() => _service.DeleteTemporaryFile(invalidPlan));
        Assert.Equal("keep", File.ReadAllText(unrelatedPath));
    }

    [Fact]
    public void DeleteTemporaryFile_RejectsTemporaryPathInDifferentDirectory()
    {
        string sourcePath = CreateFile("source.mp4", "source");
        string otherDirectory = Path.Combine(_temporaryDirectory, "other");
        Directory.CreateDirectory(otherDirectory);
        string temporaryPath = Path.Combine(otherDirectory, "video_compressed.tmp.mp4");
        File.WriteAllText(temporaryPath, "keep");
        string finalPath = Path.Combine(_temporaryDirectory, "video_compressed.mp4");
        OutputFilePlan invalidPlan = new(sourcePath, temporaryPath, finalPath);

        Assert.Throws<ArgumentException>(() => _service.DeleteTemporaryFile(invalidPlan));

        Assert.Equal("keep", File.ReadAllText(temporaryPath));
        Assert.Equal("source", File.ReadAllText(sourcePath));
    }

    [Fact]
    public void DeleteTemporaryFile_RejectsSourcePassedAsTemporaryPath()
    {
        string sourcePath = CreateFile("video.tmp.mp4", "immutable source");
        string finalPath = Path.Combine(_temporaryDirectory, "video.mp4");
        OutputFilePlan maliciousPlan = new(sourcePath, sourcePath, finalPath);

        Assert.Throws<ArgumentException>(() => _service.DeleteTemporaryFile(maliciousPlan));

        Assert.Equal("immutable source", File.ReadAllText(sourcePath));
        Assert.False(File.Exists(finalPath));
    }

    [Fact]
    public void DeleteTemporaryFile_DoesNotThrowWhenTemporaryFileIsLocked()
    {
        string sourcePath = CreateFile("video.mp4", "source");
        OutputFilePlan plan = _service.CreatePlan(sourcePath, EncodeMode.Compress, "_compressed");
        File.WriteAllText(plan.TemporaryPath, "temporary");

        using FileStream _ = new(plan.TemporaryPath, FileMode.Open, FileAccess.Read, FileShare.None);

        _service.DeleteTemporaryFile(plan);

        Assert.True(File.Exists(plan.TemporaryPath));
    }

    public void Dispose()
    {
        if (Directory.Exists(_temporaryDirectory))
        {
            Directory.Delete(_temporaryDirectory, recursive: true);
        }
    }

    private string CreateFile(string fileName, string contents)
    {
        Directory.CreateDirectory(_temporaryDirectory);
        string path = Path.Combine(_temporaryDirectory, fileName);
        File.WriteAllText(path, contents);
        return path;
    }
}
