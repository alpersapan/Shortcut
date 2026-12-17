using System.Security.Cryptography;

namespace Shortcut.Tools.PasswordGenerator;

public enum PasswordStrengthLevel
{
    Weak,
    Medium,
    Strong,
    VeryStrong
}

public sealed record PasswordStrengthResult(
    PasswordStrengthLevel Level,
    double EntropyBits,
    double FillRatio,
    string Label);

public static class PasswordGeneratorService
{
    private const string UppercaseChars = "ABCDEFGHIJKLMNOPQRSTUVWXYZ";
    private const string LowercaseChars = "abcdefghijklmnopqrstuvwxyz";
    private const string DigitChars = "0123456789";
    private const string SymbolChars = "!@#$%^&*()-_=+[]{};:,.?";
    private const string AmbiguousChars = "0Oo1lI|";

    public static string Generate(PasswordOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Normalize();

        List<string> activeSets = BuildCharacterSets(options);
        string combinedPool = string.Concat(activeSets);

        char[] result = new char[options.Length];
        int index = 0;

        // Guarantee at least one character from each enabled character group.
        foreach (string charSet in activeSets)
        {
            if (index >= result.Length)
            {
                break;
            }

            result[index++] = charSet[RandomNumberGenerator.GetInt32(charSet.Length)];
        }

        // Fill remaining characters uniformly from the full pool.
        while (index < result.Length)
        {
            result[index++] = combinedPool[RandomNumberGenerator.GetInt32(combinedPool.Length)];
        }

        // Cryptographically secure Fisher-Yates shuffle.
        for (int i = result.Length - 1; i > 0; i--)
        {
            int swapIndex = RandomNumberGenerator.GetInt32(i + 1);
            (result[i], result[swapIndex]) = (result[swapIndex], result[i]);
        }

        return new string(result);
    }

    public static PasswordStrengthResult EvaluateStrength(PasswordOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Normalize();

        int poolSize = BuildCharacterSets(options).Sum(set => set.Length);
        double entropy = poolSize > 1
            ? options.Length * Math.Log2(poolSize)
            : 0;

        double ratio = Math.Clamp(entropy / 110.0, 0.12, 1.0);

        return entropy switch
        {
            < 45 => new PasswordStrengthResult(PasswordStrengthLevel.Weak, entropy, ratio, "Zayıf"),
            < 65 => new PasswordStrengthResult(PasswordStrengthLevel.Medium, entropy, ratio, "Orta"),
            < 90 => new PasswordStrengthResult(PasswordStrengthLevel.Strong, entropy, ratio, "Güçlü"),
            _ => new PasswordStrengthResult(PasswordStrengthLevel.VeryStrong, entropy, ratio, "Çok Güçlü")
        };
    }

    private static List<string> BuildCharacterSets(PasswordOptions options)
    {
        var sets = new List<string>(4);

        if (options.IncludeUppercase)
        {
            sets.Add(FilterAmbiguous(UppercaseChars, options.ExcludeAmbiguous));
        }

        if (options.IncludeLowercase)
        {
            sets.Add(FilterAmbiguous(LowercaseChars, options.ExcludeAmbiguous));
        }

        if (options.IncludeDigits)
        {
            sets.Add(FilterAmbiguous(DigitChars, options.ExcludeAmbiguous));
        }

        if (options.IncludeSymbols)
        {
            sets.Add(FilterAmbiguous(SymbolChars, options.ExcludeAmbiguous));
        }

        if (sets.Count == 0)
        {
            sets.Add(LowercaseChars);
        }

        return sets;
    }

    private static string FilterAmbiguous(string source, bool excludeAmbiguous)
    {
        if (!excludeAmbiguous)
        {
            return source;
        }

        return new string(source.Where(c => !AmbiguousChars.Contains(c)).ToArray());
    }
}

