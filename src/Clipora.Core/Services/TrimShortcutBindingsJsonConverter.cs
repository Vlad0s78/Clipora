using System.Text.Json;
using System.Text.Json.Serialization;
using Clipora.Core.Models;

namespace Clipora.Core.Services;

/// <summary>
/// Reads shortcuts leniently: anything malformed falls back to the default set instead of failing the settings file.
/// </summary>
internal sealed class TrimShortcutBindingsJsonConverter : JsonConverter<TrimShortcutBindings>
{
    private static readonly TrimShortcutAction[] Actions = Enum.GetValues<TrimShortcutAction>();

    public override bool HandleNull => true;

    public override TrimShortcutBindings Read(
        ref Utf8JsonReader reader,
        Type typeToConvert,
        JsonSerializerOptions options)
    {
        using JsonDocument document = JsonDocument.ParseValue(ref reader);
        if (document.RootElement.ValueKind is not JsonValueKind.Object)
        {
            return TrimShortcutBindings.Default;
        }

        Dictionary<TrimShortcutAction, ShortcutGesture> gestures = [];
        foreach (JsonProperty property in document.RootElement.EnumerateObject())
        {
            if (!TryGetAction(property.Name, out TrimShortcutAction action) ||
                !TryReadGesture(property.Value, out ShortcutGesture gesture) ||
                !gestures.TryAdd(action, gesture))
            {
                return TrimShortcutBindings.Default;
            }
        }

        return TrimShortcutPolicy.Complete(gestures);
    }

    // Команды, которых прежние версии не знают, пишутся, только если пользователь их изменил.
    public override void Write(
        Utf8JsonWriter writer,
        TrimShortcutBindings value,
        JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        foreach (TrimShortcutAction action in Actions)
        {
            ShortcutGesture gesture = value.Get(action);
            if (action > TrimShortcutAction.SetEnd && gesture == TrimShortcutBindings.Default.Get(action))
            {
                continue;
            }

            writer.WriteStartObject(JsonNamingPolicy.CamelCase.ConvertName(action.ToString()));
            writer.WriteString("key", gesture.Key.ToString());
            writer.WriteString("modifiers", gesture.Modifiers.ToString());
            writer.WriteEndObject();
        }

        writer.WriteEndObject();
    }

    private static bool TryGetAction(string name, out TrimShortcutAction action)
    {
        return Enum.TryParse(name, ignoreCase: true, out action) && Enum.IsDefined(action);
    }

    private static bool TryReadGesture(JsonElement element, out ShortcutGesture gesture)
    {
        gesture = default;
        if (element.ValueKind is not JsonValueKind.Object)
        {
            return false;
        }

        ShortcutKey? key = null;
        ShortcutModifiers? modifiers = null;
        foreach (JsonProperty property in element.EnumerateObject())
        {
            string? text = property.Value.ValueKind is JsonValueKind.String ? property.Value.GetString() : null;
            if (property.Name.Equals("key", StringComparison.OrdinalIgnoreCase) &&
                key is null &&
                ShortcutGesture.TryParse(text, out ShortcutGesture parsed) &&
                parsed.Modifiers is ShortcutModifiers.None)
            {
                key = parsed.Key;
            }
            else if (property.Name.Equals("modifiers", StringComparison.OrdinalIgnoreCase) &&
                modifiers is null &&
                Enum.TryParse(text, ignoreCase: true, out ShortcutModifiers parsedModifiers))
            {
                modifiers = parsedModifiers;
            }
            else
            {
                return false;
            }
        }

        if (key is null)
        {
            return false;
        }

        gesture = new ShortcutGesture(key.Value, modifiers ?? ShortcutModifiers.None);
        return true;
    }
}
