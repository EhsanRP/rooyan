namespace RooyanEventHandler.Domain.ValueObjects;

/// <summary>
/// Immutable phone-number value object with normalization logic used for
/// per-bot uniqueness of <c>Person.PhoneNumberNormalized</c> (spec §5.2).
/// </summary>
/// <remarks>
/// Normalization converts Persian/Arabic digits to Latin digits and strips
/// separators (space, dash, parenthesis) so that "۰۹۱۲ ۳۴۵-۶۷۸۹" and
/// "09123456789" collide correctly. Country-code forms (+98 / 0098) are folded
/// to the leading-zero local form.
/// </remarks>
public readonly record struct PhoneNumber
{
    /// <summary>The raw text exactly as entered by the user (display only).</summary>
    public string Raw { get; }

    /// <summary>Normalized digits-only form used for uniqueness and matching.</summary>
    public string Normalized { get; }

    private PhoneNumber(string raw, string normalized)
    {
        Raw = raw;
        Normalized = normalized;
    }

    /// <summary>
    /// Creates a <see cref="PhoneNumber"/> from arbitrary user input.
    /// </summary>
    /// <param name="input">Raw user-entered phone text.</param>
    /// <returns>The parsed value object.</returns>
    /// <exception cref="ArgumentException">Thrown when no digits remain after normalization.</exception>
    public static PhoneNumber Parse(string input)
    {
        var normalized = Normalize(input);
        if (normalized.Length == 0)
        {
            throw new ArgumentException("Phone number contains no digits.", nameof(input));
        }

        return new PhoneNumber(input.Trim(), normalized);
    }

    /// <summary>
    /// Attempts to parse user input without throwing.
    /// </summary>
    /// <param name="input">Raw user-entered phone text.</param>
    /// <param name="result">The parsed value object when successful.</param>
    /// <returns><c>true</c> when parsing succeeded.</returns>
    public static bool TryParse(string? input, out PhoneNumber result)
    {
        result = default;
        if (string.IsNullOrWhiteSpace(input))
        {
            return false;
        }

        var normalized = Normalize(input);
        if (normalized.Length == 0)
        {
            return false;
        }

        result = new PhoneNumber(input!.Trim(), normalized);
        return true;
    }

    /// <summary>
    /// Pure normalization function: Persian→Latin digits, separator removal,
    /// international prefix folding to Iranian local form.
    /// </summary>
    /// <param name="input">Arbitrary input text.</param>
    /// <returns>Digit-only normalized string (possibly empty).</returns>
    public static string Normalize(string input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return string.Empty;
        }

        var chars = input.Select(MapChar)
                         .Where(char.IsAsciiDigit)
                         .ToArray();
        var digits = new string(chars);

        // Fold international prefixes to local form: +98 / 0098 -> 0
        if (digits.StartsWith("98") && digits.Length >= 12)
        {
            digits = "0" + digits[2..];
        }
        else if (digits.StartsWith("0098"))
        {
            digits = "0" + digits[4..];
        }

        return digits;
    }

    /// <summary>Maps a single character: Persian/Arabic-Indic digits to ASCII, everything else unchanged.</summary>
    private static char MapChar(char c) => c switch
    {
        '۰' or '٠' => '0',
        '۱' or '١' => '1',
        '۲' or '٢' => '2',
        '۳' or '٣' => '3',
        '۴' or '٤' => '4',
        '۵' or '٥' => '5',
        '۶' or '٦' => '6',
        '۷' or '٧' => '7',
        '۸' or '٨' => '8',
        '۹' or '٩' => '9',
        _ => c
    };

    /// <inheritdoc />
    public override string ToString() => Raw;
}
