using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using FastPsd.Core.Psd;
using FastPsd.Core.Settings;

namespace YMM4FastPsd.UI;

/// <summary>左の一覧の1行（PSDの要素、または「対象と同じフォルダ」「PSD全体」の見出し）</summary>
internal sealed class PickNode : INotifyPropertyChanged
{
    public PsdLayer? Layer { get; init; }
    public required string Label { get; init; }
    public ObservableCollection<PickNode> Children { get; } = [];
    public ImageSource? Thumbnail { get; init; }
    public bool IsHeader => Layer == null;
    public Visibility FolderIconVisibility => Layer?.IsGroup == true ? Visibility.Visible : Visibility.Collapsed;
    public Visibility ThumbVisibility => Layer != null && !Layer.IsGroup ? Visibility.Visible : Visibility.Collapsed;
    public FontWeight Weight => IsHeader ? FontWeights.Bold : FontWeights.Normal;
    /// <summary>選べない要素（相手のいる反転用の要素とその中身）。薄く表示し、ドラッグ・ダブルクリックで入れられない</summary>
    public bool IsDisabled { get; init; }
    public double Dim => IsHeader ? 0.75 : IsDisabled ? 0.35 : 1.0;

    bool _isExpanded;
    public bool IsExpanded { get => _isExpanded; set { if (_isExpanded != value) { _isExpanded = value; OnChanged(); } } }

    public event PropertyChangedEventHandler? PropertyChanged;
    void OnChanged([CallerMemberName] string? n = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
}

/// <summary>右の欄の1つ（コマ、または母音の口）</summary>
internal sealed class PickedItem : INotifyPropertyChanged
{
    PsdLayer? _layer;
    public PsdLayer? Layer
    {
        get => _layer;
        set { _layer = value; OnChanged(); OnChanged(nameof(Name)); OnChanged(nameof(Thumbnail)); OnChanged(nameof(Path)); OnChanged(nameof(FolderIconVisibility)); OnChanged(nameof(ThumbVisibility)); }
    }
    public Func<PsdLayer, ImageSource?>? Thumb { get; init; }
    public string Name => _layer?.Name ?? "（未設定）";
    /// <summary>どのフォルダの要素か（同じ名前の口がフォルダ違いである場合に見分ける）</summary>
    public string Path => _layer?.Parent == null ? "" : _layer.Parent.Key;
    public ImageSource? Thumbnail => _layer == null || _layer.IsGroup ? null : Thumb?.Invoke(_layer);
    public Visibility FolderIconVisibility => _layer?.IsGroup == true ? Visibility.Visible : Visibility.Collapsed;
    public Visibility ThumbVisibility => _layer != null && !_layer.IsGroup ? Visibility.Visible : Visibility.Collapsed;

    string _label = "";
    /// <summary>番号や「あ」などの欄の名前</summary>
    public string Label { get => _label; set { if (_label != value) { _label = value; OnChanged(); } } }

    // ---- 連動差分（v1.4.1。目パチのコマだけ） ----
    List<string> _links = [];
    /// <summary>このコマと一緒にオン・オフする要素のキー（PSD の順）</summary>
    public List<string> Links { get => _links; set { _links = value; OnChanged(); OnChanged(nameof(LinkText)); } }
    /// <summary>「差分を追加」を押したとき（null なら、ボタンを出さない）</summary>
    public System.Windows.Input.ICommand? AddLinkCommand { get; init; }
    public Visibility LinkVisibility => AddLinkCommand == null ? Visibility.Collapsed : Visibility.Visible;
    /// <summary>連動差分の件数（ユーザーの選択。中身は「差分を追加」の画面で見る）</summary>
    public string LinkText => _links.Count == 0 ? "" : $"連動 {_links.Count}";

    public event PropertyChangedEventHandler? PropertyChanged;
    void OnChanged([CallerMemberName] string? n = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
}

/// <summary>
/// 口パク・目パチ・母音口パクの設定画面の共通部分。
/// 左: PSDのレイヤー一覧（上に「対象と同じフォルダ」、下に「PSD全体」）。
/// 右: 選んだもの（派生クラスが作る）。
/// 操作: 左クリックのドラッグで左から右の欄へ入れる。右の欄の中で並べ替える。右から外へドラッグすると外す。ダブルクリックでも入れる。
/// </summary>
internal abstract class LayerPickDialogBase : Window
{
    protected const string LayerFormat = "YMM4FastPsd.PickLayer";
    protected const string PickedFormat = "YMM4FastPsd.PickedItem";

    protected readonly PsdFile Psd;
    protected readonly PsdLayer Target;
    protected readonly Func<PsdLayer, ImageSource?> Thumb;
    protected readonly TreeView Tree;

    Point _dragStart;
    PickNode? _dragNode;
    bool _dragEscaped;

