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
