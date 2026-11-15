using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FastPsd.Core.Psd;
using FastPsd.Core.Settings;

namespace YMM4FastPsd.UI;

/// <summary>名前を入力するだけの小さなダイアログ</summary>
internal sealed class InputDialog : Window
{
    readonly TextBox _box;
    public string Result => _box.Text.Trim();

    InputDialog(string title, string message, string initial)
    {
        Title = title;
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        var panel = new StackPanel { Margin = new Thickness(12), MinWidth = 320 };
        panel.Children.Add(new TextBlock { Text = message, Margin = new Thickness(0, 0, 0, 6) });
        _box = new TextBox { Text = initial };
        panel.Children.Add(_box);
        panel.Children.Add(Buttons(this, () => Result.Length > 0));
        Content = panel;
        Loaded += (_, _) => { _box.Focus(); _box.SelectAll(); };
    }

    public static string? Ask(DependencyObject? owner, string title, string message, string initial = "")
    {
        var d = new InputDialog(title, message, initial) { Owner = owner == null ? null : GetWindow(owner) };
        return d.ShowDialog() == true ? d.Result : null;
    }

    internal static StackPanel Buttons(Window w, Func<bool> canOk)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        var ok = new Button { Content = "OK", IsDefault = true, MinWidth = 80, Margin = new Thickness(0, 0, 8, 0) };
        ok.Click += (_, _) => { if (canOk()) w.DialogResult = true; };
        var cancel = new Button { Content = "キャンセル", IsCancel = true, MinWidth = 80 };
        row.Children.Add(ok);
        row.Children.Add(cancel);
        return row;
    }
}

/// <summary>
/// 口パク・目パチのコマを選ぶダイアログ。
/// 候補は、対象がフォルダならその中身、レイヤーなら同じフォルダの要素。チェックしたものを上から順にコマとして使う。
/// </summary>
internal sealed class FrameSetupDialog : Window
{
    sealed class Row
    {
        public required PsdLayer Layer { get; init; }
        public bool IsChecked { get; set; }
        public ImageSource? Thumbnail { get; init; }
        public string Name => Layer.Name;
    }

    readonly ObservableCollection<Row> _rows = [];
    readonly ListBox _list;
    readonly bool _blink;
    TextBox? _frameLength, _min, _max;
    RadioButton? _random;

    public List<string> Frames => _rows.Where(r => r.IsChecked).Select(r => r.Layer.Key).ToList();
    public int FrameLength { get; private set; } = 1;
    public bool RandomInterval { get; private set; } = true;
    public double IntervalMin { get; private set; } = 1;
    public double IntervalMax { get; private set; } = 2;

    public FrameSetupDialog(PsdFile psd, PsdLayer target, IReadOnlyList<string> currentFrames, bool blink,
        BlinkSetting? currentBlink, Func<PsdLayer, ImageSource?> thumb)
    {
        _blink = blink;
        Title = (blink ? "目パチの設定 - " : "口パクの設定 - ") + target.Name;
        Width = 420;
        Height = blink ? 640 : 540;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        var candidates = target.IsGroup ? target.Children : (target.Parent?.Children ?? psd.Roots);
        foreach (var key in currentFrames)
            if (psd.ByKey.TryGetValue(key, out var l) && candidates.Contains(l))
                _rows.Add(new Row { Layer = l, IsChecked = true, Thumbnail = thumb(l) });
        foreach (var l in candidates)
            if (_rows.All(r => r.Layer != l))
                _rows.Add(new Row { Layer = l, IsChecked = false, Thumbnail = thumb(l) });

        var root = new DockPanel { Margin = new Thickness(12) };
        var help = new TextBlock
        {
            Text = blink
                ? "コマにする要素にチェックを入れ、上から「開 → 半 → 閉」の順に並べてください（2枚以上）。\n閉の次は、通常の開いた目に戻ります。"
                : "コマにする要素にチェックを入れ、上から「開 → 閉」の順に並べてください（2枚以上）。\n声の大きさを、感度までの範囲でコマ数に均等に分けます。",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 8),
        };
        DockPanel.SetDock(help, Dock.Top);
        root.Children.Add(help);

