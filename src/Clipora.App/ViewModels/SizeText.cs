using Clipora.App.Localization;
using Clipora.Core;

namespace Clipora.App.ViewModels;

internal static class SizeText
{
    public static string Format(long bytes)
    {
        FileSizeText text = FileSizeText.Create(bytes, Loc.Culture);
        return WithUnit(text);
    }

    // Единица пишется один раз, если она общая: «300 → 24 МБ».
    public static string FormatChange(long before, long after)
    {
        FileSizeText first = FileSizeText.Create(before, Loc.Culture);
        FileSizeText second = FileSizeText.Create(after, Loc.Culture);
        return Loc.F("SavedChange", first.Unit == second.Unit ? first.Number : WithUnit(first), WithUnit(second));
    }

    private static string WithUnit(FileSizeText text)
    {
        return text.Unit is FileSizeUnit.Gigabytes
            ? Loc.F("Gigabytes", text.Number)
            : Loc.F("Megabytes", text.Number);
    }
}
