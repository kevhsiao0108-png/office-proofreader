using System.Text.RegularExpressions;

namespace Proofreader.Core;

public static partial class CharUtil
{
    public static bool IsCjk(char c) => c is >= '\u4e00' and <= '\u9fff' or >= '\u3400' and <= '\u4dbf';
    public static bool IsLatin(char c) => char.IsAsciiLetter(c) || c is >= '\u00c0' and <= '\u024f';

    /// <summary>網址、電子郵件、檔案路徑、檔名：這些內容不套用拼字與標點規則。</summary>
    [GeneratedRegex(@"(?:https?://|www\.)[A-Za-z0-9\-._~:/?#\[\]@!$&'()*+,;=%]+|[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}|(?:[A-Za-z]:|\\)\\[^\s""<>|，。；]+|\b[A-Za-z0-9\-]+(?:\.[A-Za-z0-9\-]+)*\.(?:com|net|org|tw|gov|edu|io|docx?|xlsx?|pptx?|pdf|csv|txt|zip|png|jpe?g|exe|json|html?)\b(?:/[A-Za-z0-9\-._~/?#=%&+]*)?", RegexOptions.IgnoreCase)]
    private static partial Regex ProtectedPattern();

    public static bool[] ProtectedMask(string text)
    {
        var mask = new bool[text.Length];
        foreach (Match m in ProtectedPattern().Matches(text))
            Array.Fill(mask, true, m.Index, m.Length);
        return mask;
    }
}
