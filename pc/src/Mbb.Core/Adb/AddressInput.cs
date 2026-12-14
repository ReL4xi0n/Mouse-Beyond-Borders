using System.Text.RegularExpressions;

namespace Mbb.Core.Adb;

/// <summary>
/// Reads what a person types from the phone's Wireless debugging screen. Separators are ignored, so
/// "10.5.201.186:37573", "10 5 201 186 37573" and "10,5,201,186:37573" all mean the same address.
/// </summary>
public static partial class AddressInput
{
    /// <summary>"IP:port", or null unless the text is exactly four IP numbers and a port.</summary>
    public static string? Address(string text)
    {
        var n = Numbers(text);
        return n.Count == 5 ? Format(n) : null;
    }

    /// <summary>
    /// The pairing address and its six-digit code, from one line ("10 5 201 186 35777 318798") or from the two
    /// fields of the pairing screen. Null unless both are complete.
    /// </summary>
    public static (string Address, string Code)? Pairing(string address, string code = "")
    {
        var n = Numbers($"{address} {code}");
        if (n.Count < 6) return null;
        var digits = string.Concat(n.Skip(5)); // "318 798" is still one code
        var host = Format(n);
        return host is not null && digits.Length == 6 ? (host, digits) : null;
    }

    private static List<string> Numbers(string text) => DigitRun().Matches(text).Select(m => m.Value).ToList();

    private static string? Format(List<string> n)
    {
        var ip = n.Take(4).Select(s => int.TryParse(s, out var v) && s.Length <= 3 ? v : -1).ToList();
        var port = int.TryParse(n[4], out var p) ? p : 0;
        return ip.All(v => v is >= 0 and <= 255) && port is > 0 and <= 65535 ? $"{string.Join('.', ip)}:{port}" : null;
    }

    [GeneratedRegex(@"\d+")]
    private static partial Regex DigitRun();
}
