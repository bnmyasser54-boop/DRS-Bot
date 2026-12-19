using UserControl = System.Windows.Controls.UserControl;
using Control = System.Windows.Controls.Control;
using System.Text.Json;
using System.IO;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using OasisManager.Infrastructure;
using OasisManager.Protocol;
using Microsoft.Win32;

namespace OasisManager.App;

public sealed class SettingsPage : UserControl
{
    private readonly string _group;
    private readonly Func<string, object?, Task<Envelope>> _request;
    private readonly Dictionary<string, Control> _editors = new(StringComparer.Ordinal);
    private readonly StackPanel _panel = new();
    private readonly TextBlock _state = new() { Margin = new Thickness(0, 10, 0, 0), TextWrapping = TextWrapping.Wrap };

    public SettingsPage(string group, Func<string, object?, Task<Envelope>> request)
    {
        _group = group; _request = request;
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _panel };
        Content = scroll;
        Loaded += async (_, _) => await Load();
    }

    private async Task Load()
    {
        try
        {
            _panel.Children.Clear(); _editors.Clear();
            var response = await _request(_group + ".read", null);
            var values = response.Payload.Deserialize<SettingValue[]>(ProtocolInfo.Json) ?? [];
            foreach (var setting in values)
            {
                var row = new DockPanel { Margin = new Thickness(0, 0, 0, 12), LastChildFill = true };
                var label = new TextBlock { Text = setting.Key.Replace("RSBot." + _group + ".", "").Replace("RSBot.", ""), Width = 260, VerticalAlignment = VerticalAlignment.Center, ToolTip = setting.Key };
                DockPanel.SetDock(label, Dock.Left); row.Children.Add(label);
                Control editor;
                if (setting.Type == "boolean") editor = new CheckBox { IsChecked = setting.Value.GetBoolean(), IsEnabled = setting.Writable, VerticalAlignment = VerticalAlignment.Center };
                else if (setting.Writable) editor = new TextBox { Text = setting.Value.ToString(), IsEnabled = true, Padding = new Thickness(6, 4, 6, 4) };
                else editor = new TextBox { Text = setting.Value.ToString(), IsReadOnly = true, Padding = new Thickness(6, 4, 6, 4), ToolTip = "Change this in Original Bot." };
                DockPanel.SetDock(editor, Dock.Right); editor.Width = 230;
                row.Children.Add(editor); _editors[setting.Key] = editor; _panel.Children.Add(row);
            }
            var save = new Button { Content = "Save supported settings", Padding = new Thickness(16, 9, 16, 9), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0) };
            save.Click += async (_, _) => await Save();
            _panel.Children.Add(save); _panel.Children.Add(_state);
            _state.Text = "Values reported by the Bridge. Save confirms persistence; unsupported controls are read-only.";
        }
        catch (Exception ex) { _state.Text = ex.Message; _panel.Children.Add(_state); }
    }

    private async Task Save()
    {
        try
        {
            var payload = new Dictionary<string, object>();
            foreach (var (key, editor) in _editors)
            {
                if (editor is not CheckBox check || !check.IsEnabled) continue;
                payload[key] = check.IsChecked == true;
                if (editor is TextBox text && text.IsEnabled && !text.IsReadOnly)
                {
                    var definition = SettingCatalog.ForGroup(_group).First(d => d.Key == key);
                    if (definition.Type is "integer" or "number")
                    {
                        if (!decimal.TryParse(text.Text, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var number)) throw new InvalidOperationException($"{key} requires a number.");
                        SettingCatalog.ValidateValue(definition, System.Text.Json.JsonSerializer.SerializeToElement(number));
                        payload[key] = number;
                    }
                }
            }
            var response = await _request(_group + ".update", payload);
            _state.Text = "Bridge response: " + response.Payload.GetRawText();
        }
        catch (Exception ex) { _state.Text = ex.Message; }
    }
}

public sealed class LogsPage : UserControl
{
    public LogsPage(RotatingLog log)
    {
        var text = new TextBox { IsReadOnly = true, AcceptsReturn = true, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, FontFamily = new FontFamily("Consolas"), Text = Read(log) };
        var refresh = new Button { Content = "Refresh local log", Padding = new Thickness(14, 7, 14, 7), Margin = new Thickness(0, 0, 0, 10), HorizontalAlignment = HorizontalAlignment.Left };
        refresh.Click += (_, _) => text.Text = Read(log);
        var export = new Button { Content = "Export log", Padding = new Thickness(14, 7, 14, 7), Margin = new Thickness(0, 0, 0, 10), HorizontalAlignment = HorizontalAlignment.Left };
        export.Click += (_, _) =>
        {
            var dialog = new SaveFileDialog { Filter = "Text files|*.txt", FileName = "oasis-manager-log.txt" };
            if (dialog.ShowDialog() == true) File.WriteAllText(dialog.FileName, text.Text);
        };
        Content = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
        ((StackPanel)Content).Children.Add(refresh); ((StackPanel)Content).Children.Add(export); ((StackPanel)Content).Children.Add(text);
    }
    private static string Read(RotatingLog log) => File.Exists(Path.Combine(AppPaths.Logs, "manager.log")) ? File.ReadAllText(Path.Combine(AppPaths.Logs, "manager.log")) : "No logs yet.";
}

