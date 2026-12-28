using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Clipora.Core.Interfaces;

namespace Clipora.Media;

public sealed class FrameStripService : IFrameStripService
{
    // Вдвое больше самой высокой ленты, чтобы кадры оставались чёткими при масштабе Windows 200 %.
    internal const int FrameHeight = 192;
    internal const int FrameWidth = 342;
    internal const int FramesPerProcess = 4;
    internal const int MaximumCachedVideos = 24;
    private const int MaximumProcesses = 3;
    private const string CacheSchemaVersion = "strip-v1";

    private static readonly TimeSpan AbandonedEntryAge = TimeSpan.FromDays(1);

    private readonly IBundledToolResolver _toolResolver;
    private readonly string _cacheRoot;
    private readonly ConcurrentDictionary<string, bool> _trimmedFor = new(StringComparer.Ordinal);

    public FrameStripService(IBundledToolResolver toolResolver, string cacheRoot)
    {
        _toolResolver = toolResolver ?? throw new ArgumentNullException(nameof(toolResolver));
        ArgumentException.ThrowIfNullOrWhiteSpace(cacheRoot);
        _cacheRoot = Path.GetFullPath(cacheRoot);
    }

    public async Task LoadAsync(
        string videoPath,
        IReadOnlyList<double> positions,
        IProgress<StripFrame> progress,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(videoPath);
        ArgumentNullException.ThrowIfNull(positions);
        ArgumentNullException.ThrowIfNull(progress);
        cancellationToken.ThrowIfCancellationRequested();

        FileInfo source = new(Path.GetFullPath(videoPath));
        if (!source.Exists)
        {
            throw new FileNotFoundException("The input video file was not found.", source.FullName);
        }

        string directory = Path.Combine(
            _cacheRoot,
            CreateCacheKey(source.FullName, source.Length, source.LastWriteTimeUtc));
        Directory.CreateDirectory(directory);
        if (_trimmedFor.TryAdd(directory, true))
        {
            Directory.SetLastWriteTimeUtc(directory, DateTime.UtcNow);
            TrimCache(_cacheRoot, DateTime.UtcNow);
        }

        List<double> missing = [];
        foreach (double position in positions)
        {
            string path = GetFramePath(directory, position);
            if (IsReadableJpeg(path))
            {
                progress.Report(new StripFrame(position, path));
            }
            else
            {
                missing.Add(position);
            }
        }

        string ffmpegPath = missing.Count > 0 ? _toolResolver.Resolve().FfmpegPath : string.Empty;
        await Parallel.ForEachAsync(
                missing.Chunk(FramesPerProcess),
                new ParallelOptions { MaxDegreeOfParallelism = MaximumProcesses, CancellationToken = cancellationToken },
                async (chunk, token) => await ExtractAsync(
                        ffmpegPath,
                        source.FullName,
                        directory,
                        chunk,
                        progress,
                        token)
                    .ConfigureAwait(false))
            .ConfigureAwait(false);
    }

    internal static IReadOnlyList<string> CreateArguments(
        string videoPath,
        IReadOnlyList<double> positions,
        IReadOnlyList<string> outputPaths)
    {
        List<string> arguments = ["-hide_banner", "-v", "error", "-nostdin", "-y"];
        foreach (double position in positions)
        {
            arguments.AddRange(
            [
                "-ss", position.ToString("0.###", CultureInfo.InvariantCulture),
                "-i", videoPath,
            ]);
        }

        string filter = string.Create(
            CultureInfo.InvariantCulture,
            $"scale=w={FrameWidth}:h={FrameHeight}:force_original_aspect_ratio=increase,crop={FrameWidth}:{FrameHeight},setsar=1");
        for (int index = 0; index < positions.Count; index++)
        {
            arguments.AddRange(
            [
                "-map", string.Create(CultureInfo.InvariantCulture, $"{index}:V:0"),
                "-frames:v", "1",
                "-vf", filter,
                "-q:v", "3",
                outputPaths[index],
            ]);
        }

        return arguments;
    }

    internal static string CreateCacheKey(string fullVideoPath, long fileLength, DateTime lastWriteTimeUtc)
    {
        string value = string.Join(
            "\n",
            CacheSchemaVersion,
            fullVideoPath.ToUpperInvariant(),
            fileLength.ToString(CultureInfo.InvariantCulture),
            lastWriteTimeUtc.Ticks.ToString(CultureInfo.InvariantCulture));
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    }

    internal static string GetFramePath(string directory, double position)
    {
        long milliseconds = (long)Math.Round(position * 1000d, MidpointRounding.AwayFromZero);
        return Path.Combine(directory, string.Create(CultureInfo.InvariantCulture, $"{milliseconds:000000000}.jpg"));
    }

    /// <summary>
    /// Keeps frames of the most recent videos and removes files left by earlier versions.
    /// </summary>
    internal static void TrimCache(string cacheRoot, DateTime utcNow)
    {
        try
        {
            DirectoryInfo root = new(cacheRoot);
            foreach (DirectoryInfo directory in root.GetDirectories()
                         .OrderByDescending(static directory => directory.LastWriteTimeUtc)
                         .Skip(MaximumCachedVideos))
            {
                TryDelete(() => directory.Delete(recursive: true));
            }

            foreach (FileInfo file in root.GetFiles("*.jpg"))
            {
                if (!file.Name.Contains(".tmp.", StringComparison.Ordinal) ||
                    utcNow - file.LastWriteTimeUtc > AbandonedEntryAge)
                {
                    TryDelete(file.Delete);
                }
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    internal static bool IsReadableJpeg(string path)
    {
        try
        {
            using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length < 16 || stream.ReadByte() != 0xFF || stream.ReadByte() != 0xD8)
            {
                return false;
            }

            stream.Seek(-2, SeekOrigin.End);
            return stream.ReadByte() == 0xFF && stream.ReadByte() == 0xD9;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    // Кадры сначала пишутся во временные файлы: прерванная работа не оставит в кэше половину картинки.
    private static async Task ExtractAsync(
        string ffmpegPath,
        string videoPath,
        string directory,
        double[] positions,
        IProgress<StripFrame> progress,
        CancellationToken cancellationToken)
    {
        string marker = Guid.NewGuid().ToString("N");
        string[] temporaryPaths = positions
            .Select((_, index) => Path.Combine(directory, $"{marker}-{index}.tmp.jpg"))
            .ToArray();
        try
        {
            // Код завершения не важен: у края файла одного кадра может не быть, а остальные готовы.
            await MediaProcess.RunAsync(
                    MediaProcess.CreateStartInfo(ffmpegPath, CreateArguments(videoPath, positions, temporaryPaths)),
                    static output => output.CopyToAsync(Stream.Null),
                    cancellationToken)
                .ConfigureAwait(false);
            for (int index = 0; index < positions.Length; index++)
            {
                if (IsReadableJpeg(temporaryPaths[index]))
                {
                    string path = GetFramePath(directory, positions[index]);
                    File.Move(temporaryPaths[index], path, overwrite: true);
                    progress.Report(new StripFrame(positions[index], path));
                }
            }
        }
        finally
        {
            foreach (string path in temporaryPaths)
            {
                TryDelete(() => File.Delete(path));
            }
        }
    }

    private static void TryDelete(Action delete)
    {
        try
        {
            delete();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }
}
