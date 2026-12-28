using System.ComponentModel;
using Clipora.App.Controls;
using Clipora.App.Localization;
using Clipora.App.Playback;
using Clipora.App.Services;
using Clipora.App.ViewModels;
using Clipora.Core;
using Clipora.Core.Interfaces;
using Clipora.Core.Models;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
using Windows.Graphics;
using Windows.Storage;
using Windows.System;

namespace Clipora.App.Views;

/// <summary>
/// Единственное рабочее окно. При смене языка создаётся заново, а состояние остаётся в моделях.
/// </summary>
public sealed partial class MainView : UserControl
{
    private readonly ITrimShortcutService _shortcuts;
    private readonly PreviewPlayer _player = new();
    private readonly PlaybackController _playback;
    private readonly AppWindow _appWindow;
    private Control? _focusBeforeDialog;
    private string? _codecStoreId;
    private bool _isDraggingFile;

    public MainView(WorkspaceViewModel viewModel, ITrimShortcutService shortcuts, AppWindow appWindow)
    {
        ViewModel = viewModel;
        _shortcuts = shortcuts;
        _appWindow = appWindow;
        _playback = new PlaybackController(_player);
        InitializeComponent();
        _player.IsMuted = viewModel.IsMuted;
        _player.Opened += OnPlayerOpened;
        _player.Failed += OnPlayerFailed;
        Timeline.Attach(viewModel, _playback);
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    /// <summary>
    /// Пользователь подтвердил закрытие окна во время сохранения.
    /// </summary>
    public event EventHandler? CloseConfirmed;

    public WorkspaceViewModel ViewModel { get; }

    public UIElement DragRegion => TitleBar;

    private bool IsDialogOpen => DialogLayer.Visibility is Visibility.Visible;

    public void AskBeforeClosing()
    {
        ShowDialog(CloseDialog);
        CloseAfterButton.Focus(FocusState.Programmatic);
    }

    public void OpenSettings()
    {
        Settings.ViewModel.Load();
        ShowDialog(Settings);
        Settings.FocusFirst();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        ViewModel.CurrentChanged += OnCurrentChanged;
        _shortcuts.BindingsChanged += OnShortcutsChanged;
        RefreshShortcutTips();
        RefreshEmptyPanel();
        OpenCurrent();
        ReleaseFocus();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
        ViewModel.CurrentChanged -= OnCurrentChanged;
        _shortcuts.BindingsChanged -= OnShortcutsChanged;
        if (ViewModel.Current is { } clip)
        {
            clip.PropertyChanged -= OnClipPropertyChanged;
        }

        PlayerElement.SetMediaPlayer(null);
        _playback.Dispose();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(WorkspaceViewModel.OpeningName):
            case nameof(WorkspaceViewModel.OpenErrorTitle):
                RefreshEmptyPanel();
                break;
            case nameof(WorkspaceViewModel.IsMuted):
                _player.IsMuted = ViewModel.IsMuted;
                break;
            case nameof(WorkspaceViewModel.Phase) when !ViewModel.IsBusy && CloseDialog.Visibility is Visibility.Visible:
                HideDialog();
                break;
            case nameof(WorkspaceViewModel.FileTitle):
                DispatcherQueue.TryEnqueue(RefreshTitleBarRegions);
                break;
        }
    }

    private ClipViewModel? _watchedClip;

    private void OnCurrentChanged(object? sender, EventArgs e)
    {
        OpenCurrent();
    }

    private void OpenCurrent()
    {
        if (_watchedClip is not null)
        {
            _watchedClip.PropertyChanged -= OnClipPropertyChanged;
        }

        ClipViewModel? clip = ViewModel.Current;
        _watchedClip = clip;
        NoPreview.Visibility = Visibility.Collapsed;
        PlayerElement.Visibility = Visibility.Collapsed;
        Timeline.Open(clip);
        PlayerElement.SetMediaPlayer(null);
        _playback.Open(clip);
        if (clip is not null)
        {
            clip.PropertyChanged += OnClipPropertyChanged;
            PlayerElement.SetMediaPlayer(_player.Player);
            FitVideo();
        }
    }

