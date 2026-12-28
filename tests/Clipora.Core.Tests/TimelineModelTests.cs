using Clipora.Core.Models;

namespace Clipora.Core.Tests;

public sealed class TimeCodeTests
{
    [Theory]
    [InlineData(151.2d, "2:31.20")]
    [InlineData(0d, "0:00.00")]
    [InlineData(59.999d, "1:00.00")]
    [InlineData(4210.4d, "1:10:10.40")]
    [InlineData(double.NaN, "0:00.00")]
    public void Format_MatchesDesign(double seconds, string expected)
    {
        Assert.Equal(expected, TimeCode.Format(seconds));
    }

    [Theory]
    [InlineData("2:31.20", 151.2d)]
    [InlineData("2:31,2", 151.2d)]
    [InlineData("151,2", 151.2d)]
    [InlineData(" 1:10:10.4 ", 4210.4d)]
    [InlineData("7", 7d)]
    public void TryParse_AcceptsUsualWritings(string text, double expected)
    {
        Assert.True(TimeCode.TryParse(text, out double seconds));
        Assert.Equal(expected, seconds, precision: 6);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("1:2:3:4")]
    [InlineData("1::2")]
    [InlineData("-5")]
    [InlineData("1e3")]
    public void TryParse_RejectsEverythingElse(string? text)
    {
        Assert.False(TimeCode.TryParse(text, out _));
    }
}

public sealed class TimelineViewportTests
{
    private const double Width = 1000d;

    [Theory]
    [InlineData(0d)]
    [InlineData(250d)]
    [InlineData(1000d)]
    public void Zoom_KeepsMomentUnderPointer(double x)
    {
        TimelineViewport viewport = new(100d, 200d, 400d);
        double anchor = viewport.ToSeconds(x, Width);

        TimelineViewport zoomed = viewport.Zoom(0.6d, x, Width);

        Assert.Equal(60d, zoomed.Length, precision: 6);
        Assert.Equal(anchor, zoomed.ToSeconds(x, Width), precision: 6);
    }

    [Fact]
    public void Zoom_StopsAtOneSecondAndAtWholeFile()
    {
        TimelineViewport whole = TimelineViewport.Whole(400d);

        Assert.Equal(1d, whole.Zoom(0.0001d, 500d, Width).Length, precision: 6);
        Assert.Equal(0.5d, TimelineViewport.Whole(2d).Zoom(0.0001d, 500d, Width).Length, precision: 6);
        Assert.Equal(whole, whole.Zoom(0.5d, 100d, Width).Zoom(10d, 700d, Width));
        Assert.False(whole.IsZoomed);
        Assert.True(whole.Zoom(0.5d, 0d, Width).IsZoomed);
    }

    [Fact]
    public void Scroll_StaysInsideFile()
    {
        TimelineViewport viewport = new(100d, 200d, 400d);

        Assert.Equal(new TimelineViewport(300d, 400d, 400d), viewport.Scroll(1000d));
        Assert.Equal(new TimelineViewport(0d, 100d, 400d), viewport.Scroll(-1000d));
    }

    [Fact]
    public void BringIntoView_MovesOnlyWhenNeeded()
    {
        TimelineViewport viewport = new(100d, 200d, 400d);

        Assert.Equal(viewport, viewport.BringIntoView(150d));
        Assert.Equal(new TimelineViewport(250d, 350d, 400d), viewport.BringIntoView(300d));
    }
}

public sealed class TimelineSnappingTests
{
    private static readonly KeyframeIndex Keyframes = new([0d, 2d, 4d, 6d, 8d]);

