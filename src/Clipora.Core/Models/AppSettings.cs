using System.Text.Json.Serialization;

namespace Clipora.Core.Models;

public sealed record AppSettings
{
    public string? Language { get; init; }

    public OutputMode OutputMode { get; init; } = OutputMode.SameFolder;

    public string? CustomOutputFolder { get; init; }

    public bool ExplorerIntegration { get; init; }

    public bool ShowTechnicalLog { get; init; }

    public TrimShortcutBindings TrimShortcuts { get; init; } = TrimShortcutBindings.Default;

    public WindowLayout? WindowLayout { get; init; }

    // Новые поля пишутся, только когда отличаются от обычных: прежние версии считают файл с ними повреждённым.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public QualityLevel Quality { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsSnappingDisabled { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsPreviewMuted { get; init; }
}