    private void OnClipPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ClipViewModel.Playhead) &&
            NoPreview.Visibility is Visibility.Visible &&
            sender is ClipViewModel clip)
        {
            NoPreviewTime.Text = TimeCode.Format(clip.Playhead);
        }
    }

    private void OnPlayerOpened(object? sender, EventArgs e)
    {
        if (ViewModel.Current is not { } clip)
        {
            return;
        }

        clip.HasPreview = _player.HasPicture;
        clip.HasPreviewSound = _player.HasSound && clip.Video.AudioStreams.Count > 0;
        ShowPreviewState(clip);
    }

    private void OnPlayerFailed(object? sender, EventArgs e)
    {
        if (ViewModel.Current is { } clip)
        {
            clip.HasPreview = false;
            clip.HasPreviewSound = false;
            ShowPreviewState(clip);
        }
    }

    private void ShowPreviewState(ClipViewModel clip)
    {
        PlayerElement.Visibility = clip.HasPreview ? Visibility.Visible : Visibility.Collapsed;
        NoPreview.Visibility = clip.HasPreview ? Visibility.Collapsed : Visibility.Visible;
        FitVideo();
        if (clip.HasPreview)
        {
            return;
        }

        string codec = clip.Video.PrimaryVideoStream?.Codec ?? string.Empty;
        string codecName = CodecNames.Format(codec);
        NoPreviewTime.Text = TimeCode.Format(clip.Playhead);
        NoPreviewText.Text = Loc.F(clip.HasPreviewSound ? "NoPreviewWithSound" : "NoPreviewSilent", codecName);

        // Страницы кодеков в Microsoft Store. Для остальных форматов ставить нечего.
        _codecStoreId = codec.ToLowerInvariant() switch
        {
            "hevc" => "9NMZLZ57R3T7",
            "av1" => "9MVZQVXJBQ9V",
            "vp9" or "vp8" => "9N4D0MSMP0PT",
            _ => null,
        };
        InstallCodecButton.Visibility = _codecStoreId is null ? Visibility.Collapsed : Visibility.Visible;
        InstallCodecButton.Content = Loc.F("InstallCodec", codecName);
    }

    // Размер задаётся точно по кадру: тогда вокруг видео видна подложка, а не чёрные поля плеера.
    private void FitVideo()
    {
        if (Stage.ActualWidth <= 0d || Stage.ActualHeight <= 0d)
        {
            return;
        }

        double width = Math.Min(Stage.ActualWidth, Stage.ActualHeight * _player.AspectRatio);
        PlayerElement.Width = Math.Floor(width);
        PlayerElement.Height = Math.Floor(width / _player.AspectRatio);
    }

    private void OnStageSizeChanged(object sender, SizeChangedEventArgs e) => FitVideo();

    private void OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        Timeline.StripHeight = e.NewSize.Height switch
        {
            < 740d => 72d,
            >= 900d => 96d,
            _ => 80d,
        };
        QueueLayout.SetAvailableWidth(e.NewSize.Width);
        Settings.MaxHeight = Math.Max(200d, e.NewSize.Height - 48d);
    }

    private void OnTitleBarSizeChanged(object sender, SizeChangedEventArgs e) => RefreshTitleBarRegions();

    // Система считает всю шапку ручкой для перетаскивания окна, поэтому кнопки в ней нужно исключить.
    private void RefreshTitleBarRegions()
    {
        if (XamlRoot is null)
        {
            return;
        }

        double scale = XamlRoot.RasterizationScale;
        CaptionButtonsColumn.Width = new GridLength(_appWindow.TitleBar.RightInset / scale);
        TitleBar.UpdateLayout();
        List<RectInt32> regions = [];
        foreach (FrameworkElement element in new FrameworkElement[] { DetailsButton, TitleBarActions })
        {
            if (element.ActualWidth > 0d && element.Visibility is Visibility.Visible)
            {
                Rect bounds = element.TransformToVisual(null)
                    .TransformBounds(new Rect(0d, 0d, element.ActualWidth, element.ActualHeight));
                regions.Add(new RectInt32(
                    (int)Math.Round(bounds.X * scale),
                    (int)Math.Round(bounds.Y * scale),
                    (int)Math.Round(bounds.Width * scale),
                    (int)Math.Round(bounds.Height * scale)));
            }
        }

        InputNonClientPointerSource.GetForWindowId(_appWindow.Id)
            .SetRegionRects(NonClientRegionKind.Passthrough, [.. regions]);
    }

    private void OnTimelineDragChanged(object? sender, TimelineTarget target)
    {
        EdgeNote.Visibility = target is TimelineTarget.Start or TimelineTarget.End && ViewModel.Current is { HasPreview: true }
            ? Visibility.Visible
            : Visibility.Collapsed;
        EdgeNoteText.Text = Loc.T(target is TimelineTarget.End ? "LastFrame" : "FirstFrame");
    }

    private void OnTimelineFocusReleased(object? sender, EventArgs e) => ReleaseFocus();

    // Клавиши таймлайна работают, пока фокус не на кнопке и не в поле, поэтому он возвращается самому окну.
    private void ReleaseFocus()
    {
        Focus(FocusState.Programmatic);
    }

    private void OnShortcutsChanged(object? sender, EventArgs e) => RefreshShortcutTips();

    private void RefreshShortcutTips()
    {
        TrimShortcutBindings bindings = _shortcuts.Current;
        Timeline.SetShortcutTips(
            ShortcutOption.FormatKey(bindings.PlayPause),
            ShortcutOption.FormatKey(bindings.SetStart),
            ShortcutOption.FormatKey(bindings.SetEnd));
    }

    private async void OnPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        ShortcutModifiers modifiers = ShortcutGestureMapper.GetPressedModifiers();
        if (IsDialogOpen)
        {
            if (Settings.ViewModel.IsRecording)
            {
                e.Handled = true;
                if (e.Key is VirtualKey.Escape)
                {
                    Settings.ViewModel.StopRecording();
                }
                else if (ShortcutGestureMapper.TryFromVirtualKey(e.Key, ShortcutModifiers.None, out ShortcutGesture recorded))
                {
                    await Settings.ViewModel.RecordAsync(recorded.Key);
                }
            }
            else if (e.Key is VirtualKey.Escape)
            {
                e.Handled = true;
                HideDialog();
            }

            return;
        }

        object? focused = FocusManager.GetFocusedElement(XamlRoot);
        if (modifiers is ShortcutModifiers.Control && e.Key is VirtualKey.O)
        {
            e.Handled = true;
            await ViewModel.OpenFileCommand.ExecuteAsync(null);
            return;
        }

        if (ViewModel.Current is not { } clip || focused is TextBox)
        {
            return;
        }

        e.Handled = HandleKey(clip, e.Key, modifiers, focused);
    }

    private bool HandleKey(ClipViewModel clip, VirtualKey key, ShortcutModifiers modifiers, object? focused)
    {
        bool isControl = modifiers.HasFlag(ShortcutModifiers.Control);
        if (isControl && key is VirtualKey.Z or VirtualKey.Y && isControl)
        {
            bool isRedo = key is VirtualKey.Y || modifiers.HasFlag(ShortcutModifiers.Shift);
            if ((isRedo ? clip.History.Redo(clip.Selection) : clip.History.Undo(clip.Selection)) is { } selection)
            {
                clip.Selection = selection;
            }

            return true;
        }

        if (key is VirtualKey.Left or VirtualKey.Right && !isControl && focused is not RadioButton)
        {
            double direction = key is VirtualKey.Left ? -1d : 1d;
            double step = modifiers.HasFlag(ShortcutModifiers.Shift) ? 1d : 1d / clip.FramesPerSecond;
            if (!Timeline.TryMoveFocusedHandle(direction * step))
            {
                _playback.Step(direction * step);
            }

            return true;
        }

        if (!ShortcutGestureMapper.TryFromVirtualKey(key, modifiers, out ShortcutGesture gesture))
        {
            return false;
        }

        // Пробел на кнопке нажимает кнопку, а не запускает видео.
        bool pressesControl = gesture.Key is ShortcutKey.Space && focused is Microsoft.UI.Xaml.Controls.Primitives.ButtonBase;
        switch (pressesControl ? null : _shortcuts.Current.Find(gesture))
        {
            case TrimShortcutAction.PlayPause:
                _playback.Toggle();
                return true;
            case TrimShortcutAction.SetStart:
                Timeline.SetStartHere();
                return true;
            case TrimShortcutAction.SetEnd:
                Timeline.SetEndHere();
                return true;
            case TrimShortcutAction.PlayBackward:
                _playback.PlayBackward();
                return true;
            case TrimShortcutAction.Stop:
                _playback.Stop();
                return true;
            case TrimShortcutAction.PlayForward:
                _playback.PlayForward();
                return true;
        }

        switch (gesture.Key)
        {
            case ShortcutKey.Plus when !isControl:
                Timeline.ZoomIn();
                return true;
            case ShortcutKey.Minus when !isControl:
                Timeline.ZoomOut();
                return true;
            default:
                return false;
        }
    }

    private void RefreshEmptyPanel()
    {
        bool isOpening = ViewModel.OpeningName is not null;
        bool hasError = ViewModel.OpenErrorTitle is not null;
        DropPreview.Visibility = _isDraggingFile ? Visibility.Visible : Visibility.Collapsed;
        OpeningText.Visibility = !_isDraggingFile && isOpening ? Visibility.Visible : Visibility.Collapsed;
        OpeningText.Text = Loc.F("OpeningTitle", ViewModel.OpeningName);
        bool showsError = !_isDraggingFile && !isOpening && hasError;
        if (showsError && OpenError.Visibility is Visibility.Collapsed)
        {
            Motion.Rise(OpenError);
        }

        OpenError.Visibility = showsError ? Visibility.Visible : Visibility.Collapsed;
        DropInvitation.Visibility = !_isDraggingFile && !isOpening && !hasError ? Visibility.Visible : Visibility.Collapsed;

        bool isClosed = _isDraggingFile || isOpening;
        LeftJaw.Translation = new System.Numerics.Vector3(isClosed ? 0f : -56f, 0f, 0f);
        RightJaw.Translation = new System.Numerics.Vector3(isClosed ? 0f : 56f, 0f, 0f);
        LeftJawActive.Opacity = isClosed ? 1d : 0d;
        RightJawActive.Opacity = isClosed ? 1d : 0d;
        DropBackground.Opacity = isClosed ? 1d : 0d;
    }

    private async void OnDragOver(object sender, DragEventArgs e)
    {
        bool accepts = e.DataView.Contains(StandardDataFormats.StorageItems) && !IsDialogOpen && !ViewModel.IsBusy;
        e.AcceptedOperation = accepts ? DataPackageOperation.Copy : DataPackageOperation.None;
        e.Handled = true;
        if (!accepts || _isDraggingFile)
        {
            return;
        }

        _isDraggingFile = true;
        DropName.Text = string.Empty;
        DropDetails.Text = string.Empty;
        DragOperationDeferral deferral = e.GetDeferral();
        try
        {
            DescribeDrop(await e.DataView.GetStorageItemsAsync());
        }
        catch (Exception)
        {
            // Имя файла здесь только подсказка: открыть его это не помешает.
        }
        finally
        {
            deferral.Complete();
        }

        RefreshEmptyPanel();
    }

    private void DescribeDrop(IReadOnlyList<IStorageItem> items)
    {
        string[] paths = items.OfType<StorageFile>().Select(static file => file.Path).ToArray();
        string[] videos = paths.Where(VideoFileSupport.IsSupportedPath).ToArray();
        if (videos.Length == 0)
        {
            DropName.Text = paths.Length > 0 ? Path.GetFileName(paths[0]) : string.Empty;
            DropDetails.Text = Loc.T("DropUnsupported");
            return;
        }

        long size = videos.Sum(static path => new FileInfo(path).Length);
        DropName.Text = videos.Length == 1 ? Path.GetFileName(videos[0]) : Loc.N("Files", videos.Length);
        DropDetails.Text = Loc.F("DropRelease", SizeText.Format(size));
    }

    private void OnDragLeave(object sender, DragEventArgs e)
    {
        _isDraggingFile = false;
        RefreshEmptyPanel();
    }

    private async void OnDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        _isDraggingFile = false;
        RefreshEmptyPanel();
        if (!e.DataView.Contains(StandardDataFormats.StorageItems) || IsDialogOpen)
        {
            return;
        }

        IReadOnlyList<IStorageItem> items = await e.DataView.GetStorageItemsAsync();
        string[] paths = items.OfType<StorageFile>().Select(static file => file.Path).ToArray();
        if (paths.Length > 0)
        {
            await ViewModel.OpenAsync(paths, append: true);
        }
    }

    private void OnTabClick(object sender, RoutedEventArgs e)
    {
        ViewModel.SelectClipCommand.Execute(((FrameworkElement)sender).Tag);
        ReleaseFocus();
    }

    private void OnTabRemoveClick(object sender, RoutedEventArgs e)
    {
        ViewModel.RemoveClipCommand.Execute(((FrameworkElement)sender).Tag);
        ReleaseFocus();
    }

    private async void OnInstallCodecClick(object sender, RoutedEventArgs e)
    {
        if (_codecStoreId is not null)
        {
            await Launcher.LaunchUriAsync(new Uri($"ms-windows-store://pdp/?ProductId={_codecStoreId}"));
        }
    }

    private void OnSettingsClick(object sender, RoutedEventArgs e) => OpenSettings();

    private void OnSettingsCloseRequested(object? sender, EventArgs e) => HideDialog();

    private void OnKeepOpenClick(object sender, RoutedEventArgs e) => HideDialog();

    private void OnCloseAfterSavingClick(object sender, RoutedEventArgs e)
    {
        ViewModel.CloseAfterSaving();
        HideDialog();
    }

    private async void OnAbortAndCloseClick(object sender, RoutedEventArgs e)
    {
        await ViewModel.StopSavingAsync();
        CloseConfirmed?.Invoke(this, EventArgs.Empty);
    }

    private void ShowDialog(FrameworkElement dialog)
    {
        _playback.Stop();
        if (!IsDialogOpen)
        {
            _focusBeforeDialog = FocusManager.GetFocusedElement(XamlRoot) as Control;
        }

        CloseDialog.Visibility = ReferenceEquals(dialog, CloseDialog) ? Visibility.Visible : Visibility.Collapsed;
        Settings.Visibility = ReferenceEquals(dialog, Settings) ? Visibility.Visible : Visibility.Collapsed;
        DialogLayer.Visibility = Visibility.Visible;
    }

    private void HideDialog()
    {
        Settings.ViewModel.StopRecording();
        DialogLayer.Visibility = Visibility.Collapsed;
        CloseDialog.Visibility = Visibility.Collapsed;
        Settings.Visibility = Visibility.Collapsed;
        if (_focusBeforeDialog is null || !_focusBeforeDialog.Focus(FocusState.Programmatic))
        {
            ReleaseFocus();
        }

        _focusBeforeDialog = null;
    }
}
