using System.ComponentModel;
using System.Numerics;
using Clipora.App.Controls;
using Clipora.App.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

namespace Clipora.App.Views;

public sealed partial class SavePanel : UserControl
{
    private bool _hasKeyboardFocus;

    public SavePanel()
    {
        ViewModel = App.GetService<WorkspaceViewModel>();
        InitializeComponent();
        Loaded += (_, _) => ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        Unloaded += (_, _) => ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
        ActualThemeChanged += (_, _) => DrawScale();
        GotFocus += (_, _) => RefreshKeyboardFocus();
        LostFocus += (_, _) => DispatcherQueue.TryEnqueue(RefreshKeyboardFocus);

        // Щелчок мышью не переносит фокус сам: иначе следующий пробел нажал бы кнопку вместо запуска видео.
        AddHandler(PointerPressedEvent, new PointerEventHandler((_, _) => _hasKeyboardFocus = false), handledEventsToo: true);
    }

    public WorkspaceViewModel ViewModel { get; }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(WorkspaceViewModel.Phase) && _hasKeyboardFocus && !ViewModel.IsSetup)
        {
            DispatcherQueue.TryEnqueue(FocusMainAction);
        }

        switch (e.PropertyName)
        {
            case nameof(WorkspaceViewModel.QualityIndex):
                PlaceKnob();
                break;
            case nameof(WorkspaceViewModel.Phase) when ViewModel.IsDone:
                Motion.Rise(DonePanel);
                break;
            case nameof(WorkspaceViewModel.Phase) when ViewModel.IsFailed:
                Motion.Rise(FailedPanel);
                break;
        }
    }

    // Нажатая кнопка исчезает вместе с прежним состоянием, и без этого фокус уходил бы из панели.
    private void FocusMainAction()
    {
        Button button = ViewModel.IsBusy ? CancelButton
            : ViewModel.IsDone ? ShowInFolderButton
            : RetryButton;

        // Невидимая кнопка фокус не принимает, а новое состояние ещё не попало в разметку.
        UpdateLayout();
        button.Focus(FocusState.Keyboard);
    }

    private void RefreshKeyboardFocus()
    {
        _hasKeyboardFocus = XamlRoot is not null &&
            FocusManager.GetFocusedElement(XamlRoot) is Control { FocusState: FocusState.Keyboard } control &&
            IsInside(control);
    }

    private bool IsInside(DependencyObject? element)
    {
        while (element is not null && !ReferenceEquals(element, this))
        {
            element = VisualTreeHelper.GetParent(element);
        }

        return element is not null;
    }

    private void OnQualityChecked(object sender, RoutedEventArgs e)
    {
        ViewModel.QualityIndex = int.Parse((string)((RadioButton)sender).Tag, System.Globalization.CultureInfo.InvariantCulture);
    }

    private void OnFaderSizeChanged(object sender, SizeChangedEventArgs e)
    {
        DrawScale();
        PlaceKnob();
    }

    private void PlaceKnob()
    {
        FaderKnob.Translation = new Vector3((float)GetStepX(ViewModel.QualityIndex), 0f, 0f);
    }

    private double GetStepX(double step)
    {
        return Fader.ActualWidth * (step + 0.5d) / 3d;
    }

    // Шкала с рисками: длинные у положений, короткие посередине между ними.
    private void DrawScale()
    {
        FaderScale.Children.Clear();
        for (double step = 0d; step <= 2d; step += 0.5d)
        {
            double half = step % 1d == 0d ? 6d : 3d;
            AddLine(GetStepX(step), 16d - half, GetStepX(step), 16d + half);
        }

        AddLine(GetStepX(0d), 16d, GetStepX(2d), 16d);
    }

    private void AddLine(double x1, double y1, double x2, double y2)
    {
        FaderScale.Children.Add(new Line
        {
            X1 = x1,
            Y1 = y1,
            X2 = x2,
            Y2 = y2,
            Style = (Style)Application.Current.Resources["ScaleLineStyle"],
        });
    }
}
