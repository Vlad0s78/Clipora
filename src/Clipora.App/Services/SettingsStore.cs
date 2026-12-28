using Clipora.Core.Interfaces;
using Clipora.Core.Models;

namespace Clipora.App.Services;

/// <summary>
/// Текущие настройки в памяти. Изменения применяются по очереди, поэтому ни одно не затирает другое.
/// </summary>
public sealed class SettingsStore(ISettingsService service)
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    public AppSettings Current { get; private set; } = new();

    public string? InvalidFileBackupPath => service.InvalidFileBackupPath;

    public async Task LoadAsync()
    {
        Current = await service.LoadAsync(CancellationToken.None);
    }

    public async Task UpdateAsync(Func<AppSettings, AppSettings> change)
    {
        await _gate.WaitAsync();
        try
        {
            AppSettings updated = change(Current);
            if (updated == Current)
            {
                return;
            }

            await service.SaveAsync(updated, CancellationToken.None);
            Current = updated;
        }
        finally
        {
            _gate.Release();
        }
    }

    // Окно закрывается сразу после записи, поэтому ждать её приходится здесь.
    public void UpdateBeforeExit(Func<AppSettings, AppSettings> change)
    {
        AppSettings updated = change(Current);
        Task.Run(() => service.SaveAsync(updated, CancellationToken.None)).GetAwaiter().GetResult();
        Current = updated;
    }
}
