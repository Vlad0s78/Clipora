namespace Clipora.App.Services;

public interface IFileClipboard
{
    Task CopyAsync(IReadOnlyList<string> paths);
}