    readonly IReadOnlySet<int> _disabled;

    /// <summary>選べない要素か（その要素か親フォルダが、相手のいる反転用の要素）</summary>
    protected static bool IsDisabledLayer(PsdLayer layer, IReadOnlySet<int>? disabled)
    {
        if (disabled == null) return false;
        for (var l = layer; l != null; l = l.Parent)
            if (disabled.Contains(l.Index)) return true;
        return false;
    }

    protected LayerPickDialogBase(PsdFile psd, PsdLayer target, Func<PsdLayer, ImageSource?> thumb, IReadOnlySet<int>? disabled)
    {
        _disabled = disabled ?? new HashSet<int>();
        Psd = psd;
        Target = target;
        Thumb = thumb;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.CanResizeWithGrip;
        AllowDrop = true;
        // 右の欄の外（左の一覧を含む）に落としたら外す
        DragOver += (_, e) =>
        {
            e.Effects = e.Data.GetDataPresent(PickedFormat) ? DragDropEffects.Move : DragDropEffects.None;
            e.Handled = true;
        };
        Drop += (_, e) =>
        {
            if (e.Data.GetData(PickedFormat) is PickedItem item) RemovePicked(item);
            e.Handled = true;
        };

        Tree = new TreeView { ItemTemplate = TreeTemplate(), MinWidth = 220 };
        VirtualizingPanel.SetIsVirtualizing(Tree, true);
        VirtualizingPanel.SetVirtualizationMode(Tree, VirtualizationMode.Recycling);
        Tree.ItemsSource = BuildTree();
        Tree.PreviewMouseLeftButtonDown += OnTreeMouseDown;
        Tree.PreviewMouseMove += OnTreeMouseMove;
        Loaded += (_, _) =>
        {
            // テーマの TreeViewItem の見た目を保ったまま、開閉の状態だけ結び付ける
            var style = new Style(typeof(TreeViewItem), TryFindResource(typeof(TreeViewItem)) as Style);
            style.Setters.Add(new Setter(TreeViewItem.IsExpandedProperty, new System.Windows.Data.Binding(nameof(PickNode.IsExpanded)) { Mode = System.Windows.Data.BindingMode.TwoWay }));
            Tree.ItemContainerStyle = style;
        };
    }

    /// <summary>左の一覧で選んだ要素を右に入れる（ダブルクリック）</summary>
    protected abstract void OnPick(PsdLayer layer);
    /// <summary>右の欄から外す</summary>
    protected abstract void RemovePicked(PickedItem item);

    List<PickNode> BuildTree()
    {
        var nearList = Target.IsGroup ? Target.Children : (Target.Parent?.Children ?? Psd.Roots);
        var near = new PickNode
        {
            Label = Target.IsGroup ? $"「{Target.Name}」の中" : Target.Parent == null ? "最上位（対象と同じ階層）" : $"「{Target.Parent.Name}」の中（対象と同じフォルダ）",
            IsExpanded = true,
        };
        foreach (var l in nearList) near.Children.Add(Node(l, expandTo: null));
        var all = new PickNode { Label = "PSD全体", IsExpanded = true };
        var ancestors = new HashSet<PsdLayer>();
        for (var p = Target.Parent; p != null; p = p.Parent) ancestors.Add(p);
        foreach (var l in Psd.Roots) all.Children.Add(Node(l, ancestors));
        return [near, all];
    }

    PickNode Node(PsdLayer l, HashSet<PsdLayer>? expandTo, bool parentDisabled = false)
    {
        bool disabled = parentDisabled || _disabled.Contains(l.Index);
        var n = new PickNode { Layer = l, Label = l.Name, Thumbnail = l.IsGroup ? null : Thumb(l), IsExpanded = expandTo?.Contains(l) == true, IsDisabled = disabled };
        foreach (var c in l.Children) n.Children.Add(Node(c, expandTo, disabled));
        return n;
    }

    static PickNode? NodeAt(DependencyObject? d)
    {
        while (d != null && d is not TreeViewItem) d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        return (d as TreeViewItem)?.DataContext as PickNode;
    }

    void OnTreeMouseDown(object sender, MouseButtonEventArgs e)
    {
        var node = NodeAt(e.OriginalSource as DependencyObject);
        if (e.OriginalSource is DependencyObject src && FindAncestor<ToggleButton>(src) != null) { _dragNode = null; return; } // 開閉の三角
        _dragNode = node?.Layer == null || node.IsDisabled ? null : node;
        _dragStart = e.GetPosition(this);
        if (e.ClickCount == 2 && node?.Layer != null && !node.IsDisabled)
        {
            OnPick(node.Layer);
            _dragNode = null;
            e.Handled = true; // フォルダが開閉しないように
        }
    }

