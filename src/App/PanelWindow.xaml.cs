using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Proofreader.Core;

namespace Proofreader.App;

public partial class PanelWindow : Window
{
    readonly OfficeWorker _worker;
    readonly Func<(ScreenArea Screen, DockPosition Dock)?> _anchor;
    IDocumentSource? _source;
    ReviewSession? _session;
    SettingsWindow? _settings;
    bool _busy, _judgeFailed;
    CancellationTokenSource? _judging;
    Func<Task>? _undo;
    List<CardItem> _cards = [];
    int _selected;
    readonly Dictionary<string, int> _shown = []; // 每張合併卡片目前列出幾處

    /// <summary>檢查完且沒有任何問題；側邊標籤會顯示打勾。</summary>
    public bool Clean { get; private set; }
    public event Action? CleanChanged;

    public event Action? RecheckRequested;

    public PanelWindow(OfficeWorker worker, Func<(ScreenArea Screen, DockPosition Dock)?> anchor)
    {
        _anchor = anchor;
        InitializeComponent();
        _worker = worker;
        SourceInitialized += (_, _) => Native.MakeNonActivating(this);
        IsVisibleChanged += (_, _) => { if (!IsVisible) SetClean(false); };
    }

    void Place()
    {
        if (IsVisible) return;
        Show();
        Dock();
    }

    /// <summary>按鈕換邊時，開著的面板跟著移過去。</summary>
    public void Follow() { if (IsVisible) Dock(); }

    /// <summary>貼在「校」按鈕旁邊，跟按鈕在同一個螢幕。</summary>
    void Dock()
    {
        if (_anchor() is not { } a) return;
        nint h = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        var work = a.Screen.Work;
        Native.Move(h, work.Left, work.Top); // 先移到該螢幕，縮放比例才正確
        double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        int width = (int)(Width * scale), height = (int)Math.Min(660 * scale, work.Height * 0.85), gap = (int)(56 * scale);
        Root.MaxHeight = height / scale - 2; // 高度跟著內容，上緣固定，變高變矮時標題列不會移動
        Native.Move(h, a.Dock.Right ? work.Right - width - gap : work.Left + gap, work.Top + (work.Height - height) / 2);
    }

    public async Task StartAsync(IDocumentSource source)
    {
        var engine = await App.CreateEngineAsync();
        var session = await Task.Run(() => new ReviewSession(source.Text, engine));
        (_source, _session) = (source, session);
        _shown.Clear();
        _selected = 0;
        Say("");
        Tabs.SelectedIndex = 0;
        Refresh(top: true);
        Place();
        await JudgeAsync();
    }

    /// <summary>用語和規則已經先顯示，錯字由語言模型在背景看完再補上。</summary>
    async Task JudgeAsync()
    {
        _judging?.Cancel();
        _judgeFailed = false;
        if (_session is not { Pending: true } session) return;
        var cancel = _judging = new CancellationTokenSource();
        ShowProgress(0);
        try
        {
            await session.JudgeAsync(new Progress<double>(p => { if (_judging == cancel) ShowProgress(p); }), cancel.Token);
            if (_session != session) return;
        }
        catch (OperationCanceledException) { return; }
        catch (Exception e) { _judgeFailed = true; Say("判讀錯字時發生問題，這次只列出用語和規則。（" + e.Message + "）"); }
        finally { if (_judging == cancel) _judging = null; }
        if (_session == session) Refresh();
    }

    void ShowProgress(double p)
    {
        JudgeBar.Value = p;
        JudgeText.Text = $"正在判讀錯字… {p:P0}";
    }

    public void ShowMessage(string text)
    {
        _judging?.Cancel();
        (_source, _session) = (null, null);
        SourceName.Text = "";
        Heading.Visibility = Visibility.Visible;
        Say("");
        Tabs.Visibility = NoticeBox.Visibility = Judging.Visibility = ApplyRules.Visibility = Visibility.Collapsed;
        List.ItemsSource = _cards = [];
        ShowEmpty(text, "", tick: false);
        SetClean(false);
        Place();
    }

