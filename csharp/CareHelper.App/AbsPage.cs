using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using CareHelper.Goodeos;

namespace CareHelper.App;

/// <summary>장기부재 확인 화면: 이름을 넣고 [불러오기] → 맞광 계약이력 장기부재 ↔ 시스템 서비스중지이력 ↔ 기간 중 실적.
/// 아무것도 저절로 고치지 않는다. 줄마다 [건너뛰기] 또는 고치기 단추 → 확인 창의 [진행]을 눌러야 한다.</summary>
public partial class MainWindow
{
    TextBox AbSearch = null!;
    TextBlock AbHint = null!, AbMsg = null!;
    WrapPanel AbNameWrap = null!;
    Border AbNameBox = null!;
    StackPanel AbList = null!;
    RichTextBox AbLog = null!;
    Button AbLoadBtn = null!, AbClearBtn = null!, AbScOpen = null!, AbGOpen = null!;
    readonly List<List<string>> _abOrder = new();
    readonly List<string> _abNames = new();
    readonly List<AbsReport> _abReports = new();
    readonly HashSet<(string Person, string Key)> _abSkipped = new();

    void BuildAbs()
    {
        var page = PageAbs;
        page.Children.Clear();

        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var btns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
        var sopen = AbScOpen = new Button { Style = (Style)FindResource("Btn"), Content = "s-care 열기", Margin = new Thickness(0, 0, 6, 0) };
        sopen.Click += SOpen_Click;
        AbGOpen = new Button { Style = (Style)FindResource("Btn"), Content = "맞광 열기", Margin = new Thickness(0, 0, 6, 0), Visibility = Visibility.Collapsed };
        AbGOpen.Click += GOpen_Click;
        AbLoadBtn = new Button { Style = (Style)FindResource("BtnPrimary"), Content = "불러오기" };
        AbLoadBtn.Click += (_, _) => AbLoad();
        btns.Children.Add(AbGOpen);
        btns.Children.Add(sopen);
        btns.Children.Add(AbLoadBtn);
        DockPanel.SetDock(btns, Dock.Right);
        top.Children.Add(btns);
        top.Children.Add(new TextBlock { Text = "장기부재 확인", FontSize = 22, FontWeight = FontWeights.Bold });
        DockPanel.SetDock(top, Dock.Top);
        page.Children.Add(top);

        // 이름 칸 (쉼표·엔터 → 칩)
        AbSearch = new TextBox { Style = (Style)FindResource("PlainBox"), MinWidth = 140, Margin = new Thickness(4, 0, 0, 0) };
        AbNameWrap = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        AbHint = new TextBlock { Text = "이름을 쉼표(,)로 나눠 여러 명 넣기", FontSize = 12, Foreground = B("#94A3B8"), Margin = new Thickness(7, 0, 0, 0),
                                 VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
        AbClearBtn = new Button { Style = (Style)FindResource("BtnTiny"), Content = "모두 지우기", VerticalAlignment = VerticalAlignment.Center,
                                  Margin = new Thickness(6, 0, 0, 0), Visibility = Visibility.Collapsed };
        AbClearBtn.Click += (_, _) =>
        {
            _abNames.Clear();
            AbSearch.Text = "";
            AbPaintNames();
            AbSearch.Focus();
        };
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.Children.Add(AbNameWrap);
        g.Children.Add(AbHint);
        Grid.SetColumn(AbClearBtn, 1);
        g.Children.Add(AbClearBtn);
        AbNameBox = new Border { Background = Brushes.White, BorderBrush = Res("Field"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10),
                                 Padding = new Thickness(5, 2, 5, 2), MinHeight = 34, Cursor = Cursors.IBeam, Child = g, Margin = new Thickness(0, 0, 0, 6) };
        AbSearch.TextChanged += (_, _) =>
        {
            var t = AbSearch.Text;
            if (t.Contains(',') || t.Contains('，'))
            {
                var parts = t.Split(',', '，');
                foreach (var part in parts[..^1]) AbAddName(part);
                AbSearch.Text = parts[^1].TrimStart();
                AbSearch.CaretIndex = AbSearch.Text.Length;
                return;
            }
            AbHint.Visibility = _abNames.Count == 0 && AbSearch.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            AbClearBtn.Visibility = _abNames.Count > 0 || AbSearch.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        };
        AbSearch.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                if (AbSearch.Text.Trim().Length == 0 && _abNames.Count > 0) AbLoad();
                else AbAddName(AbSearch.Text);
                AbSearch.Text = "";
                e.Handled = true;
            }
            else if (e.Key == Key.Back && AbSearch.Text.Length == 0 && _abNames.Count > 0)
            {
                var last = _abNames[^1];
                _abNames.Remove(last);
                AbPaintNames();
                AbSearch.Text = last;
                AbSearch.CaretIndex = last.Length;
                e.Handled = true;
            }
        };
        AbSearch.GotKeyboardFocus += (_, _) => { AbNameBox.BorderBrush = Res("Primary"); AbNameBox.BorderThickness = new Thickness(2); };
        AbSearch.LostKeyboardFocus += (_, _) => { AbNameBox.BorderBrush = Res("Field"); AbNameBox.BorderThickness = new Thickness(1); };
        AbNameBox.MouseLeftButtonUp += (_, _) => AbSearch.Focus();
        DockPanel.SetDock(AbNameBox, Dock.Top);
        page.Children.Add(AbNameBox);

