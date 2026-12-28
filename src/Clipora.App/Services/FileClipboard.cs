using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;

namespace Clipora.App.Services;

public sealed class FileClipboard : IFileClipboard
{
    public async Task CopyAsync(IReadOnlyList<string> paths)
    {
        List<IStorageItem> files = [];
        foreach (string path in paths)
        {
            files.Add(await StorageFile.GetFileFromPathAsync(path));
        }

        DataPackage package = new() { RequestedOperation = DataPackageOperation.Copy };
        package.SetStorageItems(files, readOnly: true);
        Clipboard.SetContent(package);

        // Без этого скопированное исчезло бы вместе с закрытым окном.
        Clipboard.Flush();
    }
}
