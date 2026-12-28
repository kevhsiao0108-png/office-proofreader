namespace Proofreader.Core;

/// <summary>依設定組合所有檢查器。全程在本機執行，不使用網路。</summary>
public sealed class ProofEngine
{
    readonly Settings _settings;
    readonly Func<string, bool> _isUserWord;
    readonly List<IChecker> _checkers = [], _traditionalCheckers = [];
    readonly SentenceModel? _model;
    readonly List<string> _warnings = [];
    readonly object _gate = new(); // 背景判讀錯字時，畫面上仍可能同時重新檢查
    public IReadOnlyList<string> Warnings { get; private set; } = [];

    /// <summary>有語言模型時，中文錯字要等 <see cref="Check"/> 的 full 為 true 才會列出。</summary>
    public bool HasModel => _model is not null;

    /// <param name="model">離線語言模型；null 代表只用詞庫判斷中文錯字。</param>
    public ProofEngine(Settings settings, SentenceModel? model = null)
    {
        _settings = settings;
        _model = settings.CheckChinese && settings.UseModel ? model : null;
        var words = settings.Dictionary.ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (settings.CheckChinese) { _traditionalCheckers.Add(new PhraseChecker(words.Contains)); _traditionalCheckers.Add(new ChineseTypoChecker(words.Contains)); }
        if (settings.CheckTerms || settings.CheckContextTerms) _traditionalCheckers.Add(new TermChecker(settings.CheckTerms, settings.CheckContextTerms));
        if (settings.CheckEnglish) _checkers.Add(new EnglishSpellChecker(words.Contains));
        if (settings.CheckSimplified) _checkers.Add(new SimplifiedChecker());
        _isUserWord = words.Contains;
        _checkers.Add(new CustomRuleChecker(settings.CustomRules, _warnings.Add));
    }

    /// <param name="full">false 時先不跑語言模型，也不列出要等模型確認的中文錯字，立刻就有結果。</param>
    public List<Issue> Check(string text, bool full = true, IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        // 中文檢查一律先把簡體字逐字換成繁體（字數不變，位置不會跑掉），「软件」「軟件」才會用同一套規則
        string traditional = SimplifiedChecker.ToTraditional(text);
        var chinese = _traditionalCheckers.SelectMany(c => c.Check(traditional)).ToList();
        if (_model is not null)
        {
            var found = chinese.Where(i => i.Kind == IssueKind.Typo).ToList();
            chinese.RemoveAll(i => i.Kind == IssueKind.Typo);
            chinese.AddRange(full ? _model.Review(traditional, found, _settings.Dictionary, progress, cancel) : found.Where(i => i.Priority > 10));
        }
        lock (_gate) return Combine(text, chinese);
    }

    List<Issue> Combine(string text, List<Issue> chinese)
    {
        _warnings.Clear();
        var mask = CharUtil.ProtectedMask(text);
        var typos = _checkers.SelectMany(c => c.Check(text))
            .Concat(chinese.Select(i => i with { Original = text.Substring(i.Start, i.Length) }))
            .Where(i => i.Kind != IssueKind.Term || !_isUserWord(i.Original)).ToList();
        var rules = BuiltInRules.All.Where(_settings.IsOn).SelectMany(r => r.Run(text, mask));

        // 錯字與用語互相重疊時只留優先度高的；格式規則另計，可以跟錯字同時存在
        var result = new List<Issue>();
        var taken = new bool[text.Length];
        foreach (var i in typos.OrderByDescending(i => i.Priority).ThenBy(i => i.Start))
        {
            if (taken.AsSpan(i.Start, i.Length).Contains(true)) continue;
            taken.AsSpan(i.Start, i.Length).Fill(true);
            result.Add(i);
        }
        result.AddRange(rules);
        Warnings = _warnings.ToArray();
        return result.OrderBy(i => i.Start).ThenBy(i => i.Length).ToList();
    }
}
