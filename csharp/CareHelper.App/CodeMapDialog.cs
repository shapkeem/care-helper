using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CareHelper.Plan;

namespace CareHelper.App;

/// <summary>[코드 수정] 창: 옛날 코드 → 현재 코드 목록과 코드 이름을 표에서 고치고 저장한다.</summary>
sealed class CodeMapDialog : Window
{
    readonly StackPanel _rows = new();
    readonly Dictionary<TextBox, TextBox> _nameOf = new();
    static readonly GridLength[] Cols =
    {
        new(84), new(1, GridUnitType.Star), new(30), new(84), new(1, GridUnitType.Star), new(40),
    };

    static Brush Res(string key) => (Brush)Application.Current.Resources[key];

    CodeMapDialog(Window owner)
    {
        Owner = owner;
        Title = AppInfo.DisplayName;
        Width = 900;
        Height = 640;
        ResizeMode = ResizeMode.CanResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Brushes.White;

        var root = new DockPanel { Margin = new Thickness(20, 18, 20, 16) };
        var title = new TextBlock { Text = "코드 수정", FontSize = 18, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 12) };
        DockPanel.SetDock(title, Dock.Top);
        root.Children.Add(title);

        var bottom = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
        var add = new Button { Style = (Style)Application.Current.Resources["BtnSmall"], Content = "+ 줄 추가" };
        add.Click += (_, _) =>
        {
            var r = Row("", "");
            _rows.Children.Add(r);
            (((TextBox, TextBox))r.Tag).Item1.Focus();
            r.BringIntoView();
        };
        var btns = new StackPanel { Orientation = Orientation.Horizontal };
        var save = new Button { Style = (Style)Application.Current.Resources["BtnSmallPrimary"], Content = "저장", IsDefault = true };
        save.Click += (_, _) => Save();
        var close = new Button { Style = (Style)Application.Current.Resources["BtnSmall"], Content = "닫기", IsCancel = true, Margin = new Thickness(6, 0, 0, 0) };
        btns.Children.Add(save);
        btns.Children.Add(close);
        DockPanel.SetDock(btns, Dock.Right);
        bottom.Children.Add(btns);
        bottom.Children.Add(new ContentControl { Content = add, HorizontalAlignment = HorizontalAlignment.Left });
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(bottom);

