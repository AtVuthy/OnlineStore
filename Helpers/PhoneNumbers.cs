namespace OnlineStore.Helpers;

/// <summary>Phone numbers in the international form used for SMS and phone log-in, e.g. +85512345678.</summary>
public static class PhoneNumbers
{
    public const string Cambodia = "855";

    /// <summary>
    /// Turns what people type into +85512345678: "012 345 678", "012-345-678", "(012) 345678", "85512345678",
    /// "+855 12 345 678" and "00855…" all work. Numbers of other countries need their + code.
    /// Returns null when it isn't a phone number.
    /// </summary>
    public static string? Normalize(string? input, string defaultCountry = Cambodia)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        var s = input.Trim();
        var plus = s.StartsWith('+');
        var digits = new string(s.Where(char.IsAsciiDigit).ToArray());
        // Only digits, spaces and the usual separators are allowed.
        if (s.Any(c => !char.IsAsciiDigit(c) && c is not (' ' or '-' or '.' or '(' or ')' or '+'))) return null;
        if (s.LastIndexOf('+') > 0) return null;

        if (!plus && digits.StartsWith("00")) { digits = digits[2..]; plus = true; }
        if (!plus)
        {
            if (digits.StartsWith('0')) digits = defaultCountry + digits[1..];                     // 012 345 678
            else if (!digits.StartsWith(defaultCountry) || digits.Length < defaultCountry.Length + 8) digits = defaultCountry + digits;   // 12 345 678
        }
        if (digits.Length is < 8 or > 15 || digits.StartsWith('0')) return null;

        // Cambodia: 8 or 9 digits after +855, never starting with 0.
        if (digits.StartsWith(Cambodia))
        {
            var national = digits[Cambodia.Length..];
            if (national.StartsWith('0')) national = national[1..];                                // +855 012 345 678
            if (national.Length is < 8 or > 9) return null;
            digits = Cambodia + national;
        }
        return "+" + digits;
    }

    /// <summary>+85512345678 → 012 345 678 (Cambodian numbers in the way people write them; others unchanged).</summary>
    public static string Display(string e164)
    {
        if (!e164.StartsWith("+" + Cambodia)) return e164;
        var n = "0" + e164[(Cambodia.Length + 1)..];
        return $"{n[..3]} {n[3..6]} {n[6..]}";                                                    // 012 345 678 / 012 345 6789
    }

    /// <summary>+85512345678 → 012 *** 678, for "we sent a code to …".</summary>
    public static string Masked(string e164)
    {
        var d = Display(e164);
        return d.Length <= 7 ? d : d[..4] + new string('*', d.Length - 8) + d[^4..];
    }
}
