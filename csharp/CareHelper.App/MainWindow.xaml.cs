using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace CareHelper.App;

/// <summary>프로그램 화면 (tkui.py). 기능은 Api 로 부르고, Api 가 보내는 알림(이벤트)은 화면 쪽에서 받는다.</summary>
public partial class MainWindow : Window, Mcp.IMcpUi
{
    public const string PwMask = "••••••••";

    static readonly Dictionary<string, (string Bg, string Fg)> BadgeColors = new()
    {
        ["ok"] = ("#DCFCE7", "#166534"), ["run"] = ("#DBEAFE", "#1D4ED8"), ["idle"] = ("#F1F5F9", "#475569"),
        ["warn"] = ("#FEF3C7", "#92400E"), ["err"] = ("#FEE2E2", "#B91C1C"),
    };

    static readonly Dictionary<string, string> StatusBadge = new()
    {
        ["완료"] = "ok", ["실적 넣음"] = "ok", ["처리 중"] = "run", ["대기"] = "idle", ["사람 처리"] = "warn", ["건너뜀"] = "idle",
        ["멈춤"] = "idle", ["다시 받을 예정"] = "warn", ["확인 필요"] = "err", ["오류"] = "err", ["요청 아님"] = "idle",
    };

    static readonly Dictionary<string, string> GoodeosText = new()
    {
        ["ok"] = "goodeos 로그인됨", ["ok_hidden"] = "goodeos 로그인됨", ["auto"] = "goodeos 자동 로그인",
        ["login"] = "goodeos 로그인 필요", ["off"] = "크롬 꺼짐", ["backup"] = "goodeos 백업 시간 (0~4시)",
    };

    readonly Api _api;
    readonly Mcp.McpEvents _mcpEvents = new();
    Mcp.McpHost? _mcp;
    readonly Dictionary<string, FrameworkElement> _pages = new();
    readonly Dictionary<string, Border> _nav = new();
    string _cur = "";
    bool _exiting; // 업데이트 뒤 스스로 닫는 중 (작업 중이어도 묻지 않음)
    readonly DispatcherTimer _toastTimer = new() { Interval = TimeSpan.FromMilliseconds(1800) };
    readonly DispatcherTimer _statusTimer = new() { Interval = TimeSpan.FromSeconds(8) };

