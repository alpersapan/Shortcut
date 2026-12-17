namespace Shortcut.Tools.PasswordGenerator;

public sealed class PasswordOptions
{
    public const int MinLength = 6;
    public const int MaxLength = 64;

    public int Length { get; set; } = 16;
    public bool IncludeUppercase { get; set; } = true;
    public bool IncludeLowercase { get; set; } = true;
    public bool IncludeDigits { get; set; } = true;
    public bool IncludeSymbols { get; set; } = true;
    public bool ExcludeAmbiguous { get; set; } = false;

    public void Normalize()
    {
        Length = Math.Clamp(Length, MinLength, MaxLength);

        if (!HasAnyCharacterSet())
        {
            IncludeLowercase = true;
        }
    }

    public bool HasAnyCharacterSet() =>
        IncludeUppercase || IncludeLowercase || IncludeDigits || IncludeSymbols;
}