    static Visibility Shown(bool on) => on ? Visibility.Visible : Visibility.Collapsed;

    void ShowEmpty(string title, string text, bool tick, string? next = null)
    {
        Empty.Visibility = Visibility.Visible;
        Tick.Visibility = Shown(tick);
        EmptyTitle.Text = title;
        EmptyText.Text = text;
        EmptyText.Visibility = Shown(text != "");
        NextTab.Content = next;
        NextTab.Visibility = Shown(next is not null);
    }

    void SetClean(bool clean)
    {
        if (Clean == clean) return;
        Clean = clean;
        CleanChanged?.Invoke();
    }

    /// <summary>下方的訊息；undo 不是 null 時可以復原。</summary>
    void Say(string text, Func<Task>? undo = null)
    {
        _undo = undo;
        ToastText.Text = text;
        Toast.Visibility = Shown(text != "");
        UndoButton.Visibility = Shown(undo is not null);
        if (text != "") UIElementAutomationPeer.FromElement(ToastText)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    static string KindName(IssueKind kind) => kind switch { IssueKind.Typo => "錯字", IssueKind.Term => "用語", _ => "規則" };

    void Refresh(bool top = false)
    {
        if (_source is not { } source || _session is not { } session) return;
        var kind = (IssueKind)Tabs.SelectedIndex;
        int[] counts = [0, 0, 0];
        foreach (var i in session.Issues) counts[(int)i.Kind]++;
        bool judging = session.Pending && !_judgeFailed;

        Tabs.Visibility = Visibility.Visible;
        Heading.Visibility = Visibility.Collapsed;
        TypoTab.Header = "錯字 " + (judging ? "…" : counts[0]);
        TermTab.Header = $"用語 {counts[1]}";
        RuleTab.Header = $"規則 {counts[2]}";
        SourceName.Text = source.Name;

        var model = App.Settings is { UseModel: true, CheckChinese: true } && App.Model is { IsCompletedSuccessfully: true } m ? m.Result : default((SentenceModel? Model, string? Error)?);
        bool missing = model is { Model: null, Error: null };
        Notice.Text = string.Join("\n", new[] { source.Notice, model?.Error }.Concat(session.Warnings).Append(missing ? "找不到語言模型，目前先用一般檢查，可能漏掉較多錯字。" : null).Where(s => s is not null));
        if (missing != (ModelHelp.Parent is not null && ModelHelp.Inlines.Count > 0)) { ModelHelp.Inlines.Clear(); if (missing) ModelHelp.Inlines.Add("怎麼處理"); }
        NoticeBox.Visibility = Shown(Notice.Text != "");

        var cards = ReviewCard.Build(session.Issues, kind);
        string? open = _selected < _cards.Count ? _cards[_selected].Card.Key : null;
        _cards = cards.Select(c => c.IsGroup
            ? new GroupCard(c, session.Text, source.CanApply, _shown.TryGetValue(c.Key, out int shown) ? shown : kind != IssueKind.Rule ? 2 : 0)
            : (CardItem)new SingleCard(c, session.Text, source.CanApply)).ToList();
        // 改了別項時，原本展開的那項不變；展開的那項處理完，就換下一項
        int still = _cards.FindIndex(c => c.Card.Key == open);
        if (top) _selected = 0; else if (still >= 0) _selected = still;
        _selected = Math.Clamp(_selected, 0, Math.Max(0, _cards.Count - 1));
        if (kind == IssueKind.Rule) foreach (var g in _cards.OfType<GroupCard>()) g.IsSelected = g.Rows.Count > 0;
        else if (_cards.Count > 0) _cards[_selected].IsSelected = true;

        double offset = top ? 0 : Scroller(List)?.VerticalOffset ?? 0;
        List.ItemsSource = _cards;
        List.UpdateLayout();
        Scroller(List)?.ScrollToVerticalOffset(offset);

        bool here = judging && kind == IssueKind.Typo;
        Judging.Visibility = Shown(here);
        Judging.Margin = _cards.Count == 0 ? new(40, 40, 40, 32) : new(40, 16, 40, 12);
        JudgeHint.Visibility = Shown(counts[1] + counts[2] > 0);
        SetClean(!session.Pending && session.Issues.Count == 0 && IsVisible);

        if (_cards.Count > 0 || here) Empty.Visibility = Visibility.Collapsed;
        else if (judging || session.Issues.Count > 0)
        {
            int next = Enumerable.Range(1, 2).Select(k => ((int)kind + k) % 3).FirstOrDefault(k => counts[k] > 0, -1);
            ShowEmpty(kind == IssueKind.Typo && session.Pending ? "這次沒有完成錯字判讀" : $"沒有發現{KindName(kind)}{(kind == IssueKind.Typo ? "" : "問題")}", "", tick: !(kind == IssueKind.Typo && session.Pending),
                next < 0 ? null : $"看{KindName((IssueKind)next)}（{counts[next]}）");
            NextTab.Tag = next;
        }
        else ShowEmpty("沒有發現問題", "離線檢查無法抓到所有錯字，\n重要文件仍請自行看過一遍。", tick: true);

        int fixable = cards.Sum(c => c.Fixable);
        bool rules = kind == IssueKind.Rule && source.CanApply && fixable > 0;
        ApplyRules.Visibility = Shown(rules);
    }

    const int RowsPerPage = 20;

    void Select(CardItem card)
    {
        int at = _cards.IndexOf(card);
        if (at < 0 || at == _selected && card.IsSelected) return;
        if (_selected < _cards.Count) _cards[_selected].IsSelected = false;
        _selected = at;
        card.IsSelected = true;
    }

    static ScrollViewer? Scroller(DependencyObject o)
    {
        if (o is ScrollViewer s) return s;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++)
            if (Scroller(VisualTreeHelper.GetChild(o, i)) is { } found) return found;
        return null;
    }