    public MainWindow()
    {
        InitializeComponent();
        _api = new Api((ev, data) => { _mcpEvents.Add(ev, data); Dispatcher.BeginInvoke(() =>
        {
            try
            {
                On(ev, data);
            }
            catch (Exception e) // 화면 하나가 실패해도 나머지 알림은 계속 받는다
            {
                System.Diagnostics.Debug.WriteLine($"화면 갱신 오류: {ev} {e}");
            }
        }); });
        _api.SetClipboard = SetClipboardText;
        _toastTimer.Tick += (_, _) =>
        {
            _toastTimer.Stop();
            Toast.Visibility = Visibility.Collapsed;
        };
        Build();
        // 표 안의 한 줄 칸 위에서 휠을 돌려도 표가 스크롤되게 (WPF 글칸은 휠을 자기가 먹어 버린다)
        EventManager.RegisterClassHandler(typeof(TextBox), PreviewMouseWheelEvent, new MouseWheelEventHandler(WheelToList));
        Loaded += (_, _) => Start();
        Closing += (_, e) =>
        {
            // 작업 중에 닫으면 크롬이 꺼져 맞광·s-care 작업이 중간에 멈춘다 (업로드면 기존 일정만 지워진 채로 끝날 수 있음)
            if (!_exiting && _api.AnyBusy() &&
                MessageBox.Show("아직 작업 중이에요. 지금 닫으면 하던 작업이 중간에 멈춰요.\n그래도 닫을까요?", AppInfo.DisplayName,
                                MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            {
                e.Cancel = true;
                return;
            }
            _api.CloseChrome();
            _mcp?.Dispose();
        };
        Drop += Window_Drop;
        DragOver += (_, e) =>
        {
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        };
    }

    // ---------------------------------------------------------------- 공통 부품
    public static Brush B(string hex) => (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
    static Brush Res(string key) => (Brush)Application.Current.Resources[key];

    public static TextBlock Label(string text, double size = 13, bool bold = false, Brush? fg = null, bool wrap = false) =>
        new()
        {
            Text = text, FontSize = size, FontWeight = bold ? FontWeights.Bold : FontWeights.Normal, Foreground = fg ?? Res("Text"),
            TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap, VerticalAlignment = VerticalAlignment.Center,
        };

    /// <summary>둥근 상태 표시 (완료·실패 등).</summary>
    public static Border Badge(string text, string? kind = null)
    {
        var b = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(9, 2, 9, 2), HorizontalAlignment = HorizontalAlignment.Center,
                             VerticalAlignment = VerticalAlignment.Center, Child = new TextBlock { FontSize = 11, FontWeight = FontWeights.SemiBold } };
        SetBadge(b, text, kind);
        return b;
    }

    public static void SetBadge(Border b, string text, string? kind = null)
    {
        var (bg, fg) = BadgeColors[kind ?? (StatusBadge.TryGetValue(text, out var k) ? k : "idle")];
        var t = (TextBlock)b.Child;
        t.Text = text;
        t.Foreground = B(fg);
        b.Background = text.Length > 0 ? B(bg) : Brushes.Transparent;
        b.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Hidden;
    }

    public void Notice(string text) => Dispatcher.BeginInvoke(() => Toaster(text));

    public Task<bool> AskSecretAsync(string kind) => Dispatcher.InvokeAsync(() =>
    {
        var title = kind switch
        {
            "goodeos_pw" => "goodeos 비밀번호", "jev_key" => "Jev API 키", "scare_pw" => "s-care 비밀번호", "scare_cert_pw" => "s-care 인증서 비밀번호",
            _ => "",
        };
        if (title.Length == 0) return false;
        Activate();
        var v = SecretDialog.Ask(this, $"{title}를 입력해 주세요.");
        if (string.IsNullOrEmpty(v)) return false;
        var i = _api.Init();
        var sc = _api.ScareLoginInfo();
        var r = kind switch
        {
            "goodeos_pw" => _api.SaveSettings(i.UserId, v, null, i.HideChrome),
            "jev_key" => _api.SaveSettings(i.UserId, null, v, i.HideChrome),
            "scare_pw" => _api.SaveScareLogin(sc.Id, v, sc.CertName, null),
            _ => _api.SaveScareLogin(sc.Id, null, sc.CertName, v),
        };
        Toaster(r.Msg);
        return r.Ok;
    }).Task;

    void StMcp_Click(object sender, RoutedEventArgs e)
    {
        if (_mcp == null)
        {
            Toaster("Claude 연결이 꺼져 있어요.");
            return;
        }
        var cmd = _mcp.Server.ClaudeAddCommand;
        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo("cmd.exe",
                $"/c claude mcp remove care-helper --scope user >nul 2>&1 & {cmd}")
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            using var p = System.Diagnostics.Process.Start(psi)!;
            var output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
            p.WaitForExit(30000);
            if (p.ExitCode == 0)
            {
                StMcpText.Text = $"Claude에 연결했어요: {_mcp.Server.Url}";
                Toaster("Claude에 연결했어요. Claude를 다시 켜면 써요.");
                return;
            }
        }
        catch
        {
        }
        SetClipboardText(cmd);
        Toaster("명령을 복사했어요. 터미널에 붙여 넣어 실행해 주세요.");
    }

    void Toaster(string text)
    {
        ToastText.Text = text;
        Toast.Visibility = Visibility.Visible;
        _toastTimer.Stop();
        _toastTimer.Start();
    }

    static void Empty(Panel panel, string text, bool good = false)
    {
        panel.Children.Clear();
        panel.Children.Add(new TextBlock
        {
            Text = text, FontSize = 13, Foreground = good ? B("#166534") : Res("Muted"), Margin = new Thickness(14, 30, 14, 30), TextWrapping = TextWrapping.Wrap,
        });
    }

    static Border Sep() => new() { Height = 1, Background = Res("Line") };

    static void LogAdd(RichTextBox box, string? line, Brush? color = null)
    {
        // 새 글칸은 빈 문단 하나로 시작하므로, 첫 줄을 넣기 전에 비운다 (맨 위 빈 줄 없게)
        if (box.Document.Blocks.Count == 1 && box.Document.Blocks.FirstBlock is Paragraph p0 && p0.Inlines.Count == 0)
            box.Document.Blocks.Clear();
        var p = new Paragraph(new Run(string.IsNullOrEmpty(line) ? " " : line) { Foreground = color ?? Res("Text") }) { Margin = new Thickness(0) };
        box.Document.Blocks.Add(p);
        box.ScrollToEnd();
    }

    static void LogClear(RichTextBox box) => box.Document.Blocks.Clear();

    static Border Card(string title, out TextBlock number, double numberSize = 26)
    {
        number = Label("-", numberSize);
        var sp = new StackPanel();
        sp.Children.Add(Label(title, 12, fg: Res("Muted")));
        sp.Children.Add(number);
        return new Border { Style = (Style)Application.Current.Resources["CardBorder"], Child = sp };
    }

    bool SetClipboardText(string text)
    {
        for (int i = 0; i < 10; i++)
        {
            try
            {
                Clipboard.SetDataObject(text, true);
                return true;
            }
            catch
            {
                Thread.Sleep(50);
            }
        }
        return false;
    }

    static bool Ask(string msg) =>
        MessageBox.Show(msg, AppInfo.DisplayName, MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;

    static void Warn(string msg) => MessageBox.Show(msg, AppInfo.DisplayName, MessageBoxButton.OK, MessageBoxImage.Warning);

    static void WheelToList(object sender, MouseWheelEventArgs e)
    {
        if (sender is not TextBox { AcceptsReturn: false } tb) return;
        DependencyObject? o = VisualTreeHelper.GetParent(tb);
        while (o != null && o is not ScrollViewer) o = VisualTreeHelper.GetParent(o);
        if (o is not ScrollViewer sv) return;
        sv.ScrollToVerticalOffset(sv.VerticalOffset - e.Delta / 120.0 * 60); // 휠 한 번 = 60px (파이썬판과 같음)
        e.Handled = true;
    }

    // ---------------------------------------------------------------- 뼈대
    void Build()
    {
        foreach (var (key, text) in new[] { ("conv", "제공계획서 변환"), ("kakao", "카톡 요청 처리"), ("results", "실적 확인"), ("absence", "장기부재 확인"), ("match", "신규 매칭"),
                                            ("scare", "서비스 제공계획 입력"), ("counsel", "서비스 상담지 입력"), ("docs", "s-care 서류 받기"),
                                            ("daily", "일일실적 점검") })
            NavTop.Children.Add(NavItem(key, text));
        NavBottom.Children.Add(NavItem("settings", "설정"));
        Ver.Text = $"v{AppInfo.AppVersion}";
        _pages["daily"] = PageDaily;
        _pages["kakao"] = PageKakao;
        _pages["results"] = PageResults;
        _pages["conv"] = PageConv;
        _pages["scare"] = PageScare;
        _pages["counsel"] = PageCounsel;
        _pages["docs"] = PageDocs;
        _pages["absence"] = PageAbs;
        _pages["match"] = PageMatch;
        _pages["settings"] = PageSettings;
        BuildDaily();
        BuildKakao();
        BuildConv();
        BuildScare();
        BuildCounsel();
        BuildDocs();
        BuildAbs();
        BuildMatch();
    }

    Border NavItem(string key, string text)
    {
        var t = new TextBlock { Text = text, FontSize = 13, Foreground = Res("Muted") };
        var b = new Border { Child = t, Padding = new Thickness(14, 8, 14, 8), Margin = new Thickness(8, 1, 8, 1), CornerRadius = new CornerRadius(8),
                             Background = Res("Side"), Cursor = Cursors.Hand };
        b.MouseLeftButtonUp += (_, _) => Show(key);
        b.MouseEnter += (_, _) => { if (_cur != key) b.Background = Res("SideHover"); };
        b.MouseLeave += (_, _) => { if (_cur != key) b.Background = Res("Side"); };
        _nav[key] = b;
        return b;
    }

    void Show(string key)
    {
        foreach (var (k, b) in _nav)
        {
            bool on = k == key;
            b.Background = on ? Res("SideOn") : Res("Side");
            var t = (TextBlock)b.Child;
            t.Foreground = on ? Res("Text") : Res("Muted");
            t.FontWeight = on ? FontWeights.Bold : FontWeights.Normal;
        }
        foreach (var (k, p) in _pages)
            p.Visibility = k == key ? Visibility.Visible : Visibility.Collapsed;
        _cur = key;
        if (key == "conv") ConvRefresh();
    }

    void Start()
    {
        var s = _api.Init();
        DSub.Text = $"{s.Today} · 오늘 실적 기준";
        StId.Text = s.UserId;
        if (s.HasPw) StPw.Password = PwMask;
        StHide.IsChecked = s.HideChrome;
        if (s.JevEnv) StHint.Text = "Jev API 키는 이 PC 환경변수(TYPESAFE_API_KEY)에 있는 걸 쓰고 있어요.";
        else if (s.HasJev) StJev.Password = PwMask;
        RefreshLoginButtons();
        var sl = _api.ScareLoginInfo();
        ScId.Text = sl.Id;
        ScCert.Text = sl.CertName;
        if (sl.Saved)
        {
            ScPw.Password = PwMask;
            ScCertPw.Password = PwMask;
        }
        var sc = _api.ScareInfo();
        SPlanner.Text = sc.Planner;
        _sOther.Set(sc.Other ? "1" : "0");
        _sGroup.Set(sc.Group);
        CsCounselor.Text = _api.CounselorSaved();
        Show("conv");
        _statusTimer.Tick += (_, _) => RefreshStatus();
        _statusTimer.Start();
        try
        {
            _mcp = new Mcp.McpHost(_api, _mcpEvents, this);
            _mcp.Start();
            StMcpText.Text = $"켜져 있어요: {_mcp.Server.Url}";
        }
        catch (Exception e)
        {
            StMcpText.Text = $"Claude 연결을 열지 못했어요: {e.Message}";
        }
        Dispatcher.BeginInvoke(RefreshStatus, DispatcherPriority.Background);
        if (Environment.GetCommandLineArgs().Contains("--auto")) // 시험용: 켜자마자 점검 시작
            Dispatcher.BeginInvoke(() => DCheck_Click(this, new RoutedEventArgs()));
        ShotForTest();
    }

    /// <summary>시험용: --dump 파일 [--demo] [--page 화면] 이면 화면 배치(부품·위치·크기·글자)를 글로 남기고 끈다.
    /// --demo 는 가짜 자료로 표·검토 창을 그려 본다 (사이트에 접속하지 않는다).</summary>
    void ShotForTest()
    {
        var args = Environment.GetCommandLineArgs().ToList();
        int i = args.IndexOf("--dump");
        if (i < 0 || i + 1 >= args.Count)
        {
            // 시험용: --demo 만 주면 가짜 자료를 채운 채로 창을 띄워 둔다 (직접 눌러 보는 시험)
            if (args.Contains("--demo"))
            {
                Demo.Fill(this);
                int p0 = args.IndexOf("--page");
                if (p0 >= 0 && p0 + 1 < args.Count) Show(args[p0 + 1]);
                int d0 = args.IndexOf("--droptest");
                if (d0 >= 0 && d0 + 1 < args.Count) DemoDropTest(args[d0 + 1]);
            }
            return;
        }
        var path = args[i + 1];
        if (args.Contains("--demo")) Demo.Fill(this);
        int pi = args.IndexOf("--page");
        if (pi >= 0 && pi + 1 < args.Count) Show(args[pi + 1]);
        var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        t.Tick += (_, _) =>
        {
            t.Stop();
            var root = (FrameworkElement)Content;
            if (args.Contains("--chiptest")) System.IO.File.WriteAllText(path + ".txt", DemoChipTest());
            if (args.Contains("--erscroll") && ErList.Parent is System.Windows.Controls.ScrollViewer esv) // 시험용: 오류 목록 맨 아래
            {
                esv.ScrollToEnd();
                root.UpdateLayout();
            }
            if (args.Contains("--updlock")) // 시험용: 업데이트 중 화면
            {
                UpdLock("v4.0.2(으)로 업데이트 중이에요");
                UpdBar.Value = 37;
                UpdPct.Text = "받는 중... 37%";
                root.UpdateLayout();
            }
            if (args.Contains("--fixtest")) // 시험용: 오류 파일 칸에 값을 넣고 [수정하기]를 누른 화면
            {
                foreach (var ((k, n), cf) in _erFields)
                    if (cf is CellField c) c.Text = "1A102";
                    else ((System.Windows.Controls.TextBox)cf).Text = "홍길동";
                ErFix(_erFiles[0].Id);
                root.UpdateLayout();
            }
            if (args.Contains("--codemap")) // 시험용: [코드 수정] 창
            {
                var dlg = CodeMapDialog.Create(this);
                dlg.Show();
                dlg.UpdateLayout();
                root = dlg;
            }
            if (path.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
            {
                // 화면이 잠겨 있어도 그려지는 그림 (RenderTargetBitmap)
                var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                bmp.Render(root);
                var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
                enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
                using (var fs = System.IO.File.Create(path)) enc.Save(fs);
                Application.Current.Shutdown();
                return;
            }
            var sb = new System.Text.StringBuilder();
            Dump(root, root, 0, sb);
            if (args.Contains("--selftest")) sb.Insert(0, string.Join(Environment.NewLine, SelfTest()) + Environment.NewLine + "----" + Environment.NewLine);
            System.IO.File.WriteAllText(path, sb.ToString());
            Application.Current.Shutdown();
        };
        t.Start();
    }

    static void Dump(DependencyObject o, FrameworkElement root, int depth, System.Text.StringBuilder sb)
    {
        if (o is FrameworkElement fe)
        {
            if (!fe.IsVisible) return;
            var p = fe.TransformToAncestor(root).Transform(new Point(0, 0));
            var text = fe switch
            {
                TextBlock tb => tb.Text,
                Button b => b.Content as string ?? "",
                TextBox tx => "[" + tx.Text + "]",
                ComboBox cb => "{" + cb.Text + "}",
                CheckBox c => c.IsChecked == true ? "☑" : "☐",
                _ => "",
            };
            if (fe is TextBlock or Button or TextBox or ComboBox or CheckBox or Border { Child: TextBlock })
                sb.AppendLine($"{new string(' ', Math.Min(depth, 30))}{fe.GetType().Name} @({p.X:0},{p.Y:0}) {fe.ActualWidth:0}x{fe.ActualHeight:0} {text}");
            if (fe is Button or ComboBox) return;
        }
        int n = VisualTreeHelper.GetChildrenCount(o);
        for (int k = 0; k < n; k++)
            Dump(VisualTreeHelper.GetChild(o, k), root, depth + 1, sb);
    }

    // ---------------------------------------------------------------- 상태·업데이트
    void RefreshStatus()
    {
        Task.Run(async () =>
        {
            StatusEv? s;
            try
            {
                s = await _api.StatusAsync();
            }
            catch
            {
                return;
            }
            if (s != null) Dispatcher.BeginInvoke(() => SetStatus(s));
        });
    }

    void SetStatus(StatusEv s)
    {
        bool good = s.Kind.StartsWith("ok") || s.Kind == "auto";
        bool warn = s.Kind is "login" or "backup";
        var (bg, fg) = BadgeColors[good ? "ok" : warn ? "warn" : "idle"];
        Pill.Background = B(bg);
        PillText.Foreground = B(fg);
        PillText.Text = "●  " + (GoodeosText.TryGetValue(s.Kind, out var t) ? t : s.Text);
        if (s.Scare != null)
        {
            bool ok = s.Scare is "ok" or "auto";
            var (bg2, fg2) = BadgeColors[ok ? "ok" : "warn"];
            Pill2.Background = B(bg2);
            Pill2Text.Foreground = B(fg2);
            Pill2Text.Text = "●  " + (s.Scare == "ok" ? "s-care 로그인됨" : s.Scare == "auto" ? "s-care 자동 로그인" : "s-care 로그인 필요");
            Pill2.Visibility = Visibility.Visible;
        }
        else
            Pill2.Visibility = Visibility.Collapsed;
    }

    void UpdBtn_Click(object sender, RoutedEventArgs e)
    {
        if (!Ask("새 버전으로 업데이트할까요? 끝나면 프로그램이 다시 켜져요.")) return;
        var err = _api.DoUpdate();
        if (err != null) Toaster(err);
        else UpdLock("새 버전으로 업데이트 중이에요");
    }

    /// <summary>업데이트 중에는 화면 전체를 덮어 아무것도 못 하게 한다.</summary>
    void UpdLock(string title)
    {
        UpdBtn.Content = "업데이트 중...";
        UpdBtn.IsEnabled = false;
        UpdTitle.Text = title;
        UpdBar.Value = 0;
        UpdPct.Text = "받는 중... 0%";
        UpdOverlay.Visibility = Visibility.Visible;
    }

    // ---------------------------------------------------------------- 끌어다 놓기
    void Window_Drop(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        var paths = (string[])e.Data.GetData(DataFormats.FileDrop);
        if (_cur != "counsel") // 다른 화면에서 놓은 건 받지 않는다
        {
            Toaster("상담지는 '서비스 상담지 입력' 화면에 끌어다 놓아 주세요.");
            return;
        }
        CsAdd(paths);
    }

    // ---------------------------------------------------------------- 기능에서 오는 알림
    void On(string ev, object? d)
    {
        switch (ev)
        {
            case "progress":
                var p = (ProgressEv)d!;
                DSet(p.Pct, p.Msg);
                break;
            case "check_done":
                DShow((CheckDoneEv)d!);
                break;
            case "check_error":
                DBtn.IsEnabled = true;
                DSet(0, (string)d!, true);
                break;
            case "fill_done":
                DFillDone((FillDoneEv)d!);
                break;
            case "fill_all_done":
                var fa = (FillAllDoneEv)d!;
                DFillAll.IsEnabled = true;
                bool bad = fa.Ok < fa.Total;
                DSet(null, $"실적 넣기가 끝났어요: {fa.Total}명 중 {fa.Ok}명 성공" +
                           (bad ? $" · 못 넣은 {fa.Total - fa.Ok}명은 이유를 확인해 주세요" : ""), bad);
                break;
            case "k_status":
                KStatus.Text = (string)d!;
                break;
            case "k_row":
                KRow((Kakao.RowUpdate)d!);
                break;
            case "k_rows":
                KRows((Kakao.KakaoRows)d!);
                break;
            case "k_today":
                TodayShow(d);
                break;
            case "k_today_one":
                TodayOne((TodayOneEv)d!);
                break;
            case "k_month_done":
                MonthDone((MsgEv)d!);
                break;
            case "k_today_done":
                TodayDone((MsgEv)d!);
                break;
            case "k_log":
                LogAdd(KLog, (string)d!);
                break;
            case "r_log":
                LogAdd(RLog, (string)d!);
                break;
            case "k_question":
                KQuestion(d as QuestionEv);
                break;
            case "conv_log":
                CLogLine((string)d!);
                break;
            case "conv_warn":
                CWarn.Text = "⚠ " + string.Join("\n⚠ ", (List<string>)d!);
                CWarnBox.Visibility = Visibility.Visible;
                ConvRefresh();
                break;
            case "conv_progress":
                var cp = (ConvProgressEv)d!;
                if (cp.Msg != null) CSet(cp.Msg);
                if (cp.Total > 0)
                {
                    CBar.Value = Math.Round(cp.Done * 100.0 / cp.Total);
                    CSet($"처리 중... ({cp.Done}/{cp.Total})");
                }
                break;
            case "conv_answered":
                CReview.Visibility = Visibility.Collapsed;
                CErrs.Visibility = Visibility.Collapsed;
                break;
            case "conv_review":
                RvShow((List<ReviewItem>)d!);
                break;
            case "conv_errors":
                ErShow((List<Plan.ErrorAsk>)d!);
                break;
            case "conv_done":
                ConvDone((ConvDoneEv)d!);
                break;
            case "conv_lists_done":
                ConvListsDone((MsgEv)d!);
                break;
            case "k_lists_done":
                KListsDone((MsgEv)d!);
                break;
            case "conv_upload_done":
                ConvUploadDone((UploadDoneEv)d!);
                break;
            case "s_msg":
                var m = (MsgEv)d!;
                SSet(m.Msg, !m.Ok);
                CsSet(m.Msg, !m.Ok);
                DcSet(m.Msg, !m.Ok); // 서류 받기 화면에서 [s-care 열기]를 눌렀을 때도 결과가 보이게
                if (_cur == "absence") AbSet(m.Msg, !m.Ok);
                if (_cur == "settings")
                {
                    ScMsg.Text = m.Msg;
                    ScMsg.Foreground = m.Ok ? Res("Muted") : Res("Danger");
                }
                break;
            case "s_log":
                LogAdd(SLog, (string)d!);
                break;
            case "s_row":
                var sr = (RowStatusEv)d!;
                _sRows[sr.I].Status = sr.Status;
                _sRows[sr.I].Note = sr.Note;
                SRender();
                break;
            case "s_done":
                SDone((DoneEv)d!);
                break;
            case "cs_log":
                LogAdd(CsLog, (string)d!);
                break;
            case "cs_row":
                var cr = (RowStatusEv)d!;
                _csRows[cr.I].Status = cr.Status;
                _csRows[cr.I].Note = cr.Note;
                CsRender();
                break;
            case "cs_done":
                CsDone((DoneEv)d!);
                break;
            case "d_list":
                DcLoaded((List<CareHelper.Scare.DocPerson>)d!);
                break;
            case "d_log":
                LogAdd(DcLog, (string)d!);
                break;
            case "d_row":
                DcRow((RowStatusEv)d!);
                break;
            case "a_log":
                LogAdd(AbLog, (string)d!);
                break;
            case "m_log":
                LogAdd(MtLog, (string)d!);
                break;
            case "m_done":
                MtDone((MatchDoneEv)d!);
                break;
            case "a_found":
                AbFound((AbsFoundEv)d!);
                break;
            case "a_report":
                AbReport((CareHelper.Goodeos.AbsReport)d!);
                break;
            case "a_done":
                AbDone((DoneEv)d!);
                break;
            case "a_fix_done":
                AbFixDone((AbsFixDoneEv)d!);
                break;
            case "d_done":
                DcDone((DoneEv)d!);
                break;
            case "settings_msg":
                var sm = (MsgEv)d!;
                StSet(sm.Msg, !sm.Ok);
                RefreshStatus();
                break;
            case "update":
                UpdBtn.Content = $"v{d} 업데이트";
                UpdBtn.Visibility = Visibility.Visible;
                // 켤 때 새 버전이 있으면 누르지 않아도 바로 업데이트한다 (시험 화면(--dump)에서는 안 함)
                if (!Environment.GetCommandLineArgs().Contains("--dump") && _api.CanAutoUpdate && _api.DoUpdate() == null)
                    UpdLock($"v{d}(으)로 업데이트 중이에요");
                break;
            case "update_progress":
                UpdBtn.Content = $"업데이트 중... {d}%";
                UpdBar.Value = (int)d!;
                UpdPct.Text = (int)d! >= 100 ? "설치하는 중..." : $"받는 중... {d}%";
                break;
            case "update_failed":
                UpdBtn.IsEnabled = true;
                UpdBtn.Content = "업데이트";
                UpdOverlay.Visibility = Visibility.Collapsed; // 실패하면 지금 버전을 그대로 쓰게 풀어 준다
                Toaster((string)d!);
                break;
            case "exit": // 업데이트가 끝나 새 버전을 켰다: 묻지 않고 닫는다
                _exiting = true;
                Application.Current.Shutdown();
                break;
        }
    }

    // ---------------------------------------------------------------- 설정
    void StSet(string text, bool err = false)
    {
        StMsg.Text = text;
        StMsg.Foreground = err ? Res("Danger") : Res("Muted");
    }

    void StSave_Click(object sender, RoutedEventArgs e)
    {
        var r = _api.SaveSettings(StId.Text, StPw.Password == PwMask ? null : StPw.Password,
                                  StJev.Password == PwMask ? null : StJev.Password, StHide.IsChecked == true);
        StSet(r.Msg, !r.Ok);
        RefreshLoginButtons();
    }

    void ScSave_Click(object sender, RoutedEventArgs e)
    {
        var r = _api.SaveScareLogin(ScId.Text, ScPw.Password == PwMask ? null : ScPw.Password, ScCert.Text,
                                    ScCertPw.Password == PwMask ? null : ScCertPw.Password);
        ScMsg.Text = r.Msg;
        ScMsg.Foreground = r.Ok ? Res("Muted") : Res("Danger");
        if (r.Ok)
        {
            ScPw.Password = PwMask;
            ScCertPw.Password = PwMask;
        }
        RefreshLoginButtons();
    }

    /// <summary>로그인 정보가 없을 때만 [맞광 열기]·[s-care 열기]를 보인다 (있으면 작업할 때 알아서 켜고 로그인한다).</summary>
    void RefreshLoginButtons()
    {
        var g = CareHelper.Credentials.Load() == null ? Visibility.Visible : Visibility.Collapsed;
        foreach (var b in new[] { GOpen1, GOpen2, GOpen3, GOpen4, AbGOpen }) if (b != null) b.Visibility = g;
        var s = CareHelper.Credentials.LoadScare() == null ? Visibility.Visible : Visibility.Collapsed;
        foreach (var b in new[] { ScOpen1, ScOpen2, ScOpen3, AbScOpen }) if (b != null) b.Visibility = s;
    }

    void GOpen_Click(object sender, RoutedEventArgs e)
    {
        var err = _api.OpenChrome();
        Toaster(err ?? "맞광 크롬 창을 여는 중이에요. 창에서 로그인해 주세요.");
    }

    void ScShow_Click(object sender, RoutedEventArgs e)
    {
        var err = _api.ScareOpen();
        ScMsg.Text = err ?? "s-care 창을 여는 중...";
        ScMsg.Foreground = err != null ? Res("Danger") : Res("Muted");
    }

    void ScDelete_Click(object sender, RoutedEventArgs e)
    {
        ScMsg.Text = _api.DeleteScareLogin();
        ScMsg.Foreground = Res("Muted");
        ScId.Text = ScCert.Text = "";
        ScPw.Password = ScCertPw.Password = "";
        RefreshLoginButtons();
    }

    void StChrome_Click(object sender, RoutedEventArgs e)
    {
        var err = _api.OpenChrome();
        StSet(err ?? "크롬 창을 여는 중...");
    }

    void StDelete_Click(object sender, RoutedEventArgs e)
    {
        StSet(_api.DeleteLogin());
        StId.Text = "";
        StPw.Password = "";
        RefreshLoginButtons();
    }

    static readonly Regex LogErr = new(@"\[줄 삭제\]|실패|오류");
    static readonly Regex LogOk = new("저장 완료|성공|받았어요");
    static readonly Regex LogMuted = new(@"^\s{2,}|^\(");
}