    void OnTreeMouseMove(object sender, MouseEventArgs e)
    {
        if (_dragNode?.Layer == null || e.LeftButton != MouseButtonState.Pressed) return;
        var d = e.GetPosition(this) - _dragStart;
        if (Math.Abs(d.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(d.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        var layer = _dragNode.Layer;
        _dragNode = null;
        DragDrop.DoDragDrop(Tree, new DataObject(LayerFormat, layer), DragDropEffects.Copy);
    }

    /// <summary>右の欄の要素をドラッグし始める。外（ウィンドウの外も含む）に落としたら外す。Esc で取り消したときは何もしない。</summary>
    protected void StartPickedDrag(FrameworkElement source, PickedItem item)
    {
        _dragEscaped = false;
        void Query(object? s, QueryContinueDragEventArgs e) { if (e.EscapePressed) _dragEscaped = true; }
        source.QueryContinueDrag += Query;
        try
        {
            var result = DragDrop.DoDragDrop(source, new DataObject(PickedFormat, item), DragDropEffects.Move);
            if (result == DragDropEffects.None && !_dragEscaped && !IsMouseOverWindow()) RemovePicked(item);
        }
        finally { source.QueryContinueDrag -= Query; }
    }

    bool IsMouseOverWindow()
    {
        var p = Mouse.GetPosition(this);
        return p.X >= 0 && p.Y >= 0 && p.X < ActualWidth && p.Y < ActualHeight;
    }

    protected static T? FindAncestor<T>(DependencyObject? d) where T : DependencyObject
    {
        while (d != null && d is not T) d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        return d as T;
    }

    protected PsdLayer? LayerFrom(DragEventArgs e) =>
        e.Data.GetData(LayerFormat) as PsdLayer ?? (e.Data.GetData(PickedFormat) as PickedItem)?.Layer;

    protected static TextBlock Help(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };

    /// <summary>左の一覧と右の欄を左右に並べる（間の境目はドラッグで動かせる）</summary>
    protected Grid SplitLayout(UIElement right)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 160 });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 200 });
        var leftPanel = new DockPanel();
        var leftTitle = new TextBlock { Text = "PSDのレイヤー（ドラッグして右へ）", Margin = new Thickness(0, 0, 0, 4), Opacity = 0.8 };
        DockPanel.SetDock(leftTitle, Dock.Top);
        leftPanel.Children.Add(leftTitle);
        leftPanel.Children.Add(Tree);
        Grid.SetColumn(leftPanel, 0);
        grid.Children.Add(leftPanel);
        var splitter = new GridSplitter { Width = 6, HorizontalAlignment = HorizontalAlignment.Stretch, Background = Brushes.Transparent };
        Grid.SetColumn(splitter, 1);
        grid.Children.Add(splitter);
        Grid.SetColumn((FrameworkElement)right, 2);
        grid.Children.Add(right);
        return grid;
    }

    static HierarchicalDataTemplate TreeTemplate() => (HierarchicalDataTemplate)System.Windows.Markup.XamlReader.Parse("""
        <HierarchicalDataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" ItemsSource="{Binding Children}">
          <StackPanel Orientation="Horizontal" Opacity="{Binding Dim}" Background="Transparent">
            <TextBlock Text="&#xE8B7;" FontFamily="Segoe MDL2 Assets" Visibility="{Binding FolderIconVisibility}" VerticalAlignment="Center" Margin="0,0,4,0"/>
            <Image Source="{Binding Thumbnail}" MaxWidth="44" Height="22" Stretch="Uniform" Visibility="{Binding ThumbVisibility}" Margin="0,0,4,0" RenderOptions.BitmapScalingMode="HighQuality"/>
            <TextBlock Text="{Binding Label}" FontWeight="{Binding Weight}" VerticalAlignment="Center"/>
          </StackPanel>
        </HierarchicalDataTemplate>
        """);