        // 표: 머리줄 + 줄들 (테두리 하나로 감싼다)
        var table = new DockPanel();
        var head = HeaderRow();
        DockPanel.SetDock(head, Dock.Top);
        table.Children.Add(head);
        foreach (var (o, n) in PlanCodes.LoadCodeMap())
            _rows.Children.Add(Row(o, n));
        table.Children.Add(new ScrollViewer { Content = _rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        root.Children.Add(new Border
        {
            BorderBrush = Res("Line"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10),
            ClipToBounds = true, Child = table,
        });
        Content = root;
    }

    static Grid NewGrid()
    {
        var g = new Grid();
        foreach (var w in Cols) g.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
        return g;
    }

    Border HeaderRow()
    {
        var g = NewGrid();
        string[] heads = { "옛날 코드", "서비스 이름", "", "현재 코드", "서비스 이름" };
        for (int c = 0; c < heads.Length; c++)
        {
            var t = new TextBlock { Text = heads[c], FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Res("Muted"),
                                    Margin = new Thickness(10, 9, 6, 9) };
            Grid.SetColumn(t, c);
            g.Children.Add(t);
        }
        return new Border { Background = Res("Card"), BorderBrush = Res("Line"), BorderThickness = new Thickness(0, 0, 0, 1), Child = g,
                            Padding = new Thickness(0, 0, SystemParameters.VerticalScrollBarWidth, 0) };
    }

    /// <summary>표 칸 하나 (테두리 없는 입력칸, 누르면 칸이 옅은 파랑)</summary>
    static Border Cell(TextBox box)
    {
        box.Style = (Style)Application.Current.Resources["PlainBox"];
        var b = new Border { Child = box, Padding = new Thickness(10, 0, 6, 0), Background = Brushes.Transparent };
        box.GotKeyboardFocus += (_, _) => b.Background = new SolidColorBrush(Color.FromRgb(0xEF, 0xF6, 0xFF));
        box.LostKeyboardFocus += (_, _) => b.Background = Brushes.Transparent;
        return b;
    }

    Border Row(string oldCode, string newCode)
    {
        var g = NewGrid();
        var oldBox = new TextBox { Text = oldCode, FontWeight = FontWeights.SemiBold };
        var newBox = new TextBox { Text = newCode, FontWeight = FontWeights.SemiBold };
        var oldName = NameBox(oldBox);
        var newName = NameBox(newBox);
        var arrow = new TextBlock { Text = "→", Foreground = Res("Muted"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var del = new Button { Style = (Style)Application.Current.Resources["BtnTiny"], Content = "✕", VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        UIElement[] cells = { Cell(oldBox), Cell(oldName), arrow, Cell(newBox), Cell(newName), del };
        for (int c = 0; c < cells.Length; c++)
        {
            Grid.SetColumn(cells[c], c);
            g.Children.Add(cells[c]);
        }
        var row = new Border { Child = g, MinHeight = 38, BorderBrush = Res("Line"), BorderThickness = new Thickness(0, 0, 0, 1), Tag = (oldBox, newBox) };
        del.Click += (_, _) =>
        {
            var o = oldBox.Text.Trim();
            var n = newBox.Text.Trim();
            if (o.Length > 0 || n.Length > 0)
            {
                var label = $"{(o.Length > 0 ? o : "(빈칸)")} → {(n.Length > 0 ? n : "(빈칸)")}";
                if (MessageBox.Show(this, $"'{label}' 줄을 지울까요?", AppInfo.DisplayName, MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                    return;
            }
            _rows.Children.Remove(row);
        };
        return row;
    }

    /// <summary>코드 옆 서비스 이름 칸. 코드표에 있는 코드를 적으면 이름이 채워지고, 이름은 고칠 수 있다.</summary>
    TextBox NameBox(TextBox code)
    {
        var name = new TextBox { Foreground = Res("Muted") };
        string auto = "";
        void Upd()
        {
            var c = PlanValues.CleanServiceCode(code.Text);
            var known = c.Length > 0 && PlanCodes.ServiceCodes.TryGetValue(c, out var n) ? n : "";
            if (known.Length > 0 || name.Text == auto) name.Text = known; // 직접 적은 이름은 지우지 않는다
            auto = known;
        }
        code.TextChanged += (_, _) => Upd();
        Upd();
        _nameOf[code] = name;
        return name;
    }

    void Save()
    {
        var list = new List<(string, string)>();
        var names = new Dictionary<string, string>();
        foreach (var child in _rows.Children)
        {
            var (ob, nb) = ((TextBox, TextBox))((Border)child).Tag;
            var o = PlanValues.CleanServiceCode(ob.Text);
            var n = PlanValues.CleanServiceCode(nb.Text);
            var oName = _nameOf[ob].Text.Trim();
            var nName = _nameOf[nb].Text.Trim();
            if (o.Length == 0 && n.Length == 0) continue;
            if (o.Length == 0 || n.Length == 0)
            {
                MessageBox.Show(this, "옛날 코드와 현재 코드를 둘 다 적어 주세요.", AppInfo.DisplayName);
                return;
            }
            if (nName.Length == 0)
            {
                MessageBox.Show(this, $"현재 코드 '{n}'의 이름을 적어 주세요.", AppInfo.DisplayName);
                return;
            }
            if (oName.Length > 0) names[o] = oName;
            names[n] = nName;
            list.Add((o, n));
        }
        PlanCodes.SaveCodeMap(list, names);
        DialogResult = true;
    }

    public static void Show(Window owner) => new CodeMapDialog(owner).ShowDialog();

    internal static CodeMapDialog Create(Window owner) => new(owner);
}