    /// <summary>套用一批修改；一次只跑一批，失敗的會明確告知。</summary>
    async Task ApplyAsync(List<TextEdit> edits, Func<int, string> done, bool undoing = false)
    {
        if (_busy || _source is not { } source || _session is not { } session || edits.Count == 0) return;
        _busy = true;
        try
        {
            string text = session.Text;
            var results = await _worker.Run(() => source.Apply(edits, text));
            var applied = edits.Where((_, i) => results[i]).ToList();
            foreach (var e in applied) session.Commit(e);
            int failed = edits.Count - applied.Count;
            Say(failed == 0 ? done(applied.Count)
                : (applied.Count > 0 ? done(applied.Count) + $"，另外 {failed} 處沒有{(undoing ? "復原" : "改")}" : undoing ? "沒有復原" : "沒有修改") + "：文件內容已經改變，或該處無法編輯。請按「重新檢查」。",
                undoing || applied.Count == 0 ? null : () => ApplyAsync(ReviewSession.Inverse(applied), n => n == 1 ? "已復原" : $"已復原 {n} 處", undoing: true));
            await RecheckAsync(session);
        }
        catch (Exception e)
        {
            Say("無法修改文件，可能是唯讀，或 Office 正開著對話方塊。請處理後按「重新檢查」。（" + e.Message + "）");
        }
        finally { _busy = false; }
        if (_session == session) Refresh();
    }

    /// <summary>還在判讀時不重複跑語言模型，判讀完會自動看新的文字。</summary>
    async Task RecheckAsync(ReviewSession session)
    {
        bool full = _judging is null && !_judgeFailed;
        await Task.Run(() => session.Recheck(full));
    }

    static object? Data(object sender) => (sender as FrameworkElement)?.DataContext;

    async void OnApplyOption(object sender, RoutedEventArgs e) { if (Data(sender) is FixOption o) await ApplyOptionAsync(o); }

