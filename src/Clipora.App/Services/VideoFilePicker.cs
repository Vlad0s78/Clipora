using Clipora.Core;
using Windows.Storage;
using Windows.Storage.Pickers;

namespace Clipora.App.Services;

public sealed class VideoFilePicker : IVideoFilePicker
{
    public async Task<IReadOnlyList<string>> PickAsync()
    {
        FileOpenPicker picker = new() { SuggestedStartLocation = PickerLocationId.VideosLibrary };
        foreach (string extension in VideoFileSupport.Extensions)
        {
            picker.FileTypeFilter.Add(extension);
        }

        WinRT.Interop.InitializeWithWindow.Initialize(picker, App.WindowHandle);
        IReadOnlyList<StorageFile> files = await picker.PickMultipleFilesAsync();
        return files.Select(static file => file.Path).ToArray();
    }
}