        var buttons = InputDialog.Buttons(this, Validate);
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);

        if (blink)
        {
            var b = currentBlink ?? new BlinkSetting();
            var opts = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
            _frameLength = AddNumber(opts, "1コマの長さ（フレーム）", b.FrameLength.ToString(CultureInfo.InvariantCulture));
            var modeRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
            var fixedRb = new RadioButton { Content = "固定", GroupName = "interval", IsChecked = !b.RandomInterval, Margin = new Thickness(0, 0, 12, 0) };
            _random = new RadioButton { Content = "ランダム", GroupName = "interval", IsChecked = b.RandomInterval };
            modeRow.Children.Add(new TextBlock { Text = "間隔: ", VerticalAlignment = VerticalAlignment.Center });
            modeRow.Children.Add(fixedRb);
            modeRow.Children.Add(_random);
            opts.Children.Add(modeRow);
            _min = AddNumber(opts, "間隔（秒）／ランダムの最小", b.IntervalMinSeconds.ToString(CultureInfo.InvariantCulture));
            _max = AddNumber(opts, "ランダムの最大（秒）", b.IntervalMaxSeconds.ToString(CultureInfo.InvariantCulture));
            DockPanel.SetDock(opts, Dock.Bottom);
            root.Children.Add(opts);
        }

        var side = new StackPanel { Margin = new Thickness(8, 0, 0, 0) };
        var up = new Button { Content = "▲ 上へ", Margin = new Thickness(0, 0, 0, 4), Padding = new Thickness(8, 2, 8, 2) };
        var down = new Button { Content = "▼ 下へ", Padding = new Thickness(8, 2, 8, 2) };
        up.Click += (_, _) => Move(-1);
        down.Click += (_, _) => Move(1);
        side.Children.Add(up);
        side.Children.Add(down);
        DockPanel.SetDock(side, Dock.Right);
        root.Children.Add(side);

        _list = new ListBox { ItemsSource = _rows, ItemTemplate = RowTemplate() };
        root.Children.Add(_list);
        Content = root;
    }

    static TextBox AddNumber(Panel parent, string label, string value)
    {
        var row = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
        var tb = new TextBlock { Text = label, Width = 200, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(tb, Dock.Left);
        row.Children.Add(tb);
        var box = new TextBox { Text = value };
        row.Children.Add(box);
        parent.Children.Add(row);
        return box;
    }

    void Move(int delta)
    {
        int i = _list.SelectedIndex;
        int j = i + delta;
        if (i < 0 || j < 0 || j >= _rows.Count) return;
        _rows.Move(i, j);
        _list.SelectedIndex = j;
    }

    bool Validate()
    {
        if (Frames.Count < 2)
        {
            MessageBox.Show(this, "コマは2枚以上選んでください。", Title);
            return false;
        }
        if (!_blink) return true;
        if (!int.TryParse(_frameLength!.Text, out var fl) || fl < 1 ||
            !double.TryParse(_min!.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var mn) || mn <= 0 ||
            !double.TryParse(_max!.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var mx) || mx < mn)
        {
            MessageBox.Show(this, "1コマの長さは1以上の整数、間隔は0より大きい秒数（最大は最小以上）で入力してください。", Title);
            return false;
        }
        FrameLength = fl;
        RandomInterval = _random!.IsChecked == true;
        IntervalMin = mn;
        IntervalMax = mx;
        return true;
    }

    static DataTemplate RowTemplate() => (DataTemplate)System.Windows.Markup.XamlReader.Parse("""
        <DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
          <StackPanel Orientation="Horizontal">
            <CheckBox IsChecked="{Binding IsChecked, Mode=TwoWay}" VerticalAlignment="Center" Margin="0,0,6,0"/>
            <Image Source="{Binding Thumbnail}" Width="32" Height="32" Margin="0,1,6,1" RenderOptions.BitmapScalingMode="HighQuality"/>
            <TextBlock Text="{Binding Name}" VerticalAlignment="Center"/>
          </StackPanel>
        </DataTemplate>
        """);
}
