using System.Globalization;
using Clipora.Core;
using Microsoft.Windows.ApplicationModel.Resources;

namespace Clipora.App.Localization;

/// <summary>
/// Тексты интерфейса. Язык меняется на ходу: после смены достаточно заново создать представление.
/// </summary>
public static class Loc
{
    private static readonly ResourceManager Manager = new();
    private static readonly ResourceMap Map = Manager.MainResourceMap.GetSubtree("Resources");
    private static ResourceContext s_context = Manager.CreateResourceContext();

    public static CultureInfo Culture { get; private set; } = CultureInfo.CurrentUICulture;

    public static void SetLanguage(string language)
    {
        ResourceContext context = Manager.CreateResourceContext();
        context.QualifierValues["Language"] = language;
        s_context = context;
        Culture = CultureInfo.GetCultureInfo(language);
        CultureInfo.DefaultThreadCurrentCulture = Culture;
        CultureInfo.DefaultThreadCurrentUICulture = Culture;
        CultureInfo.CurrentCulture = Culture;
        CultureInfo.CurrentUICulture = Culture;
    }

    public static string T(string key)
    {
        return Map.TryGetValue(key, s_context)?.ValueAsString ?? key;
    }

    public static string F(string key, params object?[] arguments)
    {
        return string.Format(Culture, T(key), arguments);
    }

    /// <summary>
    /// Берёт форму «один», «несколько» или «много»: 1 файл, 2 файла, 5 файлов.
    /// </summary>
    public static string N(string key, int count)
    {
        return F($"{key}{PluralRules.Select(Culture.TwoLetterISOLanguageName, count)}", count);
    }
}
