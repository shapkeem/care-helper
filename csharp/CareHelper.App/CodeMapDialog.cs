using System.Windows;
using System.Windows.Controls;
using CareHelper.Plan;

namespace CareHelper.App;

/// <summary>[코드 수정] 창: 옛날 코드 → 현재 코드 목록을 고치고 저장한다.</summary>
sealed class CodeMapDialog : Window
{
    readonly StackPanel _rows = new();

    CodeMapDialog(Window owner)
    {
        Owner = owner;
        Title = AppInfo.AppName;
        Width = 400;
        Height = 560;
        ResizeMode = ResizeMode.CanResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = System.Windows.Media.Brushes.White;

        var root = new DockPanel { Margin = new Thickness(16) };
        var title = new TextBlock { Text = "코드 수정", FontSize = 15, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 10) };
        DockPanel.SetDock(title, Dock.Top);
        root.Children.Add(title);

        var head = Row("옛날 코드", "현재 코드", header: true);
        DockPanel.SetDock(head, Dock.Top);
        root.Children.Add(head);

        var btns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        var save = new Button { Style = (Style)Application.Current.Resources["BtnSmallPrimary"], Content = "저장", IsDefault = true };
        save.Click += (_, _) => Save();
        var close = new Button { Style = (Style)Application.Current.Resources["BtnSmall"], Content = "닫기", IsCancel = true, Margin = new Thickness(6, 0, 0, 0) };
        btns.Children.Add(save);
        btns.Children.Add(close);
        DockPanel.SetDock(btns, Dock.Bottom);
        root.Children.Add(btns);

        var add = new Button { Style = (Style)Application.Current.Resources["BtnSmall"], Content = "+ 줄 추가", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0) };
        add.Click += (_, _) =>
        {
            var r = Row("", "");
            _rows.Children.Add(r);
            ((TextBox)((Grid)r).Children[0]).Focus();
        };
        DockPanel.SetDock(add, Dock.Bottom);
        root.Children.Add(add);

        foreach (var (o, n) in PlanCodes.LoadCodeMap())
            _rows.Children.Add(Row(o, n));
        root.Children.Add(new ScrollViewer { Content = _rows, VerticalScrollBarVisibility = ScrollBarVisibility.Visible });
        Content = root;
    }

    Grid Row(string oldCode, string newCode, bool header = false)
    {
        var g = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        if (header)
        {
            var a = new TextBlock { Text = oldCode, FontSize = 12, Foreground = (System.Windows.Media.Brush)Application.Current.Resources["Muted"] };
            var b = new TextBlock { Text = newCode, FontSize = 12, Foreground = (System.Windows.Media.Brush)Application.Current.Resources["Muted"] };
            Grid.SetColumn(b, 2);
            g.Children.Add(a);
            g.Children.Add(b);
            var ph = new Button { Style = (Style)Application.Current.Resources["BtnTiny"], Content = "✕", Margin = new Thickness(6, 0, 0, 0), Visibility = Visibility.Hidden };
            Grid.SetColumn(ph, 3);
            g.Children.Add(ph);
            g.Margin = new Thickness(0, 0, SystemParameters.VerticalScrollBarWidth, 4);
            return g;
        }
        var oldBox = new TextBox { Text = oldCode, Padding = new Thickness(4, 3, 4, 3) };
        var arrow = new TextBlock { Text = "→", HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var newBox = new TextBox { Text = newCode, Padding = new Thickness(4, 3, 4, 3) };
        var del = new Button { Style = (Style)Application.Current.Resources["BtnTiny"], Content = "✕", Margin = new Thickness(6, 0, 0, 0) };
        del.Click += (_, _) => _rows.Children.Remove(g);
        Grid.SetColumn(arrow, 1);
        Grid.SetColumn(newBox, 2);
        Grid.SetColumn(del, 3);
        g.Children.Add(oldBox);
        g.Children.Add(arrow);
        g.Children.Add(newBox);
        g.Children.Add(del);
        return g;
    }

    void Save()
    {
        var list = new List<(string, string)>();
        foreach (var child in _rows.Children)
        {
            var g = (Grid)child;
            var o = PlanValues.CleanServiceCode(((TextBox)g.Children[0]).Text);
            var n = PlanValues.CleanServiceCode(((TextBox)g.Children[2]).Text);
            if (o.Length == 0 && n.Length == 0) continue;
            if (o.Length == 0 || n.Length == 0)
            {
                MessageBox.Show(this, "옛날 코드와 현재 코드를 둘 다 적어 주세요.", AppInfo.AppName);
                return;
            }
            if (!PlanCodes.ServiceCodes.ContainsKey(n))
            {
                MessageBox.Show(this, $"현재 코드 '{n}'는 코드표에 없어요.", AppInfo.AppName);
                return;
            }
            list.Add((o, n));
        }
        PlanCodes.SaveCodeMap(list);
        DialogResult = true;
    }

    public static void Show(Window owner) => new CodeMapDialog(owner).ShowDialog();

    internal static CodeMapDialog Create(Window owner) => new(owner);
}
