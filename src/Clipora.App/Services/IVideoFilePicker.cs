namespace Clipora.App.Services;

public interface IVideoFilePicker
{
    Task<IReadOnlyList<string>> PickAsync();
}
