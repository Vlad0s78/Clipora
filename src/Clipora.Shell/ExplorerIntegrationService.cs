namespace Clipora.Shell;

public sealed class ExplorerIntegrationService : IExplorerIntegrationService
{
    private const string RussianLanguage = "ru-RU";
    private const string OpenKeyName = "Clipora.Open";

    // Пункт «Сжать» был в версии 0.2.0 и раньше. Он больше не создаётся, но удалять его нужно по-прежнему.
    private const string LegacyCompressKeyName = "Clipora.Compress";

    // Несколько выделенных файлов открываются по одному и собираются в очередь уже запущенной программы.
    private const string SelectionModel = "Document";
    private static readonly string[] SupportedExtensions = [".mp4", ".mkv", ".mov", ".avi", ".webm"];

    private readonly ICurrentUserRegistry _registry;

    public ExplorerIntegrationService()
        : this(new CurrentUserRegistry())
    {
    }

    public ExplorerIntegrationService(ICurrentUserRegistry registry)
    {
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
    }

    public bool IsEnabled(string executablePath)
    {
        string normalizedExecutablePath = NormalizeExecutablePath(executablePath);
        foreach (string extension in SupportedExtensions)
        {
            if (!HasExpectedCommand(extension, normalizedExecutablePath))
            {
                return false;
            }
        }

        return true;
    }

    public void SetEnabled(bool enabled, string executablePath, string language)
    {
        if (!enabled)
        {
            Unregister();
            return;
        }

        string normalizedExecutablePath = NormalizeExecutablePath(executablePath);
        string label = string.Equals(language, RussianLanguage, StringComparison.OrdinalIgnoreCase)
            ? "Обрезать в Clipora"
            : "Trim in Clipora";

        try
        {
            foreach (string extension in SupportedExtensions)
            {
                RegisterCommand(extension, label, normalizedExecutablePath);
                _registry.DeleteSubKeyTree(GetOwnedKeyPath(extension, LegacyCompressKeyName));
            }
        }
        catch
        {
            Unregister();
            throw;
        }
    }

    private void RegisterCommand(string extension, string label, string executablePath)
    {
        string keyPath = GetOwnedKeyPath(extension, OpenKeyName);
        _registry.SetString(keyPath, valueName: null, label);
        _registry.SetString(keyPath, "Icon", $"{Quote(executablePath)},0");
        _registry.SetString(keyPath, "MultiSelectModel", SelectionModel);
        _registry.SetString($"{keyPath}\\command", valueName: null, BuildCommand(executablePath));
    }

    private bool HasExpectedCommand(string extension, string executablePath)
    {
        return string.Equals(
            _registry.GetString($"{GetOwnedKeyPath(extension, OpenKeyName)}\\command", valueName: null),
            BuildCommand(executablePath),
            StringComparison.Ordinal);
    }

    private void Unregister()
    {
        foreach (string extension in SupportedExtensions)
        {
            _registry.DeleteSubKeyTree(GetOwnedKeyPath(extension, OpenKeyName));
            _registry.DeleteSubKeyTree(GetOwnedKeyPath(extension, LegacyCompressKeyName));
        }
    }

    private static string GetOwnedKeyPath(string extension, string keyName)
    {
        return $"Software\\Classes\\SystemFileAssociations\\{extension}\\shell\\{keyName}";
    }

    private static string NormalizeExecutablePath(string executablePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executablePath);
        string fullPath = Path.GetFullPath(executablePath);
        if (!string.Equals(Path.GetExtension(fullPath), ".exe", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Clipora executable path must point to an .exe file.", nameof(executablePath));
        }

        return fullPath;
    }

    private static string Quote(string value)
    {
        return $"\"{value}\"";
    }

    private static string BuildCommand(string executablePath)
    {
        return $"{Quote(executablePath)} \"%1\"";
    }
}
