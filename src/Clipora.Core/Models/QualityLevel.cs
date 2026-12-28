namespace Clipora.Core.Models;

/// <summary>
/// Quality steps offered to the user. Balanced is the default and therefore the zero value,
/// which keeps it out of the settings file.
/// </summary>
public enum QualityLevel
{
    Balanced = 0,
    Original,
    Smaller,
}
