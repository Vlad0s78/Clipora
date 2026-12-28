using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Clipora.Core.Tests;

/// <summary>
/// Проверяет словари интерфейса прямо в исходниках: у приложения нет своего тестового проекта.
/// </summary>
public sealed partial class LocalizationTests
{
    private static readonly string AppDirectory = FindAppDirectory();

    [Fact]
    public void Languages_HaveSameKeysAndPlaceholders()
    {
        Dictionary<string, string> russian = ReadStrings("ru-RU");
        Dictionary<string, string> english = ReadStrings("en-US");

        Assert.Equal(russian.Keys.Order(), english.Keys.Order());
        foreach ((string key, string text) in russian)
        {
            Assert.True(
                Placeholders(text).SequenceEqual(Placeholders(english[key])),
                $"Подстановки различаются: {key}");
        }
    }

    [Fact]
    public void EveryUsedKeyExists()
    {
        HashSet<string> keys = [.. ReadStrings("ru-RU").Keys];
        foreach (string path in Directory.EnumerateFiles(AppDirectory, "*.*", SearchOption.AllDirectories)
                     .Where(static path => path.EndsWith(".xaml", StringComparison.Ordinal) ||
                         path.EndsWith(".cs", StringComparison.Ordinal))
                     .Where(static path => !path.Contains(@"\obj\", StringComparison.Ordinal) &&
                         !path.Contains(@"\bin\", StringComparison.Ordinal)))
        {
            string source = File.ReadAllText(path);
            foreach (Match match in KeyUsage().Matches(source))
            {
                string key = match.Groups["key"].Value;
                bool exists = match.Groups["method"].Value is "N"
                    ? keys.Contains($"{key}One") && keys.Contains($"{key}Few") && keys.Contains($"{key}Many")
                    : keys.Contains(key);
                Assert.True(exists, $"{Path.GetFileName(path)}: нет текста «{key}»");
            }
        }
    }

    [Theory]
    [InlineData("ru", 1, PluralForm.One)]
    [InlineData("ru", 21, PluralForm.One)]
    [InlineData("ru", 3, PluralForm.Few)]
    [InlineData("ru", 5, PluralForm.Many)]
    [InlineData("ru", 12, PluralForm.Many)]
    [InlineData("ru", 0, PluralForm.Many)]
    [InlineData("en", 1, PluralForm.One)]
    [InlineData("en", 2, PluralForm.Many)]
    public void PluralRules_FollowLanguage(string language, int count, PluralForm expected)
    {
        Assert.Equal(expected, PluralRules.Select(language, count));
    }

    private static Dictionary<string, string> ReadStrings(string language)
    {
        return XDocument.Load(Path.Combine(AppDirectory, "Strings", language, "Resources.resw"))
            .Root!
            .Elements("data")
            .ToDictionary(
                static element => element.Attribute("name")!.Value,
                static element => element.Element("value")!.Value,
                StringComparer.Ordinal);
    }

    private static IEnumerable<string> Placeholders(string text)
    {
        return PlaceholderPattern().Matches(text).Select(static match => match.Value).Distinct().Order();
    }

    private static string FindAppDirectory()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null)
        {
            string candidate = Path.Combine(directory.FullName, "src", "Clipora.App");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException("The application sources were not found above the test output directory.");
    }

    [GeneratedRegex("""Loc\.(?<method>[TFN])\(["'](?<key>\w+)["']""")]
    private static partial Regex KeyUsage();

    [GeneratedRegex(@"\{\d")]
    private static partial Regex PlaceholderPattern();
}
