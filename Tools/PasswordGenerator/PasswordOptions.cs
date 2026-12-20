namespace Shortcut.Tools.PasswordGenerator;

public sealed class PasswordOptions
{
    public const int MinLength = 6;
    public const int MaxLength = 64;
    public const int MinWordCount = 3;
    public const int MaxWordCount = 6;

    public bool UsePassphrase { get; set; } = false;
    public int Length { get; set; } = 16;
    public bool IncludeUppercase { get; set; } = true;
    public bool IncludeLowercase { get; set; } = true;
    public bool IncludeDigits { get; set; } = true;
    public bool IncludeSymbols { get; set; } = true;
    public bool ExcludeAmbiguous { get; set; } = false;

    public int WordCount { get; set; } = 4;
    public string PassphraseSeparator { get; set; } = "-";
    public bool PassphraseIncludeNumber { get; set; } = true;
    public bool PassphraseCapitalize { get; set; } = false;

    public void Normalize()
    {
        Length = Math.Clamp(Length, MinLength, MaxLength);
        WordCount = Math.Clamp(WordCount, MinWordCount, MaxWordCount);

        if (PassphraseSeparator is not ("-" or "." or "_"))
        {
            PassphraseSeparator = "-";
        }

        if (!HasAnyCharacterSet())
        {
            IncludeLowercase = true;
        }
    }

    public bool HasAnyCharacterSet() =>
        IncludeUppercase || IncludeLowercase || IncludeDigits || IncludeSymbols;
}