        AbMsg = new TextBlock { FontSize = 12, Foreground = Res("Muted"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 0, 0, 8) };
        DockPanel.SetDock(AbMsg, Dock.Top);
        page.Children.Add(AbMsg);

        AbLog = new RichTextBox { Style = (Style)FindResource("LogBox"), Height = 72, Margin = new Thickness(0, 8, 0, 0) };
        DockPanel.SetDock(AbLog, Dock.Bottom);
        page.Children.Add(AbLog);

        AbList = new StackPanel();
        page.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = AbList });
        AbPaintNames();
    }

    void AbSet(string text, bool err = false)
    {
        AbMsg.Text = text;
        AbMsg.Foreground = err ? Res("Danger") : Res("Muted");
    }

    void AbAddName(string raw)
    {
        foreach (var part in raw.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var name = part.Trim();
            if (name.Length == 0 || _abNames.Contains(name)) continue;
            _abNames.Add(name);
        }
        AbPaintNames();
    }

    void AbPaintNames()
    {
        for (int i = AbNameWrap.Children.Count - 1; i >= 0; i--)
            if (AbNameWrap.Children[i] != AbSearch) AbNameWrap.Children.RemoveAt(i);
        if (!AbNameWrap.Children.Contains(AbSearch)) AbNameWrap.Children.Add(AbSearch);
        int at = 0;
        foreach (var name in _abNames)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            sp.Children.Add(new TextBlock { Text = name, FontSize = 13, VerticalAlignment = VerticalAlignment.Center });
            var x = new TextBlock { Text = "✕", FontSize = 11, Foreground = B("#94A3B8"), Margin = new Thickness(7, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
                                    Cursor = Cursors.Hand, ToolTip = "빼기" };
            var nm = name;
            x.MouseLeftButtonUp += (_, e) => { _abNames.Remove(nm); AbPaintNames(); e.Handled = true; };
            sp.Children.Add(x);
            var chip = new Border { Background = B("#E2E8F0"), CornerRadius = new CornerRadius(14), Height = 28, Padding = new Thickness(12, 0, 9, 0),
                                    Margin = new Thickness(2, 2, 4, 2), Child = sp, Cursor = Cursors.Arrow };
            chip.MouseLeftButtonUp += (_, e) => e.Handled = true;
            AbNameWrap.Children.Insert(at++, chip);
        }
        AbHint.Visibility = _abNames.Count == 0 && AbSearch.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        AbClearBtn.Visibility = _abNames.Count > 0 || AbSearch.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    // ---------------------------------------------------------------- 불러오기
    void AbLoad()
    {
        if (AbSearch.Text.Trim().Length > 0)
        {
            AbAddName(AbSearch.Text);
            AbSearch.Text = "";
        }
        if (_abNames.Count == 0)
        {
            AbSet("이름을 넣어 주세요.", true);
            return;
        }
        var err = _api.AbsFind(_abNames.ToList());
        if (err != null)
        {
            AbSet(err, true);
            return;
        }
        AbLoadBtn.IsEnabled = false;
        LogAdd(AbLog, $"---- {DateTime.Now:HH:mm} 불러오기", Res("Muted")); // 앞 기록(오류 글 등)은 지우지 않는다
        AbSet("맞광에서 찾는 중...");
    }

    void AbFound(AbsFoundEv ev)
    {
        if (ev.Error != null)
        {
            AbLoadBtn.IsEnabled = true;
            AbSet(ev.Error, true);
            return;
        }
        var people = new List<AbsPerson>();
        var missing = new List<string>();
        foreach (var (name, list) in ev.Found)
        {
            if (list.Count == 0) missing.Add(name);
            else if (list.Count == 1) people.Add(list[0]);
            else
            {
                var items = list.Select(p => $"{p.Name} · {p.Birth} · 담당 {p.Worker} · {p.Status}").ToList();
                var pick = PickDialog.Show(this, $"'{name}' 어르신이 {list.Count}분 있어요 (동명이인).\n확인할 분을 골라 주세요.", items);
                if (pick != null) people.AddRange(pick.Select(i => list[i]));
            }
        }
        if (missing.Count > 0) LogAdd(AbLog, $"맞광에서 못 찾은 이름: {string.Join(", ", missing)}", Res("Danger"));
        if (people.Count == 0)
        {
            AbLoadBtn.IsEnabled = true;
            AbSet(missing.Count > 0 ? "맞광에서 찾은 분이 없어요." : "고른 분이 없어요.", missing.Count > 0);
            return;
        }
        _abReports.Clear();
        _abSkipped.Clear();
        _abOrder.Clear();
        _abOrder.AddRange(people.Select(p => p.Args));
        AbList.Children.Clear();
        var err = _api.AbsLoad(people);
        if (err != null)
        {
            AbLoadBtn.IsEnabled = true;
            AbSet(err, true);
            return;
        }
        AbSet($"{people.Count}분 불러오는 중...");
    }

    void AbReport(AbsReport rep)
    {
        var i = _abReports.FindIndex(r => r.P.Args.SequenceEqual(rep.P.Args));
        if (i >= 0) _abReports[i] = rep;
        else
        {
            _abReports.Add(rep);
            // 여러 분을 같이 읽으면 끝나는 순서가 섞이므로 넣은 순서대로 보여 준다
            int Ord(AbsReport r) { var k = _abOrder.FindIndex(a => a.SequenceEqual(r.P.Args)); return k < 0 ? int.MaxValue : k; }
            var sorted = _abReports.OrderBy(Ord).ToList();
            _abReports.Clear();
            _abReports.AddRange(sorted);
        }
        AbRender();
    }

    void AbDone(DoneEv d)
    {
        AbLoadBtn.IsEnabled = true;
        if (d.Error != null) AbSet(d.Error, true);
        else
        {
            int odd = _abReports.Sum(r => r.Items.Count(it => !it.Same) + (AbEndedStop(r) != null ? 1 : 0));
            AbSet(odd == 0 ? $"{_abReports.Count}분 모두 맞아요." : $"{_abReports.Count}분 중 확인할 줄 {odd}개");
        }
    }

    void AbFixDone(AbsFixDoneEv ev)
    {
        AbLoadBtn.IsEnabled = true;
        AbSet(ev.Msg, !ev.Ok);
        LogAdd(AbLog, ev.Msg, ev.Ok ? Res("OkFg") : Res("Danger"));
        if (!ev.Ok) MessageBox.Show(this, ev.Msg, AppInfo.DisplayName, MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    // ---------------------------------------------------------------- 그리기
    static string AbKey(AbsItem it) => it.G != null ? $"G{it.G.From}~{it.G.To}" : $"S{it.S!.From}~{it.S.To}";

    void AbRender()
    {
        AbList.Children.Clear();
        foreach (var rep in _abReports) AbList.Children.Add(AbCard(rep));
    }

    Border AbCard(AbsReport rep)
    {
        var sp = new StackPanel();
        var head = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        head.Children.Add(Label(rep.P.Name, 15, bold: true));
        head.Children.Add(Label($"   {rep.P.Birth} · 담당 {rep.P.Worker} · 맞광 이용상태 {rep.P.Status}", 12, fg: Res("Muted")));
        if (rep.Scare != null)
            head.Children.Add(AbPill($"시스템 {rep.Scare.Status}", rep.Scare.Closed ? "danger" : "muted", new Thickness(8, 0, 0, 0)));
        var addBtn = new Button { Style = (Style)FindResource("BtnTiny"), Content = "장기부재 새로 넣기" };
        addBtn.Click += (_, _) => AbAddNew(rep);
        var headRow = new DockPanel { Margin = new Thickness(0, 0, 0, 0) };
        DockPanel.SetDock(addBtn, Dock.Right);
        headRow.Children.Add(addBtn);
        var ended = AbEndedStop(rep);
        if (ended != null)
        {
            var rb = new Button { Style = (Style)FindResource("BtnTinyPrimary"), Content = "시스템 [서비스중]으로", Margin = new Thickness(0, 0, 6, 0) };
            rb.Click += (_, _) => AbResume(rep, ended);
            DockPanel.SetDock(rb, Dock.Right);
            headRow.Children.Add(rb);
        }
        headRow.Children.Add(head);
        sp.Children.Add(headRow);
        if (rep.ScareError != null)
            sp.Children.Add(new TextBlock { Text = rep.ScareError, FontSize = 12, Foreground = Res("Danger"), Margin = new Thickness(0, 0, 0, 6), TextWrapping = TextWrapping.Wrap });
        if (ended != null)
            sp.Children.Add(new WrapPanel { Margin = new Thickness(0, 0, 0, 8),
                                             Children = { AbPill($"중지 기간 끝남 ({ended.From} ~ {ended.To}) · 시스템은 아직 서비스중지", "warn") } });

        if (rep.Items.Count == 0)
            sp.Children.Add(Label("맞광·시스템 모두 장기부재 기록이 없어요.", 12, fg: Res("Muted")));
        else
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 190 });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 190 });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            int row = 0;
            void Add(UIElement el, int col)
            {
                Grid.SetRow(el, row);
                Grid.SetColumn(el, col);
                grid.Children.Add(el);
            }
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Add(Label("", 11), 0);
            Add(Label("맞광 계약이력", 11, bold: true, fg: Res("Muted")), 1);
            Add(Label("시스템 서비스중지이력", 11, bold: true, fg: Res("Muted")), 2);
            foreach (var it in rep.Items)
            {
                row++;
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                bool skipped = _abSkipped.Contains((string.Join("|", rep.P.Args), AbKey(it)));
                var pills = new WrapPanel { VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 6, 6, 6) };
                if (it.Same) pills.Children.Add(AbPill("같음", "ok"));
                if (rep.Scare == null && it.Issues.Count == 0) pills.Children.Add(AbPill("시스템 확인 못 함", "muted"));
                foreach (var s in it.Issues) pills.Children.Add(AbPill(s, skipped ? "muted" : "warn"));
                if (skipped) pills.Children.Add(AbPill("건너뜀", "muted"));
                Add(pills, 0);
                var gside = AbSide(it.G == null ? null : (it.G.Kind, it.G.From, it.G.To, it.G.Reason, $"처리일자 {it.G.ProcDt}"));
                if (it.G != null)
                {
                    var target = it.G;
                    gside.Cursor = Cursors.Hand;
                    gside.ToolTip = "더블클릭하면 맞광 기간을 고칠 수 있어요";
                    gside.MouseLeftButtonDown += (_, e) =>
                    {
                        if (e.ClickCount == 2)
                        {
                            e.Handled = true;
                            AbFixPeriod(rep, target);
                        }
                    };
                }
                Add(gside, 1);
                Add(AbSide(it.S == null ? null : (it.S.Kind, it.S.From, it.S.To, it.S.Reason, $"{it.S.RegUser} · 등록 {it.S.RegDt}")), 2);
                Add(AbButtons(rep, it, skipped), 3);
                if (it.Results.Count > 0)
                {
                    row++;
                    grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                    var rs = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
                    var delAll = it.Results.Where(r => r.Start.Length > 0).ToList();
                    if (delAll.Count > 1)
                    {
                        var all = new Button { Style = (Style)FindResource("BtnTiny"), Content = $"이 기간 실적 전체 지우기 ({delAll.Count}건)",
                                               HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 0, 4) };
                        all.Click += (_, _) => AbDeleteResults(rep, delAll);
                        rs.Children.Add(all);
                    }
                    foreach (var r in it.Results)
                    {
                        var d = r.Date.Length == 8 ? $"{r.Date[4..6]}-{r.Date[6..8]}" : r.Date;
                        var t = r.Start.Length > 0 ? $"{r.Start}~{r.End}" : $"실적 {r.Worker}";
                        var line = new DockPanel { Margin = new Thickness(0, 1, 0, 1) };
                        if (r.Start.Length > 0)
                        {
                            var del = new Button { Style = (Style)FindResource("BtnTiny"), Content = "삭제", Margin = new Thickness(10, 0, 0, 0) };
                            var rr = r;
                            del.Click += (_, _) => AbDeleteResult(rep, rr);
                            DockPanel.SetDock(del, Dock.Right);
                            line.Children.Add(del);
                        }
                        line.Children.Add(new TextBlock { Text = $"{d}  {r.Svc}  {t}{(r.Start.Length > 0 && r.Worker.Length > 0 ? $"  ({r.Worker})" : "")}", FontSize = 12,
                                                          Foreground = Res("WarnFg"), TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center });
                        rs.Children.Add(line);
                    }
                    var rb = new Border { Background = B("#FFFBEB"), CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 6, 10, 6), Child = rs,
                                          Margin = new Thickness(0, 0, 0, 6) };
                    Grid.SetColumnSpan(rb, 3);
                    Grid.SetColumn(rb, 1);
                    Grid.SetRow(rb, row);
                    grid.Children.Add(rb);
                }
                row++;
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var sep = Sep();
                Grid.SetColumnSpan(sep, 4);
                Grid.SetRow(sep, row);
                grid.Children.Add(sep);
            }
            sp.Children.Add(grid);
        }
        return new Border { Style = (Style)FindResource("ListBorder"), Padding = new Thickness(14, 10, 14, 10), Margin = new Thickness(0, 0, 0, 10), Child = sp };
    }

    static Border AbPill(string text, string kind, Thickness? margin = null)
    {
        var (bg, fg) = kind switch
        {
            "ok" => ("#DCFCE7", "#15803D"), "warn" => ("#FEF3C7", "#92400E"), "danger" => ("#FEE2E2", "#B91C1C"), _ => ("#F1F5F9", "#64748B"),
        };
        return new Border { Background = B(bg), CornerRadius = new CornerRadius(10), Padding = new Thickness(8, 2, 8, 2), Margin = margin ?? new Thickness(0, 0, 4, 4),
                            VerticalAlignment = VerticalAlignment.Center,
                            Child = new TextBlock { Text = text, FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = B(fg) } };
    }

    static FrameworkElement AbSide((string Kind, string From, string To, string Reason, string Sub)? v)
    {
        var sp = new StackPanel { Margin = new Thickness(0, 6, 10, 6), Background = Brushes.Transparent };
        if (v == null)
        {
            sp.Children.Add(Label("없음", 12, fg: Res("Muted")));
            return sp;
        }
        var x = v.Value;
        var line = new WrapPanel();
        line.Children.Add(new TextBlock { Text = x.Kind + "  ", FontSize = 13, FontWeight = FontWeights.Bold });
        line.Children.Add(new TextBlock { Text = $"{x.From} ~ {x.To}", FontSize = 13, FontWeight = FontWeights.Bold }); // 기간은 한 줄로 (좁으면 통째로 다음 줄)
        sp.Children.Add(line);
        sp.Children.Add(new TextBlock { Text = x.Reason.Length > 0 ? x.Reason : "(사유 없음)", FontSize = 12, TextWrapping = TextWrapping.Wrap,
                                        Foreground = x.Reason.Length > 0 ? Res("Text") : Res("Muted") });
        sp.Children.Add(new TextBlock { Text = x.Sub, FontSize = 11, Foreground = Res("Muted"), TextWrapping = TextWrapping.Wrap });
        return sp;
    }

    FrameworkElement AbButtons(AbsReport rep, AbsItem it, bool skipped)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                                  Margin = new Thickness(8, 6, 0, 6) };
        if (it.Same || skipped) return sp;
        if (it.ReasonDiff && it.G != null && it.S != null && it.Issues.All(s => s is "사유 글자 다름" or "기간 다름" || s.StartsWith("기간 중 실적")))
        {
            var b = new Button { Style = (Style)FindResource("BtnTinyPrimary"), Content = "맞광 사유 고치기", Margin = new Thickness(0, 0, 6, 0) };
            b.Click += (_, _) => AbFixGoodeos(rep, it);
            sp.Children.Add(b);
        }
        if (it.NotInScare && it.G != null)
        {
            if (rep.Scare == null || rep.Scare.Closed)
                sp.Children.Add(AbPill(rep.Scare == null ? "시스템에서 못 찾음" : "시스템 종결 · 넣기 불가", "danger", new Thickness(0, 0, 6, 0)));
            else
            {
                var b = new Button { Style = (Style)FindResource("BtnTinyPrimary"), Content = "시스템에 넣기", Margin = new Thickness(0, 0, 6, 0) };
                b.Click += (_, _) => AbFillScare(rep, it);
                sp.Children.Add(b);
            }
        }
        if (it.NotInGoodeos && it.S!.Kind == "장기부재")
        {
            var b = new Button { Style = (Style)FindResource("BtnTinyPrimary"), Content = "맞광에 넣기", Margin = new Thickness(0, 0, 6, 0) };
            b.Click += (_, _) => AbInsertGoodeos(rep, it.S);
            sp.Children.Add(b);
        }
        var skip = new Button { Style = (Style)FindResource("BtnTiny"), Content = "건너뛰기" };
        skip.Click += (_, _) =>
        {
            _abSkipped.Add((string.Join("|", rep.P.Args), AbKey(it)));
            AbRender();
        };
        sp.Children.Add(skip);
        return sp;
    }

    // ---------------------------------------------------------------- 고치기 (확인 창 → [진행])
    void AbFixGoodeos(AbsReport rep, AbsItem it)
    {
        var (steps, refuse) = Absence.FixPlan(rep.Rows, it.G!, it.S!.Reason);
        if (refuse != null)
        {
            MessageBox.Show(this, refuse, AppInfo.DisplayName, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var msg = $"{rep.P.Name}({rep.P.Birth}) 맞광 계약이력의 사유를 시스템과 똑같이 고쳐요.\n\n" +
                  $"맞광:   {it.G!.Reason}\n시스템: {it.S.Reason}\n\n맞광에서 할 일 (차례대로):";
        if (!StepsDialog.Show(this, msg, steps)) return;
        var err = _api.AbsFixGoodeos(rep, it.G, it.S.Reason);
        if (err != null)
        {
            AbSet(err, true);
            return;
        }
        AbLoadBtn.IsEnabled = false;
        AbSet($"{rep.P.Name} 맞광 고치는 중... (끝날 때까지 기다려 주세요)");
    }

    void AbFixPeriod(AbsReport rep, ContractRow g)
    {
        var got = PeriodDialog.Show(this, $"{rep.P.Name}({rep.P.Birth}) 맞광 {g.Kind} 기간", g.From, g.To);
        if (got == null) return;
        var plan = Absence.PeriodPlan(rep.Rows, g, got.Value.From, got.Value.To);
        if (plan.Refuse != null)
        {
            MessageBox.Show(this, plan.Refuse, AppInfo.DisplayName, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (!StepsDialog.Show(this, $"{rep.P.Name}({rep.P.Birth}) 맞광 기간을 바꿔요.", plan.Changes, numbered: false)) return;
        var err = _api.AbsFixPeriod(rep, g, got.Value.From, got.Value.To);
        if (err != null)
        {
            AbSet(err, true);
            return;
        }
        AbLoadBtn.IsEnabled = false;
        AbSet($"{rep.P.Name} 맞광 기간 고치는 중... (끝날 때까지 기다려 주세요)");
    }

    void AbAddNew(AbsReport rep)
    {
        var got = NewAbsDialog.Show(this, $"{rep.P.Name}({rep.P.Birth}) 장기부재 새로 넣기", rep.Scare != null && !rep.Scare.Closed);
        if (got == null) return;
        var (from, to, reason, toG, toS) = got.Value;
        from = Absence.Ymd(from);
        to = Absence.Ymd(to);
        var lines = new List<string>();
        if (toG)
        {
            var plan = Absence.InsertPlan(rep.Rows, from, to, reason);
            if (plan.Refuse != null)
            {
                MessageBox.Show(this, "맞광: " + plan.Refuse, AppInfo.DisplayName, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            lines.AddRange(plan.Changes.Select(c => "맞광 " + c));
        }
        if (toS)
        {
            if (Api.ScareInsertRefuse(rep, from, to) is { } why)
            {
                MessageBox.Show(this, "시스템: " + why, AppInfo.DisplayName, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            lines.Add($"시스템 넣기: 장기부재   {from} ~ {to}   신청구분 본인   '{reason}'");
        }
        if (!StepsDialog.Show(this, $"{rep.P.Name}({rep.P.Birth}) 장기부재를 넣어요." + (toS ? " (시스템은 [서비스중지]까지 눌러요)" : ""), lines, numbered: false)) return;
        var err = _api.AbsAddNew(rep, from, to, reason, toG, toS);
        if (err != null)
        {
            AbSet(err, true);
            return;
        }
        AbLoadBtn.IsEnabled = false;
        AbSet($"{rep.P.Name} 장기부재 넣는 중... (끝날 때까지 기다려 주세요)");
    }

    void AbInsertGoodeos(AbsReport rep, ScareStop st)
    {
        var plan = Absence.InsertPlan(rep.Rows, st.From, st.To, st.Reason);
        if (plan.Refuse != null)
        {
            MessageBox.Show(this, plan.Refuse, AppInfo.DisplayName, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (!StepsDialog.Show(this, $"{rep.P.Name}({rep.P.Birth}) 맞광에 장기부재를 넣어요.", plan.Changes, numbered: false)) return;
        var err = _api.AbsInsertGoodeos(rep, st);
        if (err != null)
        {
            AbSet(err, true);
            return;
        }
        AbLoadBtn.IsEnabled = false;
        AbSet($"{rep.P.Name} 맞광에 넣는 중... (끝날 때까지 기다려 주세요)");
    }

    void AbDeleteResult(AbsReport rep, DayResult r) => AbDeleteResults(rep, new List<DayResult> { r });

    void AbDeleteResults(AbsReport rep, List<DayResult> rs)
    {
        static string Line(DayResult r)
        {
            var d = r.Date.Length == 8 ? $"{r.Date[..4]}-{r.Date[4..6]}-{r.Date[6..8]}" : r.Date;
            return $"{d}   {r.Svc}   {r.Start}~{r.End}   ({r.Worker})";
        }
        var head = rs.Count > 1 ? $"{rep.P.Name}({rep.P.Birth}) 장기부재 기간 중 맞광 실적 {rs.Count}건을 지워요." : $"{rep.P.Name}({rep.P.Birth}) 맞광 실적을 지워요.";
        if (!StepsDialog.Show(this, head, rs.Select(Line).ToList(), numbered: false)) return;
        var err = _api.AbsDeleteResults(rep, rs);
        if (err != null)
        {
            AbSet(err, true);
            return;
        }
        AbLoadBtn.IsEnabled = false;
        AbSet($"{rep.P.Name} 실적 지우는 중...");
    }

    /// <summary>시스템이 '서비스중지'인데 지금 걸린 중지 기간이 이미 끝났으면 그 기간.</summary>
    static ScareStop? AbEndedStop(AbsReport rep)
    {
        if (rep.Scare == null || rep.Scare.StatusCd != "D") return null;
        var today = DateTime.Today.ToString("yyyy-MM-dd");
        var last = rep.Scare.Stops.Where(s => string.CompareOrdinal(s.From, today) <= 0).OrderBy(s => s.From).LastOrDefault();
        return last != null && last.To.Length > 0 && string.CompareOrdinal(last.To, today) < 0 ? last : null;
    }

    void AbResume(AbsReport rep, ScareStop s)
    {
        if (!StepsDialog.Show(this, $"{rep.P.Name}({rep.P.Birth}) 시스템 중지 기간이 끝났어요. s-care [서비스중]을 눌러 '서비스중'으로 돌려요.",
                              new[] { $"중지 기간   {s.From} ~ {s.To}", "서비스중지 → 서비스중" }, numbered: false)) return;
        var err = _api.AbsScareResume(rep, s);
        if (err != null)
        {
            AbSet(err, true);
            return;
        }
        AbLoadBtn.IsEnabled = false;
        AbSet($"{rep.P.Name} s-care [서비스중] 누르는 중...");
    }

    void AbFillScare(AbsReport rep, AbsItem it)
    {
        var g = it.G!;
        var steps = new List<string>
        {
            $"장기부재   {g.From} ~ {g.To}   신청구분 본인",
            $"사유: {g.StopReason}",
        };
        if (!StepsDialog.Show(this, $"{rep.P.Name}({rep.P.Birth}) 시스템에 장기부재 기록을 넣어요. ([서비스중지]{(string.CompareOrdinal(g.To, DateTime.Today.ToString("yyyy-MM-dd")) < 0 ? " → [서비스중]" : "")}까지 눌러요)", steps, numbered: false)) return;
        var err = _api.AbsFillScare(rep, g);
        if (err != null)
        {
            AbSet(err, true);
            return;
        }
        AbLoadBtn.IsEnabled = false;
        AbSet("s-care에 넣는 중...");
    }
}

/// <summary>할 일 목록을 보여 주고 [진행]/[취소]를 묻는 창.</summary>
sealed class StepsDialog : Window
{
    StepsDialog(Window owner, string prompt, IReadOnlyList<string> steps, bool numbered)
    {
        Owner = owner;
        Title = AppInfo.DisplayName;
        Width = 520;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Brushes.White;
        var sp = new StackPanel { Margin = new Thickness(18) };
        sp.Children.Add(new TextBlock { Text = prompt, TextWrapping = TextWrapping.Wrap, FontSize = 13, Margin = new Thickness(0, 0, 0, 10) });
        int i = 0;
        foreach (var s in steps)
            sp.Children.Add(new TextBlock { Text = numbered ? $"{++i}. {s}" : s, TextWrapping = TextWrapping.Wrap, FontSize = 13, Margin = new Thickness(6, 3, 0, 3),
                                            FontWeight = numbered ? FontWeights.Normal : FontWeights.SemiBold });
        var btns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        var ok = new Button { Style = (Style)Application.Current.Resources["BtnSmallPrimary"], Content = "진행" };
        ok.Click += (_, _) => DialogResult = true;
        var cancel = new Button { Style = (Style)Application.Current.Resources["BtnSmall"], Content = "취소", IsCancel = true, IsDefault = true,
                                  Margin = new Thickness(6, 0, 0, 0) };
        btns.Children.Add(ok);
        btns.Children.Add(cancel);
        sp.Children.Add(btns);
        Content = sp;
    }

    public static bool Show(Window owner, string prompt, IReadOnlyList<string> steps, bool numbered = true) =>
        new StepsDialog(owner, prompt, steps, numbered).ShowDialog() == true;
}

/// <summary>시작일·종료일을 고치는 작은 창. → (시작, 종료), 취소면 null</summary>
sealed class PeriodDialog : Window
{
    readonly TextBox _from, _to;

    PeriodDialog(Window owner, string title, string from, string to)
    {
        Owner = owner;
        Title = AppInfo.DisplayName;
        Width = 380;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Brushes.White;
        var sp = new StackPanel { Margin = new Thickness(18) };
        sp.Children.Add(new TextBlock { Text = title, FontSize = 13, FontWeight = FontWeights.Bold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) });
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        _from = DateBox(from);
        _to = DateBox(to);
        row.Children.Add(_from);
        row.Children.Add(new TextBlock { Text = "  ~  ", FontSize = 14, VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(_to);
        sp.Children.Add(row);
        var btns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        var ok = new Button { Style = (Style)Application.Current.Resources["BtnSmallPrimary"], Content = "다음", IsDefault = true };
        ok.Click += (_, _) => DialogResult = true;
        var cancel = new Button { Style = (Style)Application.Current.Resources["BtnSmall"], Content = "취소", IsCancel = true, Margin = new Thickness(6, 0, 0, 0) };
        btns.Children.Add(ok);
        btns.Children.Add(cancel);
        sp.Children.Add(btns);
        Content = sp;
        Loaded += (_, _) => { _from.Focus(); _from.SelectAll(); };
    }

    static TextBox DateBox(string text) => new()
    {
        Text = text, Width = 130, Height = 34, FontSize = 14, Padding = new Thickness(8, 0, 8, 0),
        VerticalContentAlignment = VerticalAlignment.Center, HorizontalContentAlignment = HorizontalAlignment.Center,
    };

    public static (string From, string To)? Show(Window owner, string title, string from, string to)
    {
        var d = new PeriodDialog(owner, title, from, to);
        return d.ShowDialog() == true ? (d._from.Text.Trim(), d._to.Text.Trim()) : null;
    }
}

/// <summary>장기부재 새로 넣기 창: 시작·종료·사유, 넣을 곳(맞광·시스템). → 값, 취소면 null</summary>
sealed class NewAbsDialog : Window
{
    readonly TextBox _from, _to, _reason;
    readonly CheckBox _g, _s;

    NewAbsDialog(Window owner, string title, bool scareOk)
    {
        Owner = owner;
        Title = AppInfo.DisplayName;
        Width = 440;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Brushes.White;
        var sp = new StackPanel { Margin = new Thickness(18) };
        sp.Children.Add(new TextBlock { Text = title, FontSize = 13, FontWeight = FontWeights.Bold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) });
        TextBox Box(double w) => new() { Width = w, Height = 34, FontSize = 14, Padding = new Thickness(8, 0, 8, 0), VerticalContentAlignment = VerticalAlignment.Center };
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        _from = Box(130);
        _to = Box(130);
        _from.HorizontalContentAlignment = _to.HorizontalContentAlignment = HorizontalAlignment.Center;
        row.Children.Add(_from);
        row.Children.Add(new TextBlock { Text = "  ~  ", FontSize = 14, VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(_to);
        sp.Children.Add(new TextBlock { Text = "기간", FontSize = 12, Foreground = Brushes.Gray, Margin = new Thickness(2, 0, 0, 4) });
        sp.Children.Add(row);
        sp.Children.Add(new TextBlock { Text = "사유", FontSize = 12, Foreground = Brushes.Gray, Margin = new Thickness(2, 10, 0, 4) });
        _reason = Box(400);
        sp.Children.Add(_reason);
        var where = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
        _g = new CheckBox { Content = "맞광", IsChecked = true, FontSize = 13, Margin = new Thickness(0, 0, 16, 0) };
        _s = new CheckBox { Content = "시스템", IsChecked = scareOk, IsEnabled = scareOk, FontSize = 13 };
        where.Children.Add(_g);
        where.Children.Add(_s);
        sp.Children.Add(where);
        var btns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        var ok = new Button { Style = (Style)Application.Current.Resources["BtnSmallPrimary"], Content = "다음", IsDefault = true };
        ok.Click += (_, _) =>
        {
            if (_reason.Text.Trim().Length == 0 || (_g.IsChecked != true && _s.IsChecked != true))
            {
                MessageBox.Show(this, _reason.Text.Trim().Length == 0 ? "사유를 넣어 주세요." : "넣을 곳을 골라 주세요.", AppInfo.DisplayName);
                return;
            }
            var a = Absence.Ymd(_from.Text);
            var b = Absence.Ymd(_to.Text);
            if (!DateOnly.TryParse(a, out _) || !DateOnly.TryParse(b, out _) || string.CompareOrdinal(a, b) > 0)
            {
                MessageBox.Show(this, "기간은 2026-05-12처럼 넣어 주세요.", AppInfo.DisplayName);
                return;
            }
            DialogResult = true;
        };
        var cancel = new Button { Style = (Style)Application.Current.Resources["BtnSmall"], Content = "취소", IsCancel = true, Margin = new Thickness(6, 0, 0, 0) };
        btns.Children.Add(ok);
        btns.Children.Add(cancel);
        sp.Children.Add(btns);
        Content = sp;
        Loaded += (_, _) => _from.Focus();
    }

    public static (string From, string To, string Reason, bool Goodeos, bool Scare)? Show(Window owner, string title, bool scareOk)
    {
        var d = new NewAbsDialog(owner, title, scareOk);
        return d.ShowDialog() == true ? (d._from.Text.Trim(), d._to.Text.Trim(), d._reason.Text.Trim(), d._g.IsChecked == true, d._s.IsChecked == true) : null;
    }
}
