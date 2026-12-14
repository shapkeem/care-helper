using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CareHelper.Goodeos;

namespace CareHelper.App;

/// <summary>신규 매칭 화면: 신규 어르신 이름·주소를 붙여 넣고 [찾기] → 어르신마다 후보 생활지원사 표.
/// 맞광에 배정하지 않는다 (읽기만).</summary>
public partial class MainWindow
{
    TextBox MtText = null!, MtExcl = null!;
    TextBlock MtMsg = null!;
    StackPanel MtList = null!;
    RichTextBox MtLog = null!;
    Button MtRunBtn = null!;

    void BuildMatch()
    {
        var page = PageMatch;
        page.Children.Clear();

        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        MtRunBtn = new Button { Style = (Style)FindResource("BtnPrimary"), Content = "찾기", VerticalAlignment = VerticalAlignment.Top };
        MtRunBtn.Click += (_, _) => MtRun();
        DockPanel.SetDock(MtRunBtn, Dock.Right);
        top.Children.Add(MtRunBtn);
        top.Children.Add(new TextBlock { Text = "신규 매칭", FontSize = 22, FontWeight = FontWeights.Bold });
        DockPanel.SetDock(top, Dock.Top);
        page.Children.Add(top);

        MtText = new TextBox { Height = 120, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap,
                               VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 0, 0, 6) };
        DockPanel.SetDock(MtText, Dock.Top);
        page.Children.Add(MtText);

        var ex = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        var exLabel = Label("제외", 12, fg: Res("Muted"));
        exLabel.Margin = new Thickness(2, 0, 8, 0);
        DockPanel.SetDock(exLabel, Dock.Left);
        ex.Children.Add(exLabel);
        MtExcl = new TextBox { Text = string.Join(", ", _api.MatchExclude()) };
        MtExcl.LostFocus += (_, _) => _api.MatchSaveExclude(MtExclList());
        ex.Children.Add(MtExcl);
        DockPanel.SetDock(ex, Dock.Top);
        page.Children.Add(ex);

        MtMsg = new TextBlock { FontSize = 12, Foreground = Res("Muted"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 0, 0, 8) };
        DockPanel.SetDock(MtMsg, Dock.Top);
        page.Children.Add(MtMsg);

        MtLog = new RichTextBox { Style = (Style)FindResource("LogBox"), Height = 72, Margin = new Thickness(0, 8, 0, 0) };
        DockPanel.SetDock(MtLog, Dock.Bottom);
        page.Children.Add(MtLog);

        MtList = new StackPanel();
        page.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = MtList });
    }

    List<string> MtExclList() =>
        MtExcl.Text.Split(new[] { ',', '，', ' ', '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).Distinct().ToList();

    void MtSet(string text, bool err = false)
    {
        MtMsg.Text = text;
        MtMsg.Foreground = err ? Res("Danger") : Res("Muted");
    }

    void MtRun()
    {
        _api.MatchSaveExclude(MtExclList());
        var err = _api.MatchRun(MtText.Text);
        if (err != null)
        {
            MtSet(err, true);
            return;
        }
        MtRunBtn.IsEnabled = false;
        MtList.Children.Clear();
        LogAdd(MtLog, $"---- {DateTime.Now:HH:mm} 찾기", Res("Muted"));
        MtSet("찾는 중...");
    }

    void MtDone(MatchDoneEv ev)
    {
        MtRunBtn.IsEnabled = true;
        if (ev.Error != null)
        {
            MtSet(ev.Error, true);
            return;
        }
        MtSet("");
        MtList.Children.Clear();
        foreach (var r in ev.Results) MtList.Children.Add(MtCard(r));
    }

    static readonly string[] MtHeads = { "", "지원사", "담당", "가까운 집", "300m 담당", "300m 방문", "150m 방문", "근처 간 날", "자주 간 요일", "일찍 끝남", "" };

    Border MtCard(MatchResult r)
    {
        var sp = new StackPanel();
        var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        head.Children.Add(Label(r.New.Name, 15, bold: true));
        var addr = Label(r.New.Addr, 12, fg: Res("Muted"));
        addr.Margin = new Thickness(10, 0, 0, 0);
        head.Children.Add(addr);
        sp.Children.Add(head);

        if (r.Already != null)
            sp.Children.Add(Label($"이미 맞광에 {r.Already} 담당", 13, bold: true, fg: Res("Primary")));
        else if (r.Error != null)
            sp.Children.Add(Label(r.Error, 13, fg: Res("Danger"), wrap: true));
        else if (r.Rows.Count == 0)
            sp.Children.Add(Label("가까운 지원사를 찾지 못했어요.", 13, fg: Res("Danger")));
        else
        {
            var g = new Grid();
            foreach (var _ in MtHeads) g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition());
            for (int c = 0; c < MtHeads.Length; c++) MtCell(g, 0, c, Label(MtHeads[c], 12, fg: Res("Muted")));
            int row = 1;
            foreach (var m in r.Rows)
            {
                g.RowDefinitions.Add(new RowDefinition());
                var first = m.Rank == 1;
                var mark = Label(first ? "추천" : m.Rank.ToString(), 12, bold: first, fg: first ? Res("Primary") : Res("Muted"));
                MtCell(g, row, 0, mark);
                MtCell(g, row, 1, Label(m.Worker, 13, bold: first));
                MtCell(g, row, 2, Label($"{m.Count}명", 13));
                MtCell(g, row, 3, Label(m.NearSec > 0 ? $"{m.Nearest}m · {Math.Max(1, (int)Math.Round(m.NearSec / 60.0))}분" : $"{m.Nearest}m", 13));
                MtCell(g, row, 4, Label($"{m.Within300}명", 13));
                MtCell(g, row, 5, Label($"{m.Trips300}회", 13));
                MtCell(g, row, 6, Label($"{m.Trips150}회", 13));
                MtCell(g, row, 7, Label($"{m.NearDays}일", 13));
                MtCell(g, row, 8, Label(m.Dows, 13));
                MtCell(g, row, 9, Label($"{m.EarlyDays}일", 13));
                var walk = new Button { Style = (Style)FindResource("BtnTiny"), Content = "길 보기" };
                var url = Matching.WalkUrl(r.X!.Value, r.Y!.Value, m.NearX, m.NearY);
                walk.Click += (_, _) =>
                {
                    try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
                    catch (Exception e) { LogAdd(MtLog, $"카카오맵을 열지 못했어요: {e.Message}", Res("Danger")); }
                };
                MtCell(g, row, 10, walk);
                row++;
            }
            sp.Children.Add(g);
        }
        return new Border { Style = (Style)FindResource("CardBorder"), Child = sp, Margin = new Thickness(0, 0, 0, 10) };
    }

    static void MtCell(Grid g, int row, int col, FrameworkElement e)
    {
        e.Margin = new Thickness(col == 0 ? 0 : 11, 4, 0, 4);
        e.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetRow(e, row);
        Grid.SetColumn(e, col);
        g.Children.Add(e);
    }
}