    [Theory]
    [InlineData(4.05d, 4d, SnapReason.Keyframe)]
    [InlineData(5.02d, 5d, SnapReason.Playhead)]
    [InlineData(0.05d, 0d, SnapReason.Keyframe)]
    [InlineData(9.95d, 10d, SnapReason.FileEnd)]
    [InlineData(3d, 3d, SnapReason.None)]
    public void Resolve_PullsToNearestTarget(double seconds, double expected, SnapReason reason)
    {
        SnapResult result = TimelineSnapping.Resolve(seconds, 5d, 10d, Keyframes, 100d, alwaysUseKeyframes: false);

        Assert.Equal(new SnapResult(expected, reason), result);
    }

    [Fact]
    public void Resolve_IgnoresCrowdedKeyframesUnlessTheyMatter()
    {
        // 10 пикселей на секунду: между ключевыми кадрами 20 пикселей, меньше порога в 24.
        Assert.Equal(
            SnapReason.None,
            TimelineSnapping.Resolve(4.1d, 9d, 10d, Keyframes, 10d, alwaysUseKeyframes: false).Reason);
        Assert.Equal(
            SnapReason.Keyframe,
            TimelineSnapping.Resolve(4.1d, 9d, 10d, Keyframes, 10d, alwaysUseKeyframes: true).Reason);
    }
}

public sealed class KeyframeIndexTests
{
    [Fact]
    public void Find_HandlesEdgesAndRounding()
    {
        KeyframeIndex index = new([4d, 0d, 2.0001d, 2.0001d, double.NaN]);

        Assert.Equal([0d, 2.0001d, 4d], index.Times);
        Assert.Equal(2d, index.AverageInterval);
        Assert.Equal(2.0001d, index.FindBefore(2d));
        Assert.Equal(0d, index.FindBefore(1.9d));
        Assert.Equal(4d, index.FindAfter(2.0001d));
        Assert.Null(index.FindAfter(4d));
        Assert.Null(KeyframeIndex.Empty.FindBefore(1d));
    }
}

public sealed class TrimHistoryTests
{
    [Fact]
    public void UndoAndRedo_RestoreSelections()
    {
        TrimHistory history = new();
        TrimSelection first = new(0d, 10d);
        TrimSelection second = new(2d, 10d);
        TrimSelection third = new(2d, 8d);
        history.Record(first, second);
        history.Record(second, second);
        history.Record(second, third);

        Assert.Equal(second, history.Undo(third));
        Assert.Equal(first, history.Undo(second));
        Assert.Null(history.Undo(first));
        Assert.Equal(second, history.Redo(first));

        history.Record(second, first);
        Assert.Null(history.Redo(first));
    }
}

public sealed class TimeFieldEditorTests
{
    private static readonly TrimSelection Selection = new(151.2d, 191.2d);

    [Theory]
    [InlineData(TimeField.Start, "2:20", 140d, 191.2d)]
    [InlineData(TimeField.End, "3:20,5", 151.2d, 200.5d)]
    [InlineData(TimeField.Length, "10", 151.2d, 161.2d)]
    public void Apply_ChangesOneEdge(TimeField field, string text, double start, double end)
    {
        TimeFieldResult result = TimeFieldEditor.Apply(field, text, Selection, 372.48d);

        Assert.Equal(TimeFieldError.None, result.Error);
        Assert.Equal(start, result.Selection.Start, precision: 6);
        Assert.Equal(end, result.Selection.End, precision: 6);
    }

    [Theory]
    [InlineData(TimeField.Start, "abc", TimeFieldError.InvalidFormat)]
    [InlineData(TimeField.Start, "3:11.20", TimeFieldError.StartAfterEnd)]
    [InlineData(TimeField.End, "1:00", TimeFieldError.StartAfterEnd)]
    [InlineData(TimeField.Length, "0", TimeFieldError.TooShort)]
    public void Apply_KeepsSelectionOnError(TimeField field, string text, TimeFieldError expected)
    {
        TimeFieldResult result = TimeFieldEditor.Apply(field, text, Selection, 372.48d);

        Assert.Equal(expected, result.Error);
        Assert.Equal(Selection, result.Selection);
    }

