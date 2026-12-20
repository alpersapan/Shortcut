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

    // Curated 200-word clean ASCII everyday Turkish/international wordlist (easy to read aloud & type on any keyboard)
    private static readonly string[] PassphraseWords =
    [
        "ada", "akarsu", "akrep", "alev", "altin", "anfora", "ankara", "araba", "ari", "armut",
        "aslan", "atlas", "avlu", "ayna", "badem", "bahar", "bahce", "bakir", "balina", "balkon",
        "bambu", "banka", "baraj", "bardak", "bayrak", "bebek", "berber", "biber", "bilet", "bilgi",
        "bina", "biskuvi", "bocek", "boga", "boya", "bulut", "burc", "buzul", "cadir", "canta",
        "ceket", "ceviz", "cicek", "cilek", "cizgi", "corba", "dagci", "dalga", "damla", "defne",
        "defter", "demir", "deniz", "dere", "dergi", "deve", "diken", "doktor", "dolap", "duman",
        "dunya", "duvar", "ekmek", "eldiven", "elma", "elmas", "enerji", "erik", "esinti", "fener",
        "feribot", "fidan", "fil", "fincan", "firtina", "fistik", "fiyat", "form", "fular", "galaksi",
        "garaj", "gazete", "gece", "gemi", "geyik", "gitar", "gokkusagi", "golge", "gomlek", "gozluk",
        "gul", "gumus", "gunes", "halat", "hali", "hamak", "harita", "havuc", "hayal", "hedef",
        "heykel", "horoz", "hurma", "ibrik", "iklim", "ilkbahar", "imza", "incir", "inek", "iskele",
        "istasyon", "izci", "jilet", "kabak", "kabin", "kablo", "kafe", "kagit", "kahve", "kale",
        "kalem", "kalkan", "kamera", "kamp", "kanal", "kanat", "kapak", "kaplan", "kapi", "kar",
        "kargo", "karpuz", "kartal", "kasaba", "kask", "kavak", "kavun", "kayak", "kayik", "kedi",
        "kekik", "kemer", "keman", "kepi", "kervan", "kestane", "kilim", "kilit", "kiraz", "kitap",
        "klavye", "koala", "koltuk", "komur", "konak", "kopek", "kopru", "korfez", "korsan", "kova",
        "koyun", "kral", "kristal", "kukla", "kule", "kumsal", "kup", "kurabiye", "kurt", "kus",
        "kutu", "kutup", "kuzu", "lale", "lamba", "leopar", "leylek", "liman", "limon", "lokum",
        "maden", "magara", "makas", "makine", "mandal", "mango", "mantar", "marul", "masa", "maske",
        "mavi", "maymun", "mercan", "merdiven", "mevsim", "meyve", "misir", "moda", "motor", "muzik"
    ];

    public static string Generate(PasswordOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Normalize();

        if (options.UsePassphrase)
        {
            return GeneratePassphrase(options);
        }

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

    private static string GeneratePassphrase(PasswordOptions options)
    {
        var parts = new List<string>(options.WordCount + 1);
        var usedIndices = new HashSet<int>();

        for (int i = 0; i < options.WordCount; i++)
        {
            int wordIdx;
            do
            {
                wordIdx = RandomNumberGenerator.GetInt32(PassphraseWords.Length);
            }
            while (!usedIndices.Add(wordIdx) && usedIndices.Count < PassphraseWords.Length);

            string word = PassphraseWords[wordIdx];
            if (options.PassphraseCapitalize && word.Length > 0)
            {
                word = char.ToUpperInvariant(word[0]) + word[1..];
            }

            parts.Add(word);
        }

        if (options.PassphraseIncludeNumber)
        {
            int num = RandomNumberGenerator.GetInt32(10, 100);
            int insertPos = RandomNumberGenerator.GetInt32(parts.Count + 1);
            parts.Insert(insertPos, num.ToString());
        }

        return string.Join(options.PassphraseSeparator, parts);
    }

    public static PasswordStrengthResult EvaluateStrength(PasswordOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Normalize();

        double entropy;
        if (options.UsePassphrase)
        {
            entropy = options.WordCount * Math.Log2(PassphraseWords.Length);
            if (options.PassphraseIncludeNumber)
            {
                entropy += Math.Log2(90.0 * (options.WordCount + 1));
            }

            if (options.PassphraseCapitalize)
            {
                entropy += 1.5;
            }
        }
        else
        {
            int poolSize = BuildCharacterSets(options).Sum(set => set.Length);
            entropy = poolSize > 1
                ? options.Length * Math.Log2(poolSize)
                : 0;
        }

        double ratio = Math.Clamp(entropy / 100.0, 0.14, 1.0);

        return entropy switch
        {
            < 35 => new PasswordStrengthResult(PasswordStrengthLevel.Weak, entropy, ratio, "Zayıf"),
            < 52 => new PasswordStrengthResult(PasswordStrengthLevel.Medium, entropy, ratio, "Orta"),
            < 80 => new PasswordStrengthResult(PasswordStrengthLevel.Strong, entropy, ratio, "Güçlü"),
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
