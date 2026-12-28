using System.Diagnostics;
using Clipora.App.ViewModels;
using Clipora.Core.Models;
using Microsoft.UI.Dispatching;

namespace Clipora.App.Playback;

/// <summary>
/// Ведёт плейхед: воспроизведение внутри фрагмента, ускорение, шаги по кадрам и показ кадра границы.
/// </summary>
public sealed partial class PlaybackController : IDisposable
{
    private const double MaximumSpeed = 8d;
    private const double EdgeTolerance = 0.02d;
    private static readonly TimeSpan TickInterval = TimeSpan.FromMilliseconds(16);

    private readonly DispatcherQueueTimer _timer;
    private readonly Stopwatch _clock = new();
    private ClipViewModel? _clip;
    private double _stopAt;

    public PlaybackController(PreviewPlayer player)
    {
        Player = player;
        _timer = DispatcherQueue.GetForCurrentThread().CreateTimer();
        _timer.Interval = TickInterval;
        _timer.Tick += (_, _) => Tick();
    }

    public event EventHandler? IsPlayingChanged;

    public PreviewPlayer Player { get; }

    /// <summary>
    /// 0 — остановлено, отрицательное значение — назад.
    /// </summary>
    public double Speed { get; private set; }

    public bool IsPlaying => Speed != 0d;

    public void Open(ClipViewModel? clip)
    {
        Stop();
        _clip = clip;
        if (clip is null)
        {
            Player.Close();
            return;
        }

        Player.Open(clip.Video.Path);
        Player.Seek(clip.Playhead);
    }

    public void Toggle()
    {
        if (IsPlaying)
        {
            Stop();
        }
        else
        {
            Play(1d);
        }
    }

    public void PlayForward()
    {
        Play(Speed > 0d ? Math.Min(MaximumSpeed, Speed * 2d) : 1d);
    }

    public void PlayBackward()
    {
        Play(Speed < 0d ? Math.Max(-MaximumSpeed, Speed * 2d) : -1d);
    }

    public void Stop()
    {
        if (!IsPlaying)
        {
            return;
        }

        Player.Pause();
        SetSpeed(0d);
        if (_clip is { } clip)
        {
            MoveTo(SnapToFrame(clip, clip.Playhead));
        }
    }

    /// <summary>
    /// Переносит плейхед. Воспроизведение при этом останавливается.
    /// </summary>
    public void MoveTo(double seconds)
    {
        if (_clip is not { } clip)
        {
            return;
        }

        if (IsPlaying)
        {
            Player.Pause();
            SetSpeed(0d);
        }

        clip.Playhead = SnapToFrame(clip, seconds);
        ShowFrame(clip.Playhead);
    }

    public void Step(double seconds)
    {
        if (_clip is { } clip)
        {
            MoveTo(clip.Playhead + seconds);
            clip.Viewport = clip.Viewport.BringIntoView(clip.Playhead);
        }
    }

    public void StepFrames(int frames)
    {
        if (_clip is { } clip)
        {
            Step(frames / clip.FramesPerSecond);
        }
    }

    /// <summary>
    /// Показывает кадр, не трогая плейхед: так при перетаскивании границы виден её кадр.
    /// </summary>
    public void ShowFrame(double seconds)
    {
        if (_clip is { } clip)
        {
            Player.Seek(Math.Min(seconds, Math.Max(0d, clip.Duration - 0.5d / clip.FramesPerSecond)));
        }
    }

    public void ShowPlayhead()
    {
        if (_clip is { } clip)
        {
            ShowFrame(clip.Playhead);
        }
    }

    public void Dispose()
    {
        _timer.Stop();
        Player.Dispose();
    }

    private void Play(double speed)
    {
        if (_clip is not { } clip)
        {
            return;
        }

        if (speed > 0d)
        {
            TrimSelection selection = clip.Selection;
            double playhead = TrimSelectionMath.ResolvePlaybackStart(
                clip.Playhead,
                selection.Start,
                selection.End,
                clip.Duration);
            if (playhead != clip.Playhead)
            {
                clip.Playhead = playhead;
                Player.Seek(playhead);
            }

            // Внутри фрагмента воспроизведение останавливается на его конце, вне фрагмента — в конце файла.
            bool isInside = playhead >= selection.Start - EdgeTolerance && playhead < selection.End;
            _stopAt = isInside ? selection.End : clip.Duration;
            Player.Play(speed);
        }
        else
        {
            _stopAt = 0d;
            Player.Pause();
        }

        SetSpeed(speed);
    }

    private void SetSpeed(double speed)
    {
        bool wasPlaying = IsPlaying;
        Speed = speed;
        _clock.Restart();
        if (IsPlaying)
        {
            _timer.Start();
        }
        else
        {
            _timer.Stop();
        }

        if (wasPlaying != IsPlaying)
        {
            IsPlayingChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void Tick()
    {
        if (_clip is not { } clip || !IsPlaying)
        {
            return;
        }

        // Назад MediaPlayer играть не умеет, а без кодека не умеет и вперёд: тогда плейхед ведут часы.
        double elapsed = _clock.Elapsed.TotalSeconds;
        _clock.Restart();
        bool followsPlayer = Speed > 0d && Player.IsReady;
        double playhead = followsPlayer ? Player.Position : clip.Playhead + elapsed * Speed;
        bool isFinished = Speed > 0d ? playhead >= _stopAt : playhead <= _stopAt;
        if (isFinished)
        {
            Player.Pause();
            SetSpeed(0d);
            clip.Playhead = _stopAt;
            ShowFrame(_stopAt);
        }
        else
        {
            clip.Playhead = Math.Clamp(playhead, 0d, clip.Duration);
            if (!followsPlayer)
            {
                ShowFrame(clip.Playhead);
            }
        }

        KeepPlayheadVisible(clip);
    }

    private static void KeepPlayheadVisible(ClipViewModel clip)
    {
        TimelineViewport viewport = clip.Viewport;
        if (clip.Playhead > viewport.End || clip.Playhead < viewport.Start)
        {
            double margin = viewport.Length * 0.05d;
            clip.Viewport = viewport.Show(clip.Playhead - margin, clip.Playhead - margin + viewport.Length);
        }
    }

    private static double SnapToFrame(ClipViewModel clip, double seconds)
    {
        return TrimSelectionMath.SnapToFrame(seconds, clip.FramesPerSecond, clip.Duration);
    }
}
