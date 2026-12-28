namespace Proofreader.Core;

/// <summary>檢查之後使用者可能又改過文件，套用前要重新找到正確位置；找不到就放棄，絕不亂改。</summary>
public static class TextLocator
{
    /// <returns>修改在 current 裡的位置；無法確定時為 -1。</returns>
    public static int Find(string current, string checkedText, TextEdit e)
    {
        if (current == checkedText) return e.Start;
        foreach (int context in new[] { 30, 12 })
        {
            int from = Math.Max(0, e.Start - context), end = e.Start + e.Old.Length, to = Math.Min(checkedText.Length, end + context);
            if (to - from - e.Old.Length < 6) return -1; // 前後文太少，無法確定
            string needle = checkedText[from..to];
            int best = -1;
            bool unique = true;
            for (int p = current.IndexOf(needle, StringComparison.Ordinal); p >= 0; p = current.IndexOf(needle, p + 1, StringComparison.Ordinal))
            {
                unique = best < 0;
                if (!unique) break;
                best = p;
            }
            if (best >= 0) return unique ? best + e.Start - from : -1;
        }
        return -1;
    }

    /// <summary>
    /// 把「純文字的第幾個字」換算成 Word 的字元位置。表格、欄位代碼會讓兩者不同，
    /// 因此用 textLength(pos)（從開頭到 pos 的文字長度，單調遞增）做二分搜尋。
    /// 回傳所有合理的位置，由呼叫端驗證內容後才使用。
    /// </summary>
    public static IEnumerable<int> Positions(int offset, int start, int end, Func<int, int> textLength)
    {
        int guess = start + offset;
        if (guess <= end && textLength(guess) == offset) yield return guess;

        int first = LowerBound(offset), last = LowerBound(offset + 1) - 1;
        if (first <= end && textLength(first) == offset)
        {
            if (first != guess) yield return first;
            if (last != guess && last != first) yield return last;
        }

        int LowerBound(int target)
        {
            int lo = start, hi = end + 1;
            while (lo < hi)
            {
                int mid = lo + (hi - lo) / 2;
                if (textLength(mid) >= target) hi = mid; else lo = mid + 1;
            }
            return lo;
        }
    }
}
