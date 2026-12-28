namespace Proofreader.Core;

/// <summary>對文件的一次最小修改（只包含真正不同的字，保留其餘格式）。</summary>
public sealed record TextEdit(int Start, string Old, string New)
{
    public static TextEdit Minimal(int start, string oldText, string newText)
    {
        int max = Math.Min(oldText.Length, newText.Length), head = 0, tail = 0;
        while (head < max && oldText[head] == newText[head]) head++;
        while (tail < max - head && oldText[^(tail + 1)] == newText[^(tail + 1)]) tail++;
        return new(start + head, oldText[head..^tail], newText[head..^tail]);
    }
}

/// <summary>一次校對的狀態：目前文字、問題清單、已忽略的項目。</summary>
public sealed class ReviewSession
{
    const int KeyContext = 6;
    ProofEngine _engine;
    readonly HashSet<string> _ignored = [];

    public string Text { get; private set; }
    public List<Issue> Issues { get; private set; } = [];
    public IReadOnlyList<string> Warnings => _engine.Warnings;

    public ReviewSession(string text, ProofEngine engine) { Text = text; _engine = engine; Recheck(full: false); }

    /// <summary>語言模型還沒看過目前的文字。</summary>
    public bool Pending { get; private set; }

    public void UseEngine(ProofEngine engine) { _engine = engine; Recheck(full: false); }
    public void Ignore(Issue i) => Ignore([i]);

    /// <returns>交給 <see cref="Unignore"/> 就能取消。</returns>
    public IReadOnlyList<string> Ignore(IEnumerable<Issue> issues)
    {
        var list = issues.ToList();
        var keys = list.Select(Key).Where(_ignored.Add).ToList();
        Issues = Issues.Except(list).ToList();
        return keys;
    }

    /// <summary>取消忽略；之後要呼叫 <see cref="Recheck"/>。</summary>
    public void Unignore(IEnumerable<string> keys) => _ignored.ExceptWith(keys);

    /// <summary>文件已成功修改後呼叫，更新文字。批次修改時最後再 Recheck 一次。</summary>
    public void Commit(TextEdit e) => Text = string.Concat(Text.AsSpan(0, e.Start), e.New, Text.AsSpan(e.Start + e.Old.Length));

    /// <summary>重新檢查。有語言模型且 full 為 false 時，錯字要另外呼叫 <see cref="JudgeAsync"/>。</summary>
    public void Recheck(bool full = true)
    {
        Issues = Visible(_engine.Check(Text, full));
        Pending = !full && _engine.HasModel;
    }

    /// <summary>用語言模型在背景看完全文；期間文字若有改變就再看一次（看過的句子有暫存，很快）。</summary>
    public async Task JudgeAsync(IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        while (Pending)
        {
            var (text, engine) = (Text, _engine);
            var issues = await Task.Run(() => engine.Check(text, true, progress, cancel), cancel);
            cancel.ThrowIfCancellationRequested();
            if (text != Text || engine != _engine) continue;
            Issues = Visible(issues);
            Pending = false;
        }
    }

    List<Issue> Visible(List<Issue> issues) => issues.Where(i => !_ignored.Contains(Key(i))).ToList();

    /// <summary>一次套用多處的修改，由後往前排，前面的位置才不會跑掉。真正改到同一個字的留到下一輪。</summary>
    /// <param name="value">要改成哪個建議；null 代表第一個。</param>
    public List<TextEdit> BulkEdits(IEnumerable<Issue> issues, string? value = null)
    {
        var edits = new List<TextEdit>();
        int limit = int.MaxValue;
        // 同一個位置先取代、再插入，兩者才能並存
        foreach (var (e, _) in issues.Where(i => (value ?? i.Best) is not null)
            .Select(i => (Edit: TextEdit.Minimal(i.Start, i.Original, value ?? i.Best!), i.Priority))
            .OrderByDescending(x => x.Edit.Start).ThenByDescending(x => x.Edit.Old.Length > 0).ThenByDescending(x => x.Priority))
        {
            if (e.Start + e.Old.Length > limit || edits.Count > 0 && e.Old == "" && edits[^1].Old == "" && edits[^1].Start == e.Start) continue;
            edits.Add(e);
            limit = e.Start;
        }
        return edits;
    }

    /// <summary>
    /// 把剛套用的修改改回去。applied 是實際成功的修改，依套用順序（由後往前）排列。
    /// 傳回的位置以修改後的文字為準，同樣由後往前，其中一處失敗也不影響其他處。
    /// </summary>
    public static List<TextEdit> Inverse(IReadOnlyList<TextEdit> applied)
    {
        var result = new List<TextEdit>();
        int shift = 0;
        for (int i = applied.Count - 1; i >= 0; i--)
        {
            var e = applied[i];
            result.Insert(0, new(e.Start + shift, e.New, e.Old));
            shift += e.New.Length - e.Old.Length;
        }
        return result;
    }

    string Key(Issue i) =>
        $"{i.Category}|{i.Original}|{Text[Math.Max(0, i.Start - KeyContext)..i.Start]}|{Text[i.End..Math.Min(Text.Length, i.End + KeyContext)]}";
}
