namespace Clipora.Core;

public enum PluralForm
{
    One,
    Few,
    Many,
}

public static class PluralRules
{
    public static PluralForm Select(string language, int count)
    {
        int value = Math.Abs(count);
        if (!string.Equals(language, "ru", StringComparison.OrdinalIgnoreCase))
        {
            return value == 1 ? PluralForm.One : PluralForm.Many;
        }

        int lastTwo = value % 100;
        return lastTwo is >= 11 and <= 14
            ? PluralForm.Many
            : (value % 10) switch
            {
                1 => PluralForm.One,
                >= 2 and <= 4 => PluralForm.Few,
                _ => PluralForm.Many,
            };
    }
}
