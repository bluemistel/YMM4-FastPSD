using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using FastPsd.Core.Psd;
using FastPsd.Core.Settings;
using FastPsd.Core.State;
using YMM4FastPsd.Parameters;
using YMM4FastPsd.Rendering;
using YukkuriMovieMaker.Commons;

namespace YMM4FastPsd.UI;

/// <summary>
/// 立ち絵アイテム・表情アイテムの設定欄に出す画面。
/// 上段: プリセット、中段: 「レイヤー」「スライダー」の切り替え、下段: 状態表示。
/// ツリーのチェックはこのアイテムの差分として記録する（4章）。
/// </summary>
internal sealed class LayerTreeEditor : UserControl, IPropertyEditorControl
{
    IOverridesOwner? _owner;
    FastPsdCharacterParameter? _cp;
    PsdEntry? _entry;
    ThumbnailSet? _thumbs;
    readonly Dictionary<int, LayerNodeViewModel> _nodes = new();
    readonly List<LayerNodeViewModel> _roots = new();
    bool _refreshQueued;
    bool _updatingPresetBox;

    readonly TreeView _tree;
    readonly StackPanel _sliderPanel;
    readonly ComboBox _presetBox;
    readonly TextBlock _status;
    readonly TabControl _tabs;

    public event EventHandler? BeginEdit;
    public event EventHandler? EndEdit;
    void IPropertyEditorControl.SetFocus() => _tree.Focus();