    protected static DataTemplate PickedTemplate() => (DataTemplate)System.Windows.Markup.XamlReader.Parse("""
        <DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
          <DockPanel Background="Transparent" Margin="0,1,0,1">
            <TextBlock Text="{Binding Label}" MinWidth="34" VerticalAlignment="Center" Opacity="0.8" DockPanel.Dock="Left"/>
            <TextBlock Text="&#xE8B7;" FontFamily="Segoe MDL2 Assets" Visibility="{Binding FolderIconVisibility}" VerticalAlignment="Center" Margin="0,0,6,0" DockPanel.Dock="Left"/>
            <Image Source="{Binding Thumbnail}" Width="32" Height="32" Visibility="{Binding ThumbVisibility}" Margin="0,0,6,0" RenderOptions.BitmapScalingMode="HighQuality" DockPanel.Dock="Left"/>
            <StackPanel Orientation="Horizontal" DockPanel.Dock="Right" VerticalAlignment="Center" Visibility="{Binding LinkVisibility}" Margin="6,0,2,0">
              <TextBlock Text="{Binding LinkText}" VerticalAlignment="Center" Opacity="0.8" Margin="0,0,6,0"/>
              <Button Content="差分を追加" Command="{Binding AddLinkCommand}" Padding="6,1,6,1" VerticalAlignment="Center" ToolTip="このコマと一緒にオン・オフする差分（白目など）を選びます。このコマが出ているときはオン、ほかのコマが出ているときはオフになります（「!」「*」ルールは無視）"/>
            </StackPanel>
            <StackPanel VerticalAlignment="Center">
              <TextBlock Text="{Binding Name}"/>
              <TextBlock Text="{Binding Path}" FontSize="10" Opacity="0.6"/>
            </StackPanel>
          </DockPanel>
        </DataTemplate>
        """);
}

/// <summary>並べ替えの差し込み位置を示す線</summary>
internal sealed class InsertLineAdorner : Adorner
{
    double _y = -1;
    public InsertLineAdorner(UIElement e) : base(e) { IsHitTestVisible = false; }
    public double Y { get => _y; set { _y = value; InvalidateVisual(); } }
    protected override void OnRender(DrawingContext dc)
    {
        if (_y < 0) return;
        var pen = new Pen(new SolidColorBrush(Color.FromRgb(0x6F, 0xA8, 0xFF)), 2);
        pen.Freeze();
        dc.DrawLine(pen, new Point(2, _y), new Point(((FrameworkElement)AdornedElement).ActualWidth - 2, _y));
    }
}

/// <summary>
/// 口パク・目パチのコマを選ぶ画面。右の一覧の上から「開 → 閉」（目パチは「開 → 半 → 閉」）の順にコマとして使う。
/// </summary>
internal sealed class FrameSetupDialog : LayerPickDialogBase
{
    readonly ObservableCollection<PickedItem> _frames = [];
    readonly ListBox _list;
    readonly bool _blink;
    InsertLineAdorner? _adorner;
    TextBox? _frameLength, _min, _max;
    RadioButton? _random;
    Point _listDragStart;
    PickedItem? _listDragItem;

    public List<string> Frames => _frames.Where(f => f.Layer != null).Select(f => f.Layer!.Key).ToList();
    /// <summary>連動差分（v1.4.1。目パチだけ）。連動差分のあるコマだけを入れる。</summary>
    public Dictionary<string, List<string>> FrameLinks => _frames.Where(f => f.Layer != null && f.Links.Count > 0)
        .GroupBy(f => f.Layer!.Key).ToDictionary(g => g.Key, g => g.First().Links.ToList());
    readonly IReadOnlySet<int>? _disabledSet;
    public int FrameLength { get; private set; } = 1;
    public bool RandomInterval { get; private set; } = true;
    public double IntervalMin { get; private set; } = 1;
    public double IntervalMax { get; private set; } = 2;