    [Fact]
    public void Apply_LimitsEndToFileAndKeepsPreciseEdges()
    {
        TimeFieldResult limited = TimeFieldEditor.Apply(TimeField.End, "10:00", Selection, 372.48d);
        Assert.True(limited.WasLimited);
        Assert.Equal(372.48d, limited.Selection.End);

        TrimSelection precise = new(151.2034d, 191.2d);
        Assert.Equal(precise, TimeFieldEditor.Apply(TimeField.Start, "2:31.20", precise, 372.48d).Selection);
    }
}

public sealed class SizeEstimateTests
{
    private static readonly SizeSample[] Samples = [Sample(10d, 1_000d), Sample(50d, 3_000d), Sample(90d, 9_000d)];

    [Fact]
    public void Predict_UsesMeasurementsInsideFragment()
    {
        Assert.Equal(
            (2_000L + 500L) * 60L,
            SizeEstimate.Predict(Samples, QualityLevel.Balanced, new TrimSelection(0d, 60d), 500d));
    }

    [Fact]
    public void Predict_FallsBackToNearestMeasurements()
    {
        Assert.Equal(
            2_000L * 10L,
            SizeEstimate.Predict(Samples, QualityLevel.Balanced, new TrimSelection(20d, 30d), 0d));
        Assert.Null(SizeEstimate.Predict([], QualityLevel.Balanced, new TrimSelection(0d, 1d), 0d));
    }

    [Fact]
    public void ChoosePositions_StaysInsideInterval()
    {
        IReadOnlyList<double> positions = SizeEstimate.ChoosePositions(new TrimSelection(10d, 20d), 3, 1.5d);

        Assert.Equal(3, positions.Count);
        Assert.All(positions, static position => Assert.InRange(position, 10d, 18.5d));
        Assert.Equal([4d], SizeEstimate.ChoosePositions(new TrimSelection(4d, 5d), 3, 1.5d));
    }

    private static SizeSample Sample(double position, double rate)
    {
        return new SizeSample(
            position,
            Enum.GetValues<QualityLevel>().ToDictionary(static level => level, _ => rate));
    }
}

public sealed class WaveformPeaksTests
{
    [Fact]
    public void GetAmplitude_ReturnsLoudestPeakAndSurvivesEdges()
    {
        WaveformPeaks peaks = new([0, 51, 255, 102], 2d);

        Assert.Equal(1d, peaks.GetAmplitude(0d, 2d));
        Assert.Equal(0.2d, peaks.GetAmplitude(0d, 1d), precision: 6);
        Assert.Equal(0.4d, peaks.GetAmplitude(1.5d, 1.5d), precision: 6);
        Assert.Equal(0d, peaks.GetAmplitude(100d, 101d));
    }
}

public sealed class FailureClassifierTests
{
    [Theory]
    [InlineData("av_interleaved_write_frame(): No space left on device", FailureReason.NoSpace)]
    [InlineData("[mov,mp4] moov atom not found", FailureReason.RecordingInterrupted)]
    [InlineData("ffprobe JSON does not contain a video stream.", FailureReason.NoVideoStream)]
    [InlineData("something else", FailureReason.Unknown)]
    public void Classify_ReadsDiagnostics(string message, FailureReason expected)
    {
        Assert.Equal(expected, FailureClassifier.Classify(new InvalidOperationException(message)));
        Assert.Equal(
            expected,
            FailureClassifier.Classify(new InvalidDataException("outer", new InvalidOperationException(message))));
    }

    [Fact]
    public void Classify_ReadsSystemErrors()
    {
        Assert.Equal(FailureReason.SourceMissing, FailureClassifier.Classify(new FileNotFoundException()));
        Assert.Equal(FailureReason.AccessDenied, FailureClassifier.Classify(new UnauthorizedAccessException()));
        Assert.Equal(
            FailureReason.NoSpace,
            FailureClassifier.Classify(new IOException("disk", unchecked((int)0x80070070))));
    }
}
