namespace PrimeFone.Services;

/// <summary>Brazilian dialing rules for Nvoip, which expects numbers as 55 + DDD + number.</summary>
public static class NumberRules
{
    /// <summary>
    /// The number to send to Nvoip. With <paramref name="add55"/> on:
    /// "11987654321" → "5511987654321"; "011987654321" → "5511987654321";
    /// "005511…" → "5511…"; already "55…" with 12–13 digits, extensions (8 digits),
    /// service numbers (0800, 0300…) and codes with * or # stay as typed.
    /// </summary>
    public static string ForDialing(string typed, bool add55)
    {
        var raw = new string(typed.Where(c => char.IsDigit(c) || c == '*' || c == '#').ToArray());
        if (!add55 || raw.Length == 0 || raw.Contains('*') || raw.Contains('#')) return raw;

        if (raw.StartsWith("00")) return raw[2..];                       // international prefix typed out
        if (raw.StartsWith("0") && raw.Length >= 4 && raw[1..4] is "800" or "300" or "500" or "900")
            return raw;                                                   // 0800, 0300…
        if (raw.StartsWith("0") && raw.Length is 11 or 12) return "55" + raw[1..];   // 0 + DDD + number
        if (raw.StartsWith("55") && raw.Length is 12 or 13) return raw;  // already has 55
        if (raw.Length is 10 or 11) return "55" + raw;                    // DDD + number
        return raw;                                                       // extensions and anything else
    }

    /// <summary>Formats numbers for display: +55 (11) 98765-4321.</summary>
    public static string Pretty(string raw)
    {
        var d = new string(raw.Where(char.IsDigit).ToArray());
        if (d.Length != raw.Length) return raw;
        string cc = "";
        if (d.StartsWith("55") && d.Length is 12 or 13) { cc = "+55 "; d = d[2..]; }
        return d.Length switch
        {
            11 => $"{cc}({d[..2]}) {d[2..7]}-{d[7..]}",
            10 => $"{cc}({d[..2]}) {d[2..6]}-{d[6..]}",
            9 => $"{d[..5]}-{d[5..]}",
            _ => raw,
        };
    }
}