    public FrameSetupDialog(PsdFile psd, PsdLayer target, IReadOnlyList<string> currentFrames, bool blink,
        BlinkSetting? currentBlink, Func<PsdLayer, ImageSource?> thumb, IReadOnlySet<int>? disabled = null) : base(psd, target, thumb, disabled)
    {
        _blink = blink;
        _disabledSet = disabled;
        Title = (blink ? "目パチの設定 - " : "口パクの設定 - ") + target.Name;
        Width = 760;
        Height = blink ? 680 : 600;

        foreach (var key in currentFrames)
            if (psd.ByKey.TryGetValue(key, out var l))
            {
                var item = NewItem(l);
                if (blink && currentBlink?.FrameLinks?.TryGetValue(key, out var links) == true)
                    item.Links = links.Where(psd.ByKey.ContainsKey).ToList(); // PSD から消えた要素は落とす
                _frames.Add(item);
            }
        // 新しく設定するときは、右クリックした差分を一番上（開いた目・開いた口のコマ）に入れておく（v1.2.0。ユーザーの依頼）。
        // 設定済みのものを変更するときは、今の設定のまま開く。選べない要素（相手のいる反転用）は入れない。
        if (_frames.Count == 0 && !IsDisabledLayer(target, disabled))
            _frames.Add(NewItem(target));
        Renumber();

        var root = new DockPanel { Margin = new Thickness(12) };
        var help = Help(blink
            ? "左の一覧からコマにする要素をドラッグ（またはダブルクリック）して右へ入れ、上から「開 → 半 → 閉」の順に並べてください（2枚以上）。右の一覧の中でドラッグすると並べ替え、外へドラッグすると外します。閉の次は、通常の開いた目に戻ります。"
            : "左の一覧からコマにする要素をドラッグ（またはダブルクリック）して右へ入れ、上から「開 → 閉」の順に並べてください（2枚以上）。右の一覧の中でドラッグすると並べ替え、外へドラッグすると外します。\n開き具合（声の大きさ × 感度）をコマ数で均等に分けます。感度 100% なら声の大きさ 0.1 で全開です。");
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

        // ---- 右: コマの並び ----
        var right = new DockPanel();
        var title = new TextBlock { Text = blink ? "コマ（上が開いた目 → 下が閉じた目）" : "コマ（上が開いた口 → 下が閉じた口）", Margin = new Thickness(0, 0, 0, 4), Opacity = 0.8 };
        DockPanel.SetDock(title, Dock.Top);
        right.Children.Add(title);
        var side = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
        side.Children.Add(SideButton("▲ 上へ", () => Move(-1)));
        side.Children.Add(SideButton("▼ 下へ", () => Move(1)));
        side.Children.Add(SideButton("外す", () => { if (_list?.SelectedItem is PickedItem p) RemovePicked(p); }));
        DockPanel.SetDock(side, Dock.Bottom);
        right.Children.Add(side);

        _list = new ListBox { ItemsSource = _frames, ItemTemplate = PickedTemplate(), AllowDrop = true, MinHeight = 120 };
        _list.DragOver += OnListDragOver;
        _list.DragLeave += (_, _) => { if (_adorner != null) _adorner.Y = -1; };
        _list.Drop += OnListDrop;
        _list.PreviewMouseLeftButtonDown += (_, e) =>
        {
            _listDragItem = (FindAncestor<ListBoxItem>(e.OriginalSource as DependencyObject))?.DataContext as PickedItem;
            _listDragStart = e.GetPosition(this);
        };
        _list.PreviewMouseMove += (_, e) =>
        {
            if (_listDragItem == null || e.LeftButton != MouseButtonState.Pressed) return;
            var d = e.GetPosition(this) - _listDragStart;
            if (Math.Abs(d.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(d.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            var item = _listDragItem;
            _listDragItem = null;
            StartPickedDrag(_list, item);
            HideLine();
        };
        _list.Loaded += (_, _) =>
        {
            if (_adorner != null) return;
            var layer = AdornerLayer.GetAdornerLayer(_list);
            if (layer == null) return;
            _adorner = new InsertLineAdorner(_list);
            layer.Add(_adorner);
        };
        right.Children.Add(_list);

        root.Children.Add(SplitLayout(right));
        Content = root;
    }

    Button SideButton(string text, Action a)
    {
        var b = new Button { Content = text, Margin = new Thickness(0, 0, 6, 0), Padding = new Thickness(8, 2, 8, 2) };
        b.Click += (_, _) => a();
        return b;
    }

    void Renumber()
    {
        for (int i = 0; i < _frames.Count; i++)
        {
            string tag = _frames.Count < 2 ? "" : i == 0 ? "開" : i == _frames.Count - 1 ? "閉" : _blink ? "半" : "";
            _frames[i].Label = tag.Length > 0 ? $"{i + 1} {tag}" : $"{i + 1}";
        }
    }

    /// <summary>差し込み位置（0〜件数）と、線を引く高さ</summary>
    (int Index, double Y) InsertPosition(DragEventArgs e)
    {
        double lastBottom = 0;
        for (int i = 0; i < _frames.Count; i++)
        {
            if (_list.ItemContainerGenerator.ContainerFromIndex(i) is not ListBoxItem c || !c.IsVisible) continue;
            var top = c.TranslatePoint(new Point(0, 0), _list).Y;
            var h = c.ActualHeight;
            if (e.GetPosition(_list).Y < top + h / 2) return (i, top);
            lastBottom = top + h;
        }
        return (_frames.Count, lastBottom);
    }

    void OnListDragOver(object sender, DragEventArgs e)
    {
        if (LayerFrom(e) == null) { e.Effects = DragDropEffects.None; e.Handled = true; return; }
        e.Effects = e.Data.GetDataPresent(PickedFormat) ? DragDropEffects.Move : DragDropEffects.Copy;
        if (_adorner != null) _adorner.Y = InsertPosition(e).Y;
        e.Handled = true;
    }

    void OnListDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        HideLine();
        var (index, _) = InsertPosition(e);
        if (e.Data.GetData(PickedFormat) is PickedItem moving)
        {
            int from = _frames.IndexOf(moving);
            if (from < 0) return;
            if (index > from) index--;
            if (index != from) _frames.Move(from, index);
            _list.SelectedItem = moving;
        }
        else if (e.Data.GetData(LayerFormat) is PsdLayer layer)
        {
            Insert(layer, index);
        }
        Renumber();
    }

    void HideLine() { if (_adorner != null) _adorner.Y = -1; }

    /// <summary>入れる。同じ要素がすでにあれば、その位置へ動かす（同じコマを2回使わない）。</summary>
    void Insert(PsdLayer layer, int index)
    {
        var existing = _frames.FirstOrDefault(f => f.Layer == layer);
        if (existing != null)
        {
            int from = _frames.IndexOf(existing);
            if (index > from) index--;
            _frames.Move(from, Math.Clamp(index, 0, _frames.Count - 1));
            _list.SelectedItem = existing;
        }
        else
        {
            var item = NewItem(layer);
            _frames.Insert(Math.Clamp(index, 0, _frames.Count), item);
            _list.SelectedItem = item;
        }
        Renumber();
    }

    protected override void OnPick(PsdLayer layer) => Insert(layer, _frames.Count);

    /// <summary>右の欄の1つを作る。目パチなら「差分を追加」ボタンを付ける（v1.4.1）。</summary>
    PickedItem NewItem(PsdLayer layer)
    {
        PickedItem? item = null;
        item = new PickedItem
        {
            Layer = layer,
            Thumb = Thumb,
            AddLinkCommand = _blink ? new RelayCommand(() => EditLinks(item!)) : null,
        };
        return item;
    }

    void EditLinks(PickedItem item)
    {
        if (item.Layer == null) return;
        var d = new LinkPickDialog(Psd, item.Layer, item.Links, Thumb, _disabledSet) { Owner = this };
        if (d.ShowDialog() == true) item.Links = d.Result;
    }

    protected override void RemovePicked(PickedItem item)
    {
        _frames.Remove(item);
        Renumber();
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
        if (i < 0 || j < 0 || j >= _frames.Count) return;
        _frames.Move(i, j);
        _list.SelectedIndex = j;
        Renumber();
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
}

/// <summary>
/// 母音口パクの設定画面。あ・い・う・え・お・無音の6つの欄に、口を1つずつ入れる。
/// 欄をクリックして選んでおくと、ダブルクリックでその欄に入り、次の欄へ進む。
/// </summary>
internal sealed class VowelSetupDialog : LayerPickDialogBase
{
    readonly Dictionary<Vowel, PickedItem> _slots = [];
    readonly Dictionary<Vowel, Border> _slotBorders = [];
    Vowel _selected = Vowel.A;
    Point _slotDragStart;
    PickedItem? _slotDragItem;

    static readonly Brush SelectedBrush = Frozen(Color.FromRgb(0x6F, 0xA8, 0xFF));
    static readonly Brush HoverBrush = Frozen(Color.FromArgb(0x60, 0x6F, 0xA8, 0xFF));

    public VowelLipSyncSetting Result { get; } = new();

    public VowelSetupDialog(PsdFile psd, PsdLayer target, VowelLipSyncSetting? current, Func<PsdLayer, ImageSource?> thumb, IReadOnlySet<int>? disabled = null)
        : base(psd, target, thumb, disabled)
    {
        Title = "母音口パクの設定 - " + target.Name;
        Width = 760;
        Height = 600;
        Result.TargetKey = target.Key;

        var root = new DockPanel { Margin = new Thickness(12) };
        var help = Help(
            "左の一覧から口をドラッグして、あ・い・う・え・お・無音の欄へ入れてください（欄を選んでからダブルクリックでも入ります）。欄の口を外へドラッグすると外します。\n" +
            "口を入れていない母音は無音の口になります。セリフの外と「常に閉じる」も無音の口です。「常に開く」では" +
            (target.IsGroup ? "「あ」の口" : $"対象の「{target.Name}」") + "を出します。");
        DockPanel.SetDock(help, Dock.Top);
        root.Children.Add(help);

        var buttons = InputDialog.Buttons(this, Validate);
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);

        var right = new StackPanel();
        right.Children.Add(new TextBlock { Text = "母音ごとの口", Margin = new Thickness(0, 0, 0, 4), Opacity = 0.8 });
        foreach (var v in VowelLipSyncSetting.SlotOrder)
        {
            PsdLayer? layer = null;
            var key = current?.Get(v) ?? "";
            if (key.Length > 0) psd.ByKey.TryGetValue(key, out layer);
            var item = new PickedItem { Layer = layer, Thumb = thumb, Label = SlotName(v) };
            _slots[v] = item;
            right.Children.Add(SlotRow(v, item));
        }
        var scroll = new ScrollViewer { Content = right, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };

        root.Children.Add(SplitLayout(scroll));
        Content = root;
        UpdateSelection();
    }

    static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    static string SlotName(Vowel v) => v switch
    {
        Vowel.A => "あ", Vowel.I => "い", Vowel.U => "う", Vowel.E => "え", Vowel.O => "お", _ => "無音",
    };

    FrameworkElement SlotRow(Vowel v, PickedItem item)
    {
        var content = new ContentPresenter { Content = item, ContentTemplate = PickedTemplate() };
        var clear = new Button { Content = "×", ToolTip = "この欄の口を外す", Padding = new Thickness(6, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) };
        clear.Click += (_, _) => { item.Layer = null; };
        var dock = new DockPanel();
        DockPanel.SetDock(clear, Dock.Right);
        dock.Children.Add(clear);
        dock.Children.Add(content);
        var border = new Border
        {
            Child = dock,
            BorderThickness = new Thickness(2),
            CornerRadius = new CornerRadius(3),
            Padding = new Thickness(4, 2, 4, 2),
            Margin = new Thickness(0, 0, 0, 4),
            MinHeight = 42,
            Background = Brushes.Transparent,
            AllowDrop = true,
            Cursor = Cursors.Hand,
        };
        _slotBorders[v] = border;
        border.MouseLeftButtonDown += (_, e) =>
        {
            _selected = v;
            UpdateSelection();
            _slotDragItem = item.Layer != null ? item : null;
            _slotDragStart = e.GetPosition(this);
        };
        border.MouseMove += (_, e) =>
        {
            if (_slotDragItem == null || e.LeftButton != MouseButtonState.Pressed) return;
            var d = e.GetPosition(this) - _slotDragStart;
            if (Math.Abs(d.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(d.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            var dragged = _slotDragItem;
            _slotDragItem = null;
            StartPickedDrag(border, dragged);
            UpdateSelection();
        };
        border.DragOver += (_, e) =>
        {
            bool ok = LayerFrom(e) != null && !(e.Data.GetData(PickedFormat) is PickedItem p && p == item);
            e.Effects = ok ? (e.Data.GetDataPresent(PickedFormat) ? DragDropEffects.Move : DragDropEffects.Copy) : DragDropEffects.None;
            if (ok) border.BorderBrush = HoverBrush;
            e.Handled = true;
        };
        border.DragLeave += (_, _) => UpdateSelection();
        border.Drop += (_, e) =>
        {
            e.Handled = true;
            if (e.Data.GetData(PickedFormat) is PickedItem from)
            {
                if (from == item) { UpdateSelection(); return; }
                // 欄どうしは入れ替える
                (item.Layer, from.Layer) = (from.Layer, item.Layer);
            }
            else if (e.Data.GetData(LayerFormat) is PsdLayer layer)
            {
                item.Layer = layer;
            }
            _selected = v;
            UpdateSelection();
        };
        return border;
    }

    void UpdateSelection()
    {
        foreach (var (v, b) in _slotBorders)
            b.BorderBrush = v == _selected ? SelectedBrush : Brushes.Transparent;
    }

    protected override void OnPick(PsdLayer layer)
    {
        _slots[_selected].Layer = layer;
        int i = Array.IndexOf(VowelLipSyncSetting.SlotOrder, _selected);
        _selected = VowelLipSyncSetting.SlotOrder[(i + 1) % VowelLipSyncSetting.SlotOrder.Length];
        UpdateSelection();
    }

    protected override void RemovePicked(PickedItem item) => item.Layer = null;

    bool Validate()
    {
        foreach (var v in VowelLipSyncSetting.SlotOrder) Result.Set(v, _slots[v].Layer?.Key ?? "");
        if (!Result.HasAny)
        {
            MessageBox.Show(this, "口を1つ以上入れてください。", Title);
            return false;
        }
        return true;
    }
}

/// <summary>押したときに処理を呼ぶだけのコマンド（データテンプレートのボタン用）</summary>
internal sealed class RelayCommand(Action run) : System.Windows.Input.ICommand
{
    public event EventHandler? CanExecuteChanged { add { } remove { } }
    public bool CanExecute(object? parameter) => true;
    public void Execute(object? parameter) => run();
}

/// <summary>連動差分の一覧の1行（チェックで選ぶ）</summary>
internal sealed class LinkNode : INotifyPropertyChanged
{
    public required PsdLayer Layer { get; init; }
    public string Label => Layer.Name;
    public ObservableCollection<LinkNode> Children { get; } = [];
    public ImageSource? Thumbnail { get; init; }
    public Visibility FolderIconVisibility => Layer.IsGroup ? Visibility.Visible : Visibility.Collapsed;
    public Visibility ThumbVisibility => !Layer.IsGroup ? Visibility.Visible : Visibility.Collapsed;
    /// <summary>選べない要素（このコマ自身・相手のいる反転用の要素とその中身）</summary>
    public bool IsEnabled { get; init; } = true;
    public double Dim => IsEnabled ? 1.0 : 0.35;

    bool _isChecked;
    public bool IsChecked { get => _isChecked; set { if (_isChecked != value) { _isChecked = value; OnChanged(); } } }
    bool _isExpanded;
    public bool IsExpanded { get => _isExpanded; set { if (_isExpanded != value) { _isExpanded = value; OnChanged(); } } }

    public event PropertyChangedEventHandler? PropertyChanged;
    void OnChanged([CallerMemberName] string? n = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
}

/// <summary>
/// 目パチのコマの「差分を追加」の画面（v1.4.1）。PSD 全体の一覧からチェックで選ぶ（複数可・外すのもここで。ユーザーの選択）。
/// 選んだ要素は、そのコマが出ているときはオン、同じ目パチのほかのコマが出ているときはオフになる。
/// </summary>
internal sealed class LinkPickDialog : Window
{
    readonly List<LinkNode> _all = [];
    /// <summary>チェックを付けた要素のキー（PSD の上からの順）</summary>
    public List<string> Result => _all.Where(n => n.IsChecked).Select(n => n.Layer.Key).ToList();

    public LinkPickDialog(PsdFile psd, PsdLayer frame, IReadOnlyList<string> current, Func<PsdLayer, ImageSource?> thumb, IReadOnlySet<int>? disabled)
    {
        Title = "連動させる差分 - " + frame.Name;
        Width = 460;
        Height = 600;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.CanResizeWithGrip;

        var checkedKeys = current.ToHashSet(StringComparer.Ordinal);
        // チェックの付いた要素とコマの場所まで開いておく
        var expand = new HashSet<PsdLayer>();
        foreach (var k in current.Append(frame.Key))
            if (psd.ByKey.TryGetValue(k, out var l))
                for (var p = l.Parent; p != null; p = p.Parent) expand.Add(p);

        LinkNode Node(PsdLayer l, bool parentDisabled)
        {
            bool off = parentDisabled || (disabled?.Contains(l.Index) ?? false);
            var n = new LinkNode
            {
                Layer = l,
                Thumbnail = l.IsGroup ? null : thumb(l),
                IsEnabled = !off && l != frame,
                IsChecked = checkedKeys.Contains(l.Key),
                IsExpanded = expand.Contains(l),
            };
            _all.Add(n);
            foreach (var c in l.Children) n.Children.Add(Node(c, off));
            return n;
        }
        var roots = psd.Roots.Select(l => Node(l, false)).ToList();

        var root = new DockPanel { Margin = new Thickness(12) };
        var help = new TextBlock
        {
            Text = $"「{frame.Name}」と一緒にオン・オフする差分（白目など）にチェックを付けてください。このコマが出ているときはオン、同じ目パチのほかのコマが出ているときはオフになります。「!」「*」ルールは無視し、自分の位置に描きます（親フォルダのオン・オフは変えません）。",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 8),
        };
        DockPanel.SetDock(help, Dock.Top);
        root.Children.Add(help);
        var buttons = InputDialog.Buttons(this, () => true);
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);

        var tree = new TreeView { ItemTemplate = LinkTemplate(), ItemsSource = roots };
        VirtualizingPanel.SetIsVirtualizing(tree, true);
        VirtualizingPanel.SetVirtualizationMode(tree, VirtualizationMode.Recycling);
        Loaded += (_, _) =>
        {
            var style = new Style(typeof(TreeViewItem), TryFindResource(typeof(TreeViewItem)) as Style);
            style.Setters.Add(new Setter(TreeViewItem.IsExpandedProperty, new System.Windows.Data.Binding(nameof(LinkNode.IsExpanded)) { Mode = System.Windows.Data.BindingMode.TwoWay }));
            tree.ItemContainerStyle = style;
        };
        root.Children.Add(tree);
        Content = root;
    }

    static HierarchicalDataTemplate LinkTemplate() => (HierarchicalDataTemplate)System.Windows.Markup.XamlReader.Parse("""
        <HierarchicalDataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" ItemsSource="{Binding Children}">
          <StackPanel Orientation="Horizontal" Opacity="{Binding Dim}" Background="Transparent">
            <CheckBox IsChecked="{Binding IsChecked, Mode=TwoWay}" IsEnabled="{Binding IsEnabled}" VerticalAlignment="Center" Margin="0,0,4,0"/>
            <TextBlock Text="&#xE8B7;" FontFamily="Segoe MDL2 Assets" Visibility="{Binding FolderIconVisibility}" VerticalAlignment="Center" Margin="0,0,4,0"/>
            <Image Source="{Binding Thumbnail}" MaxWidth="44" Height="22" Stretch="Uniform" Visibility="{Binding ThumbVisibility}" Margin="0,0,4,0" RenderOptions.BitmapScalingMode="HighQuality"/>
            <TextBlock Text="{Binding Label}" VerticalAlignment="Center"/>
          </StackPanel>
        </HierarchicalDataTemplate>
        """);
}