    void OnOthers(object sender, RoutedEventArgs e)
    {
        if (Data(sender) is not CardItem card) return;
        var menu = new ContextMenu { PlacementTarget = (UIElement)sender, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom, FontFamily = FontFamily, FontSize = 14 };
        foreach (var o in card.Others)
        {
            var item = new MenuItem { Header = new TextBlock { Text = o.Label }, ToolTip = o.Hint }; // 不用字串，避免底線被當成快速鍵
            item.Click += async (_, _) => await ApplyOptionAsync(o);
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    async Task ApplyOptionAsync(FixOption o)
    {
        if (_source is null || _session is not { } session) return;
        if (_source.CanApply) await ApplyAsync(session.BulkEdits(o.Issues, o.Value), n => o.Value is not null && n == 1 ? $"已改成「{o.Value}」" : o.Value is not null ? $"已把 {n} 處改成「{o.Value}」" : $"已修正 {n} 處");
        else if (o.Value is not null) Copy(o.Value);
    }

    async void OnApplyRow(object sender, RoutedEventArgs e)
    {
        if (Data(sender) is not RowItem { Issue: { Best: { } best } issue } || _source is null || _session is not { } session) return;
        if (_source.CanApply) await ApplyAsync(session.BulkEdits([issue]), _ => $"已改成「{best}」");
        else Copy(best);
    }

    void Copy(string text)
    {
        try { Clipboard.SetText(text); Say($"已複製「{text}」，請自行貼上"); }
        catch { Say("剪貼簿正被其他程式使用，請再按一次。"); }
    }

    async void OnApplyRules(object sender, RoutedEventArgs e)
    {
        if (_session is { } s) await ApplyAsync(s.BulkEdits(s.Issues.Where(i => i.Kind == IssueKind.Rule)), n => $"已修正 {n} 處");
    }

    async void OnUndo(object sender, RoutedEventArgs e)
    {
        if (_busy || _undo is not { } undo) return;
        _undo = null;
        await undo();
    }

    void OnIgnore(object sender, RoutedEventArgs e)
    {
        if (_busy || _session is not { } session) return;
        IReadOnlyList<Issue> issues = Data(sender) switch { RowItem r => [r.Issue], CardItem c => c.Card.Issues, _ => [] };
        if (issues.Count == 0) return;
        var keys = session.Ignore(issues);
        Say(issues.Count == 1 ? $"已忽略「{CardItem.Show(issues[0].Original)}」" : $"已忽略 {issues.Count} 處", async () =>
        {
            if (_session != session) return;
            _busy = true;
            try { session.Unignore(keys); await RecheckAsync(session); } finally { _busy = false; }
            Say("");
            if (_session == session) Refresh();
        });
        Refresh();
    }

    async void OnAddWord(object sender, RoutedEventArgs e)
    {
        if (_busy || Data(sender) is not CardItem item) return;
        string word = item.Card.Issues[0].Original;
        App.Settings.Dictionary.Add(word);
        App.Settings.Save(App.SettingsPath);
        Say($"已把「{word}」加入字典", async () =>
        {
            App.Settings.Dictionary.Remove(word);
            App.Settings.Save(App.SettingsPath);
            Say("");
            await ReloadRulesAsync();
        });
        await ReloadRulesAsync();
    }

    async Task ReloadRulesAsync()
    {
        if (_busy || _session is not { } session) return;
        _busy = true;
        _judging?.Cancel();
        try { var engine = await App.CreateEngineAsync(); await Task.Run(() => session.UseEngine(engine)); } finally { _busy = false; }
        if (_session != session) return;
        Refresh();
        await JudgeAsync();
    }

    async void OnLocate(object sender, MouseButtonEventArgs e)
    {
        var issue = Data(sender) switch { RowItem r => r.Issue, SingleCard c => c.Issue, _ => null };
        e.Handled = true;
        if (_busy || issue is null || _source is not { } source || _session is not { } session) return;
        string text = session.Text;
        try { await _worker.Run(() => source.Select(issue.Start, issue.Length, text)); }
        catch (Exception) { Say("無法在文件中選取這段文字。"); }
    }

    /// <summary>點一下展開說明，並在文件中選取。滑鼠只是經過時不展開，清單才不會跳動。</summary>
    void OnCardClick(object sender, MouseButtonEventArgs e)
    {
        if (e.Handled || Data(sender) is not CardItem c || c.Card.Kind == IssueKind.Rule) return;
        if (!c.IsSelected) _openedAt = DateTime.Now;
        Select(c);
        ((FrameworkElement)sender).BringIntoView();
        if (c is SingleCard) OnLocate(sender, e);
    }

    /// <summary>用 Tab 鍵移到的那項也展開；按著滑鼠時不展開，以免按鈕從游標下移開。</summary>
    void OnCardFocus(object sender, RoutedEventArgs e)
    {
        if (Mouse.LeftButton == MouseButtonState.Released && Data(sender) is CardItem c && c.Card.Kind != IssueKind.Rule) Select(c);
    }

    DateTime _openedAt;

    /// <summary>展開時版面會移動；連點兩下的第二下不算，以免誤按剛移到游標下的按鈕。</summary>
    void OnListDown(object sender, MouseButtonEventArgs e) => e.Handled = DateTime.Now - _openedAt < TimeSpan.FromMilliseconds(500);

    void OnHeadClick(object sender, MouseButtonEventArgs e) => OnToggle(sender, e);

    void OnToggle(object sender, RoutedEventArgs e)
    {
        if (Data(sender) is not GroupCard g) return;
        _shown[g.Card.Key] = g.Rows.Count > 0 ? 0 : RowsPerPage;
        Refresh();
    }

    void OnMore(object sender, RoutedEventArgs e)
    {
        if (Data(sender) is not GroupCard g) return;
        _shown[g.Card.Key] = g.Rows.Count + RowsPerPage;
        Refresh();
    }

    /// <summary>自己切換分頁，不讓面板搶走文件的輸入焦點。</summary>
    void OnTabClick(object sender, MouseButtonEventArgs e) { ((TabItem)sender).IsSelected = true; e.Handled = true; }
    void OnTabChanged(object sender, SelectionChangedEventArgs e) { if (e.Source != Tabs) return; if (_undo is null) Say(""); Refresh(top: true); }
    void OnNextTab(object sender, RoutedEventArgs e) { if (NextTab.Tag is int i and >= 0) Tabs.SelectedIndex = i; }

    void OnModelHelp(object sender, RoutedEventArgs e) => MessageBox.Show(this,
        $"語言模型會看整句文意找錯字。要啟用它：\n\n1. 取得 {SentenceModel.FileName}（和程式一起提供，約 77 MB）。\n2. 放在 OfficeProofreader.exe 同一個資料夾。\n3. 結束文字校對，再重新開啟。\n\n不想使用時，可以在「設定 → 內建檢查」關閉，就不會再提醒。", "文字校對");

    public void OpenSettings()
    {
        if (_settings is { } open) { open.Activate(); return; }
        _settings = new SettingsWindow();
        bool reopen = IsVisible;
        Hide(); // 面板永遠在最上層，會蓋住設定視窗
        _settings.Closed += async (_, _) =>
        {
            _settings = null;
            await ReloadRulesAsync();
            if (reopen) Show();
        };
        _settings.Show();
        _settings.Activate();
    }

    void OnSettings(object s, RoutedEventArgs e) => OpenSettings();
    void OnRecheck(object s, RoutedEventArgs e) => RecheckRequested?.Invoke();
    void OnClose(object s, RoutedEventArgs e) => Hide();
    void OnDrag(object s, MouseButtonEventArgs e) { if (e.LeftButton == MouseButtonState.Pressed) DragMove(); }
}
