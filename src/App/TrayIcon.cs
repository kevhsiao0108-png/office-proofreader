using System.Diagnostics;
using System.Windows;
using Forms = System.Windows.Forms;

namespace Proofreader.App;

/// <summary>工作列右下角的圖示。就算側邊按鈕看不到，也能從這裡檢查文件、找回按鈕或結束程式。</summary>
public sealed class TrayIcon : IDisposable
{
    readonly Forms.NotifyIcon _icon;

    /// <summary>照系統匣的實際大小取圖，小尺寸才會用到筆畫簡化的版本。</summary>
    static System.Drawing.Icon LoadIcon()
    {
        using var s = System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/app.ico")).Stream;
        return new(s, Forms.SystemInformation.SmallIconSize);
    }

    public TrayIcon(BubbleWindow bubble)
    {
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("檢查目前的文件", null, async (_, _) => await bubble.CheckAsync());
        menu.Items.Add("找回側邊的「校」按鈕", null, (_, _) => bubble.Reveal(reset: false));
        var side = new Forms.ToolStripMenuItem("「校」按鈕停靠位置");
        side.DropDownItems.Add("（讀取中）");
        menu.Opening += (_, _) =>
        {
            side.DropDownItems.Clear();
            foreach (var (label, dock, current) in bubble.DockChoices())
                side.DropDownItems.Add(new Forms.ToolStripMenuItem(label, null, (_, _) => { bubble.DockTo(dock); bubble.Reveal(); }) { Checked = current });
        };
        menu.Items.Add(side);
        menu.Items.Add("設定與自訂規則…", null, (_, _) => bubble.OpenSettings());
        menu.Items.Add("複製診斷資訊", null, (_, _) =>
        {
            string info = bubble.Diagnostics();
            try { Clipboard.SetText(info); MessageBox.Show("已複製，可以直接貼給開發者。內容只有螢幕與視窗位置，沒有文件內容：\n\n" + info, "文字校對"); }
            catch { MessageBox.Show(info, "文字校對"); }
        });
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("結束文字校對", null, (_, _) => Application.Current.Shutdown());

        _icon = new Forms.NotifyIcon
        {
            Text = "文字校對：按一下檢查目前的文件",
            Icon = LoadIcon(),
            ContextMenuStrip = menu,
            Visible = true
        };
        _icon.MouseClick += async (_, e) => { if (e.Button == Forms.MouseButtons.Left) await bubble.CheckAsync(); };
        _icon.ShowBalloonTip(5000, "文字校對已啟動", "「校」按鈕在螢幕側邊。找不到時，點這個圖示也能檢查文件。", Forms.ToolTipIcon.Info);
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
    }
}
