using System.Buffers.Binary;
using Clipora.Core.Interfaces;
using Clipora.Core.Models;
using Clipora.Core.Tools;
using Clipora.Media;

namespace Clipora.Media.Tests;

public sealed class WaveformServiceTests
{
    [Fact]
    public void CreateArguments_ReadsOneTrackAsMonoPcm()
    {
        string line = string.Join(' ', WaveformService.CreateArguments(@"C:\Видео с пробелами\ролик.mkv", 2));

        Assert.Contains(@"-i C:\Видео с пробелами\ролик.mkv -map 0:2 -ac 1 -ar 8000", line, StringComparison.Ordinal);
        Assert.EndsWith("pipe:1", line, StringComparison.Ordinal);
    }

    [Fact]
    public void Accumulator_KeepsLoudestSampleAndNormalizes()
    {
        short[] samples = new short[240];
        samples[10] = -1_000;
        samples[100] = short.MinValue;
        samples[200] = 16_384;
        byte[] pcm = new byte[samples.Length * sizeof(short)];
        for (int index = 0; index < samples.Length; index++)
        {
            BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(index * sizeof(short)), samples[index]);
        }

        WaveformService.PeakAccumulator accumulator = new();
        accumulator.Add(pcm.AsSpan(0, 300));
        accumulator.Add(pcm.AsSpan(300));
        WaveformPeaks peaks = accumulator.ToPeaks();

        Assert.Equal(3, peaks.Count);
        Assert.Equal(1d, peaks.GetAmplitude(0.01d, 0.02d));
        Assert.Equal(0.5d, peaks.GetAmplitude(0.02d, 0.03d), precision: 2);
    }
}

public sealed class FrameStripServiceTests
{
    [Fact]
    public void CreateArguments_SeeksSeparatelyForEveryFrame()
    {
        IReadOnlyList<string> arguments = FrameStripService.CreateArguments(
            @"C:\Видео\ролик.mp4",
            [1.5d, 20d],
            [@"C:\Кэш\1.jpg", @"C:\Кэш\2.jpg"]);

        string line = string.Join(' ', arguments);
        Assert.Contains(@"-ss 1.5 -i C:\Видео\ролик.mp4 -ss 20 -i C:\Видео\ролик.mp4", line, StringComparison.Ordinal);
        Assert.Contains("-map 1:V:0 -frames:v 1", line, StringComparison.Ordinal);
        Assert.Contains("crop=342:192", line, StringComparison.Ordinal);
        Assert.Equal(@"C:\Кэш\2.jpg", arguments[^1]);
    }

    [Fact]
    public async Task LoadAsync_ReportsCachedFramesWithoutStartingFfmpeg()
    {
        using TemporaryDirectory temporary = new();
        string videoPath = Path.Combine(temporary.Path, "ролик с пробелом.mp4");
        await File.WriteAllBytesAsync(videoPath, [1, 2, 3, 4]);
        FileInfo source = new(videoPath);
        string cacheRoot = Path.Combine(temporary.Path, "cache");
        string directory = Path.Combine(
            cacheRoot,
            FrameStripService.CreateCacheKey(source.FullName, source.Length, source.LastWriteTimeUtc));
        Directory.CreateDirectory(directory);
        WriteJpeg(FrameStripService.GetFramePath(directory, 1.25d));
        ThrowingToolResolver resolver = new();
        List<StripFrame> frames = [];

        await new FrameStripService(resolver, cacheRoot).LoadAsync(
            videoPath,
            [1.25d],
            new InlineProgress(frames.Add),
            CancellationToken.None);

        Assert.Equal(1.25d, Assert.Single(frames).Seconds);
        Assert.Equal(0, resolver.ResolveCount);
    }

    [Fact]
    public void CacheKey_ChangesWithEverySourceAttribute()
    {
        DateTime modified = new(2026, 12, 28, 12, 0, 0, DateTimeKind.Utc);
        string key = FrameStripService.CreateCacheKey(@"C:\a.mp4", 10, modified);

        Assert.Equal(key, FrameStripService.CreateCacheKey(@"c:\A.mp4", 10, modified));
        Assert.NotEqual(key, FrameStripService.CreateCacheKey(@"C:\b.mp4", 10, modified));
        Assert.NotEqual(key, FrameStripService.CreateCacheKey(@"C:\a.mp4", 11, modified));
        Assert.NotEqual(key, FrameStripService.CreateCacheKey(@"C:\a.mp4", 10, modified.AddTicks(1)));
    }

    [Fact]
    public void TrimCache_KeepsRecentVideosAndRemovesLeftovers()
    {
        using TemporaryDirectory temporary = new();
        DateTime now = new(2026, 12, 28, 12, 0, 0, DateTimeKind.Utc);
        for (int index = 0; index < FrameStripService.MaximumCachedVideos + 2; index++)
        {
            string directory = Path.Combine(temporary.Path, $"{index:000}");
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, "000000000.jpg"), "frame");
            Directory.SetLastWriteTimeUtc(directory, now.AddMinutes(-index));
        }

        string poster = Path.Combine(temporary.Path, "old.poster.jpg");
        File.WriteAllText(poster, "poster");

        FrameStripService.TrimCache(temporary.Path, now);

        Assert.Equal(FrameStripService.MaximumCachedVideos, Directory.GetDirectories(temporary.Path).Length);
        Assert.True(Directory.Exists(Path.Combine(temporary.Path, "000")));
        Assert.False(Directory.Exists(Path.Combine(temporary.Path, "025")));
        Assert.False(File.Exists(poster));
    }

    [Fact]
    public void IsReadableJpeg_RejectsInterruptedFile()
    {
        using TemporaryDirectory temporary = new();
        string path = Path.Combine(temporary.Path, "frame.jpg");
        WriteJpeg(path);
        Assert.True(FrameStripService.IsReadableJpeg(path));

        File.WriteAllBytes(path, File.ReadAllBytes(path)[..^2]);
        Assert.False(FrameStripService.IsReadableJpeg(path));
        Assert.False(FrameStripService.IsReadableJpeg(Path.Combine(temporary.Path, "missing.jpg")));
    }

    private static void WriteJpeg(string path)
    {
        byte[] bytes = new byte[32];
        (bytes[0], bytes[1], bytes[^2], bytes[^1]) = (0xFF, 0xD8, 0xFF, 0xD9);
        File.WriteAllBytes(path, bytes);
    }

    private sealed class InlineProgress(Action<StripFrame> report) : IProgress<StripFrame>
    {
        public void Report(StripFrame value) => report(value);
    }

    private sealed class ThrowingToolResolver : IBundledToolResolver
    {
        public int ResolveCount { get; private set; }

        public BundledToolPaths Resolve()
        {
            ResolveCount++;
            throw new InvalidOperationException("The cached frame should be reused.");
        }
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        public TemporaryDirectory()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"Clipora.Media.Tests-{Guid.NewGuid():N}");
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public void Dispose()
        {
            Directory.Delete(Path, recursive: true);
        }
    }
}
