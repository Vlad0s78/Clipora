using Microsoft.UI.Dispatching;
using Windows.Media.Core;
using Windows.Media.Playback;

namespace Clipora.App.Playback;

/// <summary>
/// Обёртка над MediaPlayer: события приходят в поток интерфейса, а перемотка не копится в очереди.
/// </summary>
public sealed partial class PreviewPlayer : IDisposable
{
    // Если плеер не сообщил о конце перемотки, следующая не должна ждать вечно.
    private const long SeekTimeoutMilliseconds = 700;

    private readonly DispatcherQueue _dispatcher = DispatcherQueue.GetForCurrentThread();
    private MediaSource? _source;
    private double? _pendingSeek;
    private long _seekStarted;
    private bool _isSeeking;

    public event EventHandler? Opened;

    public event EventHandler? Failed;

    /// <summary>
    /// Плеер, который показывает MediaPlayerElement. Для каждого файла создаётся новый.
    /// </summary>
    public MediaPlayer? Player { get; private set; }

    public bool IsReady { get; private set; }

    public bool HasPicture { get; private set; }

    public bool HasSound { get; private set; }

    public double AspectRatio { get; private set; } = 16d / 9d;

    public double Position => Player?.PlaybackSession.Position.TotalSeconds ?? 0d;

    public bool IsMuted
    {
        get;
        set
        {
            field = value;
            if (Player is not null)
            {
                Player.IsMuted = value;
            }
        }
    }

    public void Open(string path)
    {
        Close();
        MediaPlayer player = new() { AutoPlay = false, IsMuted = IsMuted };
        player.CommandManager.IsEnabled = false;
        player.MediaOpened += OnOpened;
        player.MediaFailed += OnFailed;
        player.PlaybackSession.SeekCompleted += OnSeekCompleted;
        Player = player;
        _source = MediaSource.CreateFromUri(new Uri(path));
        player.Source = _source;
    }

    public void Close()
    {
        IsReady = false;
        HasPicture = false;
        HasSound = false;
        _pendingSeek = null;
        _isSeeking = false;
        if (Player is { } player)
        {
            Player = null;
            player.MediaOpened -= OnOpened;
            player.MediaFailed -= OnFailed;
            player.PlaybackSession.SeekCompleted -= OnSeekCompleted;
            player.Source = null;
            player.Dispose();
        }

        _source?.Dispose();
        _source = null;
    }

    public void Play(double speed)
    {
        if (Player is { } player && IsReady)
        {
            player.PlaybackSession.PlaybackRate = speed;
            player.Play();
        }
    }

    public void Pause()
    {
        if (IsReady)
        {
            Player?.Pause();
        }
    }

    /// <summary>
    /// Показывает кадр. Пока плеер занят прежним запросом, запоминается только самый новый.
    /// </summary>
    public void Seek(double seconds)
    {
        if (Player is not { } player || !IsReady)
        {
            _pendingSeek = seconds;
            return;
        }

        if (_isSeeking && Environment.TickCount64 - _seekStarted < SeekTimeoutMilliseconds)
        {
            _pendingSeek = seconds;
            return;
        }

        _isSeeking = true;
        _seekStarted = Environment.TickCount64;
        player.PlaybackSession.Position = TimeSpan.FromSeconds(Math.Max(0d, seconds));
    }

    public void Dispose()
    {
        Close();
    }

    private void OnOpened(MediaPlayer sender, object args)
    {
        _dispatcher.TryEnqueue(() =>
        {
            if (!ReferenceEquals(sender, Player))
            {
                return;
            }

            // Без кодека Windows открывает файл как звук: ошибки нет, но и картинки тоже.
            uint width = sender.PlaybackSession.NaturalVideoWidth;
            uint height = sender.PlaybackSession.NaturalVideoHeight;
            HasPicture = width > 0 && height > 0;
            HasSound = true;
            AspectRatio = HasPicture ? (double)width / height : 16d / 9d;
            IsReady = true;
            Opened?.Invoke(this, EventArgs.Empty);
            SeekPending();
        });
    }

    private void OnFailed(MediaPlayer sender, MediaPlayerFailedEventArgs args)
    {
        _dispatcher.TryEnqueue(() =>
        {
            if (ReferenceEquals(sender, Player))
            {
                IsReady = false;
                Failed?.Invoke(this, EventArgs.Empty);
            }
        });
    }

    private void OnSeekCompleted(MediaPlaybackSession sender, object args)
    {
        _dispatcher.TryEnqueue(() =>
        {
            if (ReferenceEquals(sender, Player?.PlaybackSession))
            {
                _isSeeking = false;
                SeekPending();
            }
        });
    }

    private void SeekPending()
    {
        if (_pendingSeek is { } seconds)
        {
            _pendingSeek = null;
            Seek(seconds);
        }
    }
}
