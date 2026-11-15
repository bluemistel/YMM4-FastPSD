using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using FastPsd.Core.Settings;
using YMM4FastPsd.Parameters;
using YukkuriMovieMaker.Commons;

namespace YMM4FastPsd.UI;

/// <summary>
/// キャラクター設定の「設定セット」欄。
/// 設定セット（プリセット・口パク・目パチ・スライダー化・口パクの感度）はキャラごとに持ち、同じPSDを使う別キャラとは共有しない。
/// 他のキャラの設定セットを複製して使い始めることもできる。
/// </summary>
internal sealed class SettingSetEditor : UserControl, IPropertyEditorControl
{
    FastPsdCharacterParameter? _cp;
    readonly ComboBox _sets;
    readonly TextBox _sensitivity;
    readonly TextBlock _info;
    bool _updating;

    public event EventHandler? BeginEdit;
    public event EventHandler? EndEdit;
    void IPropertyEditorControl.SetFocus() => _sets.Focus();

    sealed record SetItem(string Id, string Name)
    {
        public override string ToString() => Name;
    }

    public SettingSetEditor()
    {
        var panel = new StackPanel();
        var row = new DockPanel();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        buttons.Children.Add(Btn("新規", "空の設定セットを作って、このキャラに割り当てます", CreateNew));
        buttons.Children.Add(Btn("複製", "選んでいる設定セットをコピーして、このキャラに割り当てます", Duplicate));
        buttons.Children.Add(Btn("名前変更", "設定セットの名前を変えます", Rename));
        buttons.Children.Add(Btn("削除", "設定セットを削除します", Delete));
        buttons.Children.Add(Btn("標準から取り込み", "YMM4 標準のPSD立ち絵の設定（PSD名-ymm.json）から、プリセット・口パク・母音口パク・目パチを取り込んで、新しい設定セットを作ります。元のファイルは変更しません", ImportStandard));
        DockPanel.SetDock(buttons, Dock.Right);
        row.Children.Add(buttons);
        _sets = new ComboBox { MinWidth = 120, ToolTip = "このキャラが使う設定セット（同じPSDの -ymmfastpsd.json に保存されます）" };
        _sets.SelectionChanged += (_, _) => { if (!_updating) Assign(); };
        row.Children.Add(_sets);
        panel.Children.Add(row);

        var sens = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };
        var label = new TextBlock { Text = "口パクの感度（%）", VerticalAlignment = VerticalAlignment.Center, Width = 100,
            ToolTip = "YMM4標準のPSD立ち絵の「口パク感度」と同じです（既定 100%）。大きいほど口が開きやすくなります。\n100% なら声の大きさ 0.1 で全開、200% なら 0.05 で全開になります。" };
        DockPanel.SetDock(label, Dock.Left);
        sens.Children.Add(label);
        _sensitivity = new TextBox { Width = 80, HorizontalAlignment = HorizontalAlignment.Left };
        _sensitivity.LostFocus += (_, _) => SaveSensitivity();
        _sensitivity.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) SaveSensitivity(); };
        sens.Children.Add(_sensitivity);
        panel.Children.Add(sens);

        _info = new TextBlock { Opacity = 0.75, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
        panel.Children.Add(_info);
        Content = panel;
        // Unloaded では切らない（理由は LayerTreeEditor と同じ）。共有イベントだけ外す。
        Loaded += (_, _) => { if (_cp != null && !_subscribed) { SettingsStore.Changed += OnSettingsChanged; _subscribed = true; Refresh(); } };
        Unloaded += (_, _) => { if (_subscribed) { SettingsStore.Changed -= OnSettingsChanged; _subscribed = false; } };
    }

    static Button Btn(string text, string tip, Action action)
    {
        var b = new Button { Content = text, ToolTip = tip, Margin = new Thickness(4, 0, 0, 0), Padding = new Thickness(6, 1, 6, 1) };
        b.Click += (_, _) => action();
        return b;
    }

    bool _subscribed;

    public void Attach(FastPsdCharacterParameter cp)
    {
        Detach();
        _cp = cp;
        cp.PropertyChanged += OnChanged;
        SettingsStore.Changed += OnSettingsChanged;
        _subscribed = true;
        Refresh();
    }

    public void Detach()
    {
        if (_cp != null) _cp.PropertyChanged -= OnChanged;
        if (_subscribed) SettingsStore.Changed -= OnSettingsChanged;
        _subscribed = false;
        _cp = null;
    }

    void OnChanged(object? s, PropertyChangedEventArgs e) => Dispatcher.BeginInvoke(Refresh);
    void OnSettingsChanged(string path) => Dispatcher.BeginInvoke(Refresh);

    void Refresh()
    {
        if (_cp == null) return;
        _updating = true;
        try
        {
            _sets.Items.Clear();
            if (string.IsNullOrEmpty(_cp.FilePath))
            {
                IsEnabled = false;
                _info.Text = "PSDファイルを選ぶと使えます。";
                return;
            }
            IsEnabled = true;
            var file = SettingsStore.Get(_cp.FilePath).File;
            foreach (var s in file.SettingSets) _sets.Items.Add(new SetItem(s.Id, s.Name));
            var current = file.Find(_cp.SettingSetId);
            _sets.SelectedItem = current == null ? null : _sets.Items.Cast<SetItem>().First(i => i.Id == current.Id);
            _sensitivity.Text = (current?.LipSensitivityPercent ?? 100).ToString("0.#", CultureInfo.InvariantCulture);
            _info.Text = current == null
                ? "設定セットがありません。口パク・目パチ・スライダー・プリセットを設定すると自動で作られます。"
                : $"プリセット {current.Presets.Count}件 / 口パク {current.LipSyncs.Count}件 / 母音口パク {current.VowelLipSyncs.Count}件 / 目パチ {current.Blinks.Count}件 / スライダー {current.SliderGroups.Count}件";
        }
        finally { _updating = false; }
    }

    void SetId(string? id)
    {
        if (_cp == null) return;
        BeginEdit?.Invoke(this, EventArgs.Empty);
        _cp.SettingSetId = id;
        EndEdit?.Invoke(this, EventArgs.Empty);
    }

    void Assign()
    {
        if (_sets.SelectedItem is SetItem item) SetId(item.Id);
    }

    void CreateNew()
    {
        if (_cp?.FilePath is not { Length: > 0 } path) return;
        var name = InputDialog.Ask(this, "設定セットの作成", "設定セットの名前", EditorContext.NewSetName(SettingsStore.Get(path).File));
        if (string.IsNullOrEmpty(name)) return;
        var set = new SettingSet { Name = name };
        SettingsStore.Update(path, f => f.SettingSets.Add(set));
        SetId(set.Id);
    }

    void Duplicate()
    {
        if (_cp?.FilePath is not { Length: > 0 } path || _sets.SelectedItem is not SetItem item) return;
        var name = InputDialog.Ask(this, "設定セットの複製", "新しい設定セットの名前", item.Name + "のコピー");
        if (string.IsNullOrEmpty(name)) return;
        string? newId = null;
        SettingsStore.Update(path, f =>
        {
            var src = f.Find(item.Id);
            if (src == null) return;
            var copy = src.DuplicateAs(name);
            f.SettingSets.Add(copy);
            newId = copy.Id;
        });
        if (newId != null) SetId(newId);
    }

    void Rename()
    {
        if (_cp?.FilePath is not { Length: > 0 } path || _sets.SelectedItem is not SetItem item) return;
        var name = InputDialog.Ask(this, "設定セットの名前変更", "新しい名前", item.Name);
        if (string.IsNullOrEmpty(name)) return;
        SettingsStore.Update(path, f => { if (f.Find(item.Id) is { } s) s.Name = name; });
    }

    void Delete()
    {
        if (_cp?.FilePath is not { Length: > 0 } path || _sets.SelectedItem is not SetItem item) return;
        if (MessageBox.Show(Window.GetWindow(this),
                $"設定セット「{item.Name}」を削除しますか？\n同じPSDを使う他のキャラがこの設定セットを使っている場合、そのキャラの口パク・目パチなども使えなくなります。",
                "高速PSD立ち絵", MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
        SettingsStore.Update(path, f => f.SettingSets.RemoveAll(s => s.Id == item.Id));
        if (_cp.SettingSetId == item.Id) SetId(null);
    }

    /// <summary>標準のPSD立ち絵の設定（&lt;PSD名&gt;-ymm.json）から新しい設定セットを作り、このキャラに割り当てる（v0.1.7）</summary>
    void ImportStandard()
    {
        if (_cp?.FilePath is not { Length: > 0 } psdPath) return;
        var owner = Window.GetWindow(this);
        try
        {
            var json = StandardImport.PathFor(psdPath);
            if (!System.IO.File.Exists(json))
            {
                var dlg = new Microsoft.Win32.OpenFileDialog
                {
                    Title = "標準のPSD立ち絵の設定ファイルを選んでください",
                    InitialDirectory = System.IO.Path.GetDirectoryName(psdPath) ?? "",
                    Filter = "標準のPSD立ち絵の設定 (*-ymm.json)|*-ymm.json|JSON ファイル (*.json)|*.json|すべてのファイル (*.*)|*.*",
                };
                if (dlg.ShowDialog(owner) != true) return;
                json = dlg.FileName;
            }
            var defaultName = System.IO.Path.GetFileNameWithoutExtension(psdPath) + "（標準から取り込み）";
            var name = InputDialog.Ask(this, "標準から取り込み", $"取り込み元: {System.IO.Path.GetFileName(json)}\n新しい設定セットの名前", defaultName);
            if (string.IsNullOrEmpty(name)) return;

            StandardImport.Result result;
            var entry = YMM4FastPsd.Rendering.PsdRegistry.Acquire(psdPath);
            try { result = StandardImport.Import(entry.Psd, System.IO.File.ReadAllText(json), name); }
            finally { YMM4FastPsd.Rendering.PsdRegistry.Release(entry); }

            SettingsStore.Update(psdPath, f => f.SettingSets.Add(result.Set));
            SetId(result.Set.Id);
            var summary = StandardImport.Summary(result);
            FastPsdLog.Info($"標準から取り込み PSD={psdPath} 取り込み元={json}\n{summary}");
            MessageBox.Show(owner, summary, "標準から取り込み - 高速PSD立ち絵");
        }
        catch (Exception ex)
        {
            FastPsdLog.Error("標準から取り込みに失敗しました", ex);
            MessageBox.Show(owner, $"取り込みに失敗しました。\n{ex.Message}", "標準から取り込み - 高速PSD立ち絵");
        }
    }

    void SaveSensitivity()
    {
        if (_cp == null || _updating) return;
        if (!double.TryParse(_sensitivity.Text.Trim().TrimEnd('%', '％'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) || v < 0 || v > 100000)
        {
            Refresh();
            return;
        }
        if (Math.Abs((EditorContext.GetSet(_cp)?.LipSensitivityPercent ?? 100) - v) < 1e-9) return;
        EditorContext.UpdateSet(_cp, s => s.LipSensitivityPercent = v);
    }
}