    public LayerTreeEditor()
    {
        Height = 460;
        var root = new DockPanel();

        // ---- プリセット ----
        var presetRow = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
        var label = new TextBlock { Text = "プリセット", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
        DockPanel.SetDock(label, Dock.Left);
        presetRow.Children.Add(label);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        buttons.Children.Add(SmallButton("保存", "現在の状態に名前を付けて、プリセットとして保存します", SavePreset));
        buttons.Children.Add(SmallButton("名前変更", "選んでいるプリセットの名前を変えます", RenamePreset));
        buttons.Children.Add(SmallButton("削除", "選んでいるプリセットを削除します", DeletePreset));
        buttons.Children.Add(SmallButton("リセット", "このアイテムで変更した内容をすべて取り消し、PSDの状態に戻します", ResetOverrides));
        DockPanel.SetDock(buttons, Dock.Right);
        presetRow.Children.Add(buttons);
        _presetBox = new ComboBox { MinWidth = 120, ToolTip = "選ぶと、その内容がこのアイテムにコピーされます（その後も自由に変更できます）" };
        _presetBox.SelectionChanged += (_, _) => { if (!_updatingPresetBox) Safe("プリセットの適用", ApplyPreset); };
        presetRow.Children.Add(_presetBox);
        DockPanel.SetDock(presetRow, Dock.Top);
        root.Children.Add(presetRow);

        // ---- 状態表示 ----
        _status = new TextBlock { TextWrapping = TextWrapping.Wrap, Opacity = 0.8, Margin = new Thickness(0, 4, 0, 0) };
        DockPanel.SetDock(_status, Dock.Bottom);
        root.Children.Add(_status);

        // ---- レイヤー / スライダー ----
        _tree = new TreeView { ItemTemplate = NodeTemplate() };
        VirtualizingPanel.SetIsVirtualizing(_tree, true);
        VirtualizingPanel.SetVirtualizationMode(_tree, VirtualizationMode.Recycling);
        ScrollViewer.SetCanContentScroll(_tree, true);
        _tree.ContextMenu = new ContextMenu();
        _tree.ContextMenuOpening += OnContextMenuOpening;

        _sliderPanel = new StackPanel { Margin = new Thickness(4) };
        _tabs = new TabControl();
        _tabs.Items.Add(new TabItem { Header = "レイヤー", Content = _tree });
        _tabs.Items.Add(new TabItem { Header = "スライダー", Content = new ScrollViewer { Content = _sliderPanel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto } });
        root.Children.Add(_tabs);

        Content = root;
        // 注意: Unloaded では接続を切らない。
        // YMM4 の編集欄は、表情・ボイスアイテムがあるときなどに一時的に画面から外して付け直すことがあり、
        // そのとき SetBindings は呼び直されない。ここで切ると、表示だけ残って操作が効かなくなる。
        // 接続を切るのは ClearBindings（Detach）のときだけにし、ここでは共有イベントの購読だけを外す。
        Loaded += (_, _) => { FastPsdLog.Info($"エディタ Loaded {FastPsdLog.Id(this)} owner={FastPsdLog.Id(_owner)}"); SubscribeShared(); QueueRefresh(); };
        Unloaded += (_, _) => { FastPsdLog.Info($"エディタ Unloaded {FastPsdLog.Id(this)} owner={FastPsdLog.Id(_owner)}"); UnsubscribeShared(); };
    }

    Button SmallButton(string text, string tip, Action action)
    {
        var b = new Button { Content = text, ToolTip = tip, Margin = new Thickness(4, 0, 0, 0), Padding = new Thickness(6, 1, 6, 1) };
        b.Click += (_, _) => Safe(text, action);
        return b;
    }

    /// <summary>操作中のエラーを握りつぶさず、内容を表示する</summary>
    void Safe(string what, Action action)
    {
        try { action(); }
        catch (Exception ex)
        {
            FastPsdLog.Error($"「{what}」でエラー owner={FastPsdLog.Id(_owner)}", ex);
            MessageBox.Show(Window.GetWindow(this), $"「{what}」でエラーが発生しました。\n{ex.GetType().Name}: {ex.Message}", "高速PSD立ち絵");
        }
    }

    // ------------------------------------------------------------------
    // 接続・切断
    // ------------------------------------------------------------------

    bool _sharedSubscribed;

    public void Attach(IOverridesOwner owner, FastPsdCharacterParameter? cp)
    {
        Detach();
        FastPsdLog.Info($"エディタ接続 {FastPsdLog.Id(this)} owner={FastPsdLog.Id(owner)} character={FastPsdLog.Id(cp)} psd={cp?.FilePath}");
        _owner = owner;
        _cp = cp;
        if (owner is INotifyPropertyChanged o) o.PropertyChanged += OnOwnerChanged;
        if (cp != null) cp.PropertyChanged += OnCharacterChanged;
        SubscribeShared();
        LoadPsd();
    }

    /// <summary>エディタを編集対象から切り離す（YMM4 の ClearBindings から呼ばれる）</summary>
    public void Detach()
    {
        if (_owner != null) FastPsdLog.Info($"エディタ切断 {FastPsdLog.Id(this)} owner={FastPsdLog.Id(_owner)}");
        if (_owner is INotifyPropertyChanged o) o.PropertyChanged -= OnOwnerChanged;
        if (_cp != null) _cp.PropertyChanged -= OnCharacterChanged;
        UnsubscribeShared();
        _thumbs = null;
        if (_entry != null) PsdRegistry.Release(_entry);
        _entry = null;
        _owner = null;
        _cp = null;
        // 切り離した後に古いツリーが操作できる状態で残らないようにする
        _nodes.Clear();
        _roots.Clear();
        _tree.ItemsSource = null;
        _sliderPanel.Children.Clear();
        _sliderSignature = "\u0000";
        _status.Text = "";
    }

    void SubscribeShared()
    {
        if (_sharedSubscribed || _owner == null) return;
        SettingsStore.Changed += OnSettingsChanged;
        if (_thumbs != null) _thumbs.Updated += OnThumbsUpdated;
        _sharedSubscribed = true;
    }

    void UnsubscribeShared()
    {
        if (!_sharedSubscribed) return;
        SettingsStore.Changed -= OnSettingsChanged;
        if (_thumbs != null) _thumbs.Updated -= OnThumbsUpdated;
        _sharedSubscribed = false;
    }

    // どちらも描画スレッドなどから来ることがあるので、画面のスレッドに移してから処理する
    void OnOwnerChanged(object? sender, PropertyChangedEventArgs e) => Dispatcher.BeginInvoke(QueueRefresh);
    void OnSettingsChanged(string path) => Dispatcher.BeginInvoke(QueueRefresh);
    void OnThumbsUpdated() => Dispatcher.BeginInvoke(ApplyThumbnails);

    void OnCharacterChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(FastPsdCharacterParameter.FilePath)) Dispatcher.BeginInvoke(LoadPsd);
        else Dispatcher.BeginInvoke(QueueRefresh);
    }

    void QueueRefresh()
    {
        if (_refreshQueued) return;
        _refreshQueued = true;
        Dispatcher.BeginInvoke(() => { _refreshQueued = false; Refresh(); });
    }

    void LoadPsd()
    {
        if (_thumbs != null && _sharedSubscribed) _thumbs.Updated -= OnThumbsUpdated;
        _thumbs = null;
        if (_entry != null) PsdRegistry.Release(_entry);
        _entry = null;
        _nodes.Clear();
        _roots.Clear();
        _tree.ItemsSource = null;

        var path = _cp?.FilePath;
        if (string.IsNullOrEmpty(path))
        {
            _status.Text = _cp == null ? "キャラクターの立ち絵の種類が「高速PSD立ち絵」ではありません。" : "キャラクター設定でPSDファイルを選んでください。";
            return;
        }
        try
        {
            _entry = PsdRegistry.Acquire(path);
        }
        catch (Exception ex)
        {
            _status.Text = $"PSDを開けませんでした: {ex.Message}";
            FastPsdLog.Error($"PSDを開けませんでした: {path}", ex);
            return;
        }

        foreach (var l in _entry.Psd.Roots) _roots.Add(BuildNode(l));
        _tree.ItemsSource = _roots;
        _thumbs = ThumbnailService.Get(_entry);
        if (_sharedSubscribed) _thumbs.Updated += OnThumbsUpdated;
        ApplyThumbnails();
        Refresh();
    }

    LayerNodeViewModel BuildNode(PsdLayer l)
    {
        var vm = new LayerNodeViewModel(l, OnToggle);
        _nodes[l.Index] = vm;
        foreach (var c in l.Children) vm.Children.Add(BuildNode(c));
        return vm;
    }

    void ApplyThumbnails()
    {
        if (_thumbs == null) return;
        lock (_thumbs.Images)
            foreach (var (index, img) in _thumbs.Images)
                if (_nodes.TryGetValue(index, out var vm) && vm.Thumbnail == null) vm.Thumbnail = img;
        UpdateStatus();
    }

    // ------------------------------------------------------------------
    // 表示の更新
    // ------------------------------------------------------------------

    RuleOptions Rules => new() { Asterisk = _cp?.AsteriskRule ?? true, Exclamation = _cp?.ExclamationRule ?? true };

    SettingSet? CurrentSet => _cp == null ? null : EditorContext.GetSet(_cp);

    void Refresh()
    {
        if (_entry == null || _owner == null) return;
        var psd = _entry.Psd;
        var set = CurrentSet;
        var overrides = _owner.GetOverrides();

        // ツリーには口パク・目パチを反映しない（コマが勝手に切り替わって見えないように）
        var viewSet = set == null ? null : new SettingSet { SliderGroups = set.SliderGroups };
        var state = StateResolver.Resolve(new StateInput { Psd = psd, Rules = Rules, Settings = viewSet, Overrides = [overrides] });
        var touched = OverridesEditor.TouchedKeys(overrides);
        var lipTargets = set?.LipSyncs.Select(s => s.TargetKey).ToHashSet() ?? [];
        var blinkTargets = set?.Blinks.Select(s => s.TargetKey).ToHashSet() ?? [];
        var sliders = set?.SliderGroups.ToHashSet() ?? [];
        bool excl = Rules.Exclamation;

        foreach (var l in psd.All)
        {
            if (!_nodes.TryGetValue(l.Index, out var vm)) continue;
            vm.SetCheckedSilently(state.Visible[l.Index]);
            vm.IsCheckEnabled = !(excl && l.Name.StartsWith('!'));
            vm.RowOpacity = l.Parent == null || state.EffectiveVisible[l.Parent.Index] ? 1.0 : 0.45;
            vm.NameWeight = touched.Contains(l.Key) ? FontWeights.Bold : FontWeights.Normal;
            var badges = new List<string>();
            if (sliders.Contains(l.Key)) badges.Add("[スライダー]");
            if (lipTargets.Contains(l.Key)) badges.Add("[口パク]");
            if (blinkTargets.Contains(l.Key)) badges.Add("[目パチ]");
            vm.Badge = string.Join(" ", badges);
        }

        RefreshPresets(set, overrides);
        RefreshSliders(psd, set, state);
        UpdateStatus();
    }

    void UpdateStatus()
    {
        if (_entry == null) return;
        var parts = new List<string>();
        if (_thumbs != null && !string.IsNullOrEmpty(_thumbs.Status)) parts.Add(_thumbs.Status);
        if (_cp != null && CurrentSet == null) parts.Add("設定セット: なし（口パク・目パチ・スライダー・プリセットを設定すると自動で作られます）");
        else if (CurrentSet is { } s) parts.Add($"設定セット: {s.Name}");
        var warnings = _entry.Psd.Warnings;
        if (warnings.Count > 0) parts.Add("注意: " + string.Join(" / ", warnings.Distinct().Take(3)));
        _status.Text = string.Join("\n", parts);
    }

    // ------------------------------------------------------------------
    // 差分の変更
    // ------------------------------------------------------------------

    void OnToggle(LayerNodeViewModel vm, bool value)
    {
        if (_entry == null || _owner == null)
        {
            FastPsdLog.Info($"チェックの変更を無視（編集対象なし） {vm.Layer.Key}");
            return;
        }
        var sliders = CurrentSet?.SliderGroups ?? [];
        var next = OverridesEditor.SetVisible(_owner.GetOverrides(), _entry.Psd, vm.Layer, value, Rules, sliders);
        Commit(next);
    }

    void Commit(LayerOverrides next)
    {
        if (_owner == null)
        {
            FastPsdLog.Info($"変更を無視（編集対象なし） {FastPsdLog.Id(this)}");
            return;
        }
        var json = next.IsEmpty ? "" : next.ToJson();
        FastPsdLog.Info($"差分を変更 owner={FastPsdLog.Id(_owner)} visible={next.Visible.Count} select={next.Select.Count} {json}");
        BeginEdit?.Invoke(this, EventArgs.Empty);
        _owner.OverridesJson = json;
        EndEdit?.Invoke(this, EventArgs.Empty);
        Refresh();
    }

    void ResetOverrides()
    {
        if (_owner == null || _owner.GetOverrides().IsEmpty) return;
        if (MessageBox.Show(Window.GetWindow(this), "このアイテムで変更した内容をすべて取り消しますか？", "高速PSD立ち絵", MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
        Commit(new LayerOverrides());
    }

    // ------------------------------------------------------------------
    // プリセット（設定セットごと）
    // ------------------------------------------------------------------

    void RefreshPresets(SettingSet? set, LayerOverrides current)
    {
        _updatingPresetBox = true;
        try
        {
            var names = set?.Presets.Select(p => p.Name).ToList() ?? [];
            if (!_presetBox.Items.Cast<ComboBoxItem>().Select(i => (string)i.Tag).SequenceEqual(names))
            {
                _presetBox.Items.Clear();
                foreach (var n in names) _presetBox.Items.Add(new ComboBoxItem { Content = new TextBlock { Text = n }, Tag = n });
            }
            // 今の差分と同じプリセットがあれば、それを選択表示にする
            var json = current.ToJson();
            var match = set?.Presets.FirstOrDefault(p => p.Overrides.ToJson() == json);
            _presetBox.SelectedItem = _presetBox.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == match?.Name);
        }
        finally { _updatingPresetBox = false; }
    }

    void ApplyPreset()
    {
        if (SelectedPresetName is not { } name) return;
        var preset = CurrentSet?.Presets.FirstOrDefault(p => p.Name == name);
        if (preset != null) Commit(preset.Overrides.Clone());
    }

    string? SelectedPresetName => (_presetBox.SelectedItem as ComboBoxItem)?.Tag as string;

    void SavePreset()
    {
        if (_cp == null || _owner == null || _entry == null) return;
        var name = InputDialog.Ask(this, "プリセットを保存", "プリセットの名前", SelectedPresetName ?? "");
        if (string.IsNullOrEmpty(name)) return;
        var exists = CurrentSet?.Presets.Any(p => p.Name == name) == true;
        if (exists && MessageBox.Show(Window.GetWindow(this), $"「{name}」を上書きしますか？", "高速PSD立ち絵", MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
        var overrides = _owner.GetOverrides().Clone();
        EditorContext.UpdateSet(_cp, s =>
        {
            s.Presets.RemoveAll(p => p.Name == name);
            s.Presets.Add(new Preset { Name = name, Overrides = overrides });
        });
        Refresh();
    }

    void RenamePreset()
    {
        if (_cp == null || SelectedPresetName is not { } name) return;
        var newName = InputDialog.Ask(this, "プリセットの名前変更", "新しい名前", name);
        if (string.IsNullOrEmpty(newName) || newName == name) return;
        EditorContext.UpdateSet(_cp, s =>
        {
            if (s.Presets.Any(p => p.Name == newName)) return;
            var p = s.Presets.FirstOrDefault(p => p.Name == name);
            if (p != null) p.Name = newName;
        });
        Refresh();
    }

    void DeletePreset()
    {
        if (_cp == null || SelectedPresetName is not { } name) return;
        if (MessageBox.Show(Window.GetWindow(this), $"プリセット「{name}」を削除しますか？\n（このプリセットを使ったアイテムの表示は変わりません）", "高速PSD立ち絵", MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
        EditorContext.UpdateSet(_cp, s => s.Presets.RemoveAll(p => p.Name == name));
        Refresh();
    }

    // ------------------------------------------------------------------
    // スライダー
    // ------------------------------------------------------------------

    string _sliderSignature = "";

    void RefreshSliders(PsdFile psd, SettingSet? set, VisibilityState state)
    {
        var groups = (set?.SliderGroups ?? []).Where(k => k.Length == 0 || psd.ByKey.ContainsKey(k)).ToList();
        var sig = string.Join("\n", groups);
        if (sig != _sliderSignature)
        {
            _sliderSignature = sig;
            _sliderPanel.Children.Clear();
            if (groups.Count == 0)
                _sliderPanel.Children.Add(new TextBlock { Text = "スライダー化したフォルダはありません。\n「レイヤー」画面でフォルダを右クリック →「スライダー化」で追加できます。", TextWrapping = TextWrapping.Wrap, Opacity = 0.8 });
            foreach (var key in groups) _sliderPanel.Children.Add(CreateSliderRow(psd, key));
        }
        foreach (var row in _sliderPanel.Children.OfType<SliderRow>()) row.Update(psd, state, Rules);
    }

    SliderRow CreateSliderRow(PsdFile psd, string groupKey)
    {
        var row = new SliderRow(groupKey, psd.ByKey.TryGetValue(groupKey, out var g) ? g.Name : "（最上位）");
        row.ValueCommitted += index =>
        {
            if (_owner == null || _entry == null) return;
            Commit(OverridesEditor.SelectIndex(_owner.GetOverrides(), _entry.Psd, groupKey, index));
        };
        row.VisibilityToggled += visible =>
        {
            if (_owner == null || _entry == null || !_entry.Psd.ByKey.TryGetValue(groupKey, out var group)) return;
            var sliders = CurrentSet?.SliderGroups ?? [];
            Commit(OverridesEditor.SetVisible(_owner.GetOverrides(), _entry.Psd, group, visible, Rules, sliders));
        };
        return row;
    }

    sealed class SliderRow : DockPanel
    {
        readonly string _groupKey;
        readonly Slider _slider;
        readonly TextBlock _valueText;
        readonly CheckBox _visible;
        readonly TextBlock _title;
        bool _updating;
        public event Action<int>? ValueCommitted;
        public event Action<bool>? VisibilityToggled;

        public SliderRow(string groupKey, string name)
        {
            _groupKey = groupKey;
            Margin = new Thickness(0, 0, 0, 6);
            // フォルダ自体の表示・非表示（レイヤー画面のフォルダのチェックと同じ）
            _visible = new CheckBox { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0), ToolTip = "このフォルダを表示する", Visibility = groupKey.Length == 0 ? Visibility.Collapsed : Visibility.Visible };
            _visible.Checked += (_, _) => { if (!_updating) VisibilityToggled?.Invoke(true); };
            _visible.Unchecked += (_, _) => { if (!_updating) VisibilityToggled?.Invoke(false); };
            DockPanel.SetDock(_visible, Dock.Left);
            Children.Add(_visible);
            _title = new TextBlock { Text = name, Width = 120, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = name };
            DockPanel.SetDock(_title, Dock.Left);
            Children.Add(_title);
            _valueText = new TextBlock { Width = 150, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
            DockPanel.SetDock(_valueText, Dock.Right);
            Children.Add(_valueText);
            _slider = new Slider { Minimum = 0, TickFrequency = 1, IsSnapToTickEnabled = true, SmallChange = 1, LargeChange = 1, VerticalAlignment = VerticalAlignment.Center };
            _slider.ValueChanged += (_, e) => { if (!_updating) ValueCommitted?.Invoke((int)Math.Round(e.NewValue)); };
            Children.Add(_slider);
        }

        public void Update(PsdFile psd, VisibilityState state, RuleOptions rules)
        {
            var group = _groupKey.Length == 0 ? null : psd.ByKey[_groupKey];
            var children = group?.Children ?? psd.Roots;
            int idx = OverridesEditor.SelectedIndex(psd, state, _groupKey);
            _updating = true;
            try
            {
                _slider.Maximum = Math.Max(0, children.Count - 1);
                _slider.Value = Math.Max(0, idx);
                if (group != null)
                {
                    _visible.IsChecked = state.Visible[group.Index];
                    _visible.IsEnabled = !(rules.Exclamation && group.Name.StartsWith('!')); // 「!」は常に表示
                }
            }
            finally { _updating = false; }
            // フォルダ（または親フォルダ）が非表示のときは、名前とスライダーを薄く表示する（チェックはそのまま）
            double o = group == null || state.EffectiveVisible[group.Index] ? 1.0 : 0.45;
            _title.Opacity = o; _slider.Opacity = o; _valueText.Opacity = o;
            _valueText.Text = idx >= 0 ? $"{idx}: {children[idx].Name}" : "（なし）";
        }
    }

    // ------------------------------------------------------------------
    // 右クリックメニュー
    // ------------------------------------------------------------------

    void OnContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        var menu = _tree.ContextMenu!;
        menu.Items.Clear();
        var vm = FindNode(e.OriginalSource as DependencyObject);
        if (vm == null || _cp == null || _entry == null) { e.Handled = true; return; }
        var layer = vm.Layer;
        var set = CurrentSet;

        if (layer.IsGroup)
        {
            bool isSlider = set?.SliderGroups.Contains(layer.Key) == true;
            menu.Items.Add(MenuItem(isSlider ? "スライダー化を解除" : "スライダー化", () =>
                EditorContext.UpdateSet(_cp, s =>
                {
                    if (!s.SliderGroups.Remove(layer.Key)) s.SliderGroups.Add(layer.Key);
                })));
            menu.Items.Add(new Separator());
        }

        var lip = set?.LipSyncs.FirstOrDefault(s => s.TargetKey == layer.Key);
        var blink = set?.Blinks.FirstOrDefault(s => s.TargetKey == layer.Key);
        menu.Items.Add(MenuItem(lip == null ? "口パクを設定…" : "口パクの設定を変更…", () => SetupFrames(layer, false)));
        if (lip != null) menu.Items.Add(MenuItem("口パクの設定を解除", () => EditorContext.UpdateSet(_cp, s => s.LipSyncs.RemoveAll(x => x.TargetKey == layer.Key))));
        menu.Items.Add(MenuItem(blink == null ? "目パチを設定…" : "目パチの設定を変更…", () => SetupFrames(layer, true)));
        if (blink != null) menu.Items.Add(MenuItem("目パチの設定を解除", () => EditorContext.UpdateSet(_cp, s => s.Blinks.RemoveAll(x => x.TargetKey == layer.Key))));
    }

    MenuItem MenuItem(string header, Action action)
    {
        var m = new MenuItem { Header = header };
        m.Click += (_, _) => Safe(header.TrimEnd('…'), action);
        return m;
    }

    LayerNodeViewModel? FindNode(DependencyObject? d)
    {
        while (d != null && d is not TreeViewItem) d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        return (d as TreeViewItem)?.DataContext as LayerNodeViewModel;
    }

    void SetupFrames(PsdLayer target, bool blink)
    {
        if (_cp == null || _entry == null) return;
        var set = CurrentSet;
        var lip = set?.LipSyncs.FirstOrDefault(s => s.TargetKey == target.Key);
        var bl = set?.Blinks.FirstOrDefault(s => s.TargetKey == target.Key);
        var dialog = new FrameSetupDialog(_entry.Psd, target, blink ? (bl?.Frames ?? []) : (lip?.Frames ?? []), blink, bl,
            l => _nodes.TryGetValue(l.Index, out var vm) ? vm.Thumbnail : null)
        { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() != true) return;
        var frames = dialog.Frames;
        EditorContext.UpdateSet(_cp, s =>
        {
            if (blink)
            {
                s.Blinks.RemoveAll(x => x.TargetKey == target.Key);
                s.Blinks.Add(new BlinkSetting
                {
                    TargetKey = target.Key, Frames = frames, FrameLength = dialog.FrameLength,
                    RandomInterval = dialog.RandomInterval, IntervalMinSeconds = dialog.IntervalMin, IntervalMaxSeconds = dialog.IntervalMax,
                });
            }
            else
            {
                s.LipSyncs.RemoveAll(x => x.TargetKey == target.Key);
                s.LipSyncs.Add(new LipSyncSetting { TargetKey = target.Key, Frames = frames });
            }
        });
    }

    // ------------------------------------------------------------------

    static HierarchicalDataTemplate NodeTemplate() => (HierarchicalDataTemplate)System.Windows.Markup.XamlReader.Parse("""
        <HierarchicalDataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" ItemsSource="{Binding Children}">
          <StackPanel Orientation="Horizontal" Opacity="{Binding RowOpacity}" Margin="{Binding RowMargin}">
            <CheckBox IsChecked="{Binding IsChecked, Mode=TwoWay}" IsEnabled="{Binding IsCheckEnabled}" VerticalAlignment="Center" Margin="0,0,4,0"/>
            <TextBlock Text="&#xE8B7;" FontFamily="Segoe MDL2 Assets" Visibility="{Binding FolderIconVisibility}" VerticalAlignment="Center" Margin="0,0,4,0"/>
            <Image Source="{Binding Thumbnail}" MaxWidth="44" Height="22" Stretch="Uniform" Visibility="{Binding ThumbVisibility}" Margin="0,0,4,0" RenderOptions.BitmapScalingMode="HighQuality"/>
            <TextBlock Text="{Binding Name}" FontWeight="{Binding NameWeight}" VerticalAlignment="Center"/>
            <TextBlock Text="{Binding Badge}" Foreground="#FF6FA8FF" Margin="6,0,0,0" VerticalAlignment="Center"/>
          </StackPanel>
        </HierarchicalDataTemplate>
        """);
}