public sealed class CoveragePage : UserControl
{
    public CoveragePage(Func<string, object?, Task<Envelope>> request)
    {
        var list = new ItemsControl { Margin = new Thickness(0, 10, 0, 0) };
        list.ItemTemplate = (DataTemplate)Application.Current.Resources["CoverageTemplate"];
        Content = new ScrollViewer { Content = list };
        Loaded += async (_, _) =>
        {
            try { var response = await request("coverage.read", null); list.ItemsSource = response.Payload.Deserialize<CoverageItem[]>(ProtocolInfo.Json); }
            catch (Exception ex) { list.ItemsSource = new[] { new CoverageItem { Feature = "Coverage", Status = "Not Verified", Details = ex.Message } }; }
        };
    }
}

public sealed class SettingsPanel : UserControl
{
    public SettingsPanel(ManagerSettings settings, Action<ManagerSettings> save)
    {
        var bot = new TextBox { Text = settings.BotFolder, IsReadOnly = true, Margin = new Thickness(0, 4, 0, 10) };
        var game = new TextBox { Text = settings.GameFolder, IsReadOnly = true, Margin = new Thickness(0, 4, 0, 10) };
        var theme = new ComboBox { ItemsSource = new[] { "Dark", "Light" }, SelectedItem = settings.Theme, Margin = new Thickness(0, 4, 0, 10) };
        var keep = new CheckBox { Content = "Keep bot processes running when the Manager exits (default)", IsChecked = settings.KeepBotsOnExit, Margin = new Thickness(0, 4, 0, 10) };
        var auto = new CheckBox { Content = "Check for signed Manager updates periodically", IsChecked = settings.AutoUpdate, IsEnabled = false, ToolTip = "Enable after the release signing public key is configured.", Margin = new Thickness(0, 4, 0, 10) };
        var chooseBot = new Button { Content = "Select OasisBot 2.10.1 folder", Padding = new Thickness(12, 7, 12, 7), Margin = new Thickness(0, 0, 0, 5) };
        chooseBot.Click += (_, _) =>
        {
            var old = bot.Text;
            var dialog = FolderDialog.Create("Select OasisBot 2.10.1 portable folder");
            if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK) { try { bot.Text = BotDistribution.ValidateFolder(dialog.SelectedPath); } catch (Exception ex) { bot.Text = old; MessageBox.Show(ex.Message); } }
        };
        var chooseGame = new Button { Content = "Select Silkroad folder", Padding = new Thickness(12, 7, 12, 7), Margin = new Thickness(0, 0, 0, 5) };
        chooseGame.Click += (_, _) =>
        {
            var dialog = FolderDialog.Create("Select the folder containing media.pk2 and data.pk2");
            if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK) game.Text = dialog.SelectedPath;
        };
        var saveButton = new Button { Content = "Save settings", Padding = new Thickness(16, 9, 16, 9), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 10, 0, 0) };
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 0), Foreground = new SolidColorBrush(Color.FromRgb(170, 179, 194)) };
        saveButton.Click += (_, _) =>
        {
            try
            {
                BotDistribution.ValidateFolder(bot.Text);
                if (!File.Exists(Path.Combine(game.Text, "media.pk2")) || !File.Exists(Path.Combine(game.Text, "data.pk2"))) throw new InvalidOperationException("Silkroad folder must contain media.pk2 and data.pk2.");
                save(new ManagerSettings(bot.Text, game.Text, theme.SelectedItem?.ToString() ?? "Dark", keep.IsChecked == true, false, true));
                status.Text = "Saved. The first compatible launch creates an isolated bot runtime; your selected installation is never overwritten.";
            }
            catch (Exception ex) { status.Text = ex.Message; }
        };
        var panel = new StackPanel { MaxWidth = 700, Margin = new Thickness(0, 0, 0, 20) };
        foreach (var child in new UIElement[]
        {
            Label("OasisBot 2.10.1 installation"), chooseBot, bot,
            Label("Silkroad client folder"), chooseGame, game,
            Label("Theme"), theme, keep, auto, saveButton, status
        }) panel.Children.Add(child);
        Content = new ScrollViewer { Content = panel };
    }
    private static TextBlock Label(string text) => new() { Text = text, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 8, 0, 5), Foreground = Brushes.White };
}
