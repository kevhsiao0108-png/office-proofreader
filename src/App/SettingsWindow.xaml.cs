using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Proofreader.Core;

namespace Proofreader.App;

public partial class SettingsWindow : Window
{
    const string Filter = "文字校對規則 (*.json)|*.json";
    readonly Dictionary<string, CheckBox> _boxes = [];
    ObservableCollection<CustomRule> _rules = [];

    public SettingsWindow()
    {
        InitializeComponent();
        AddCheck("zh", "中文錯字", "因該 → 應該");
        AddCheck("model", "用離線語言模型看整句判斷錯字", "請在確認一次 → 請再確認一次。需要模型檔 zh-model.onnx；電腦較慢時可以關閉");
        AddCheck("en", "英文拼字（美式）", "recieve → receive");
        AddCheck("term", $"中國用語（詞表共 {TermChecker.Count} 條）", "視頻 → 影片，默認 → 預設");
        AddCheck("context", "兩岸意思不同、要看上下文的詞", "質量 → 品質，項目 → 專案");
        AddCheck("simplified", "簡體字", "请确认 → 請確認");
        foreach (var r in BuiltInRules.All) AddCheck(r.Id, r.Name, r.Example);
        Bind(App.Settings);
    }

    void AddCheck(string id, string name, string example)
    {
        var text = new StackPanel { Margin = new Thickness(6, 0, 0, 12) };
        text.Children.Add(new TextBlock { Text = name });
        text.Children.Add(new TextBlock { Text = example, FontSize = 12.5, Foreground = (System.Windows.Media.Brush)FindResource("Muted") });
        Checks.Children.Add(_boxes[id] = new CheckBox { Content = text });
    }

    void Bind(Settings s)
    {
        // 編輯的是副本，按「儲存」才生效
        var copy = Settings.FromJson(s.ToJson());
        _boxes["zh"].IsChecked = copy.CheckChinese;
        _boxes["model"].IsChecked = copy.UseModel;
        _boxes["en"].IsChecked = copy.CheckEnglish;
        _boxes["term"].IsChecked = copy.CheckTerms;
        _boxes["context"].IsChecked = copy.CheckContextTerms;
        _boxes["simplified"].IsChecked = copy.CheckSimplified;
        foreach (var r in BuiltInRules.All) _boxes[r.Id].IsChecked = copy.IsOn(r);
        Rules.ItemsSource = _rules = new ObservableCollection<CustomRule>(copy.CustomRules);
        Words.Text = string.Join(Environment.NewLine, copy.Dictionary);
    }

    Settings? Collect()
    {
        Rules.CommitEdit(DataGridEditingUnit.Row, true);
        var rules = _rules.Where(r => r.Find != "" || r.Replace != "" || r.Note != "").ToList();
        if (rules.Select(r => r.Validate()).FirstOrDefault(e => e is not null) is { } error)
        {
            MessageBox.Show(this, error, "規則需要修正");
            return null;
        }
        return new Settings
        {
            CheckChinese = _boxes["zh"].IsChecked == true,
            UseModel = _boxes["model"].IsChecked == true,
            CheckEnglish = _boxes["en"].IsChecked == true,
            CheckTerms = _boxes["term"].IsChecked == true,
            CheckContextTerms = _boxes["context"].IsChecked == true,
            CheckSimplified = _boxes["simplified"].IsChecked == true,
            BuiltIn = BuiltInRules.All.ToDictionary(r => r.Id, r => _boxes[r.Id].IsChecked == true),
            CustomRules = rules,
            Dictionary = Words.Text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct().ToList()
        };
    }

    void OnSave(object s, RoutedEventArgs e)
    {
        if (Collect() is not { } settings) return;
        try { settings.Save(App.SettingsPath); if (App.Model.IsCompleted) File.Delete(App.ModelGuard); }
        catch (Exception ex) { MessageBox.Show(this, "無法儲存：" + ex.Message, "文字校對"); return; }
        App.Settings = settings;
        Close();
    }

    void OnCancel(object s, RoutedEventArgs e) => Close();

    void OnExport(object s, RoutedEventArgs e)
    {
        if (Collect() is not { } settings) return;
        var dialog = new SaveFileDialog { Filter = Filter, FileName = "校對規則.json" };
        if (dialog.ShowDialog(this) != true) return;
        try { settings.Save(dialog.FileName); }
        catch (Exception ex) { MessageBox.Show(this, "無法匯出：" + ex.Message, "文字校對"); }
    }

    void OnImport(object s, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = Filter };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            var imported = Settings.FromJson(File.ReadAllText(dialog.FileName));
            if (MessageBox.Show(this, $"匯入 {imported.CustomRules.Count} 條自訂規則，並取代目前畫面上的設定？按「儲存」後才會生效。",
                    "匯入規則", MessageBoxButton.OKCancel) == MessageBoxResult.OK) Bind(imported);
        }
        catch (Exception ex) { MessageBox.Show(this, "這個檔案不是有效的規則檔：" + ex.Message, "文字校對"); }
    }
}
