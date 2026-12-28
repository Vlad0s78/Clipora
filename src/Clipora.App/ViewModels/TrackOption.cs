using CommunityToolkit.Mvvm.ComponentModel;

namespace Clipora.App.ViewModels;

public sealed partial class TrackOption : ObservableObject
{
    public required string Name { get; init; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; } = true;
}
