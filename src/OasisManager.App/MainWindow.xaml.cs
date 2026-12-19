using System.Text.Json;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using OasisManager.Protocol;
using OasisManager.Infrastructure;

namespace OasisManager.App;

public partial class MainWindow
{
    private readonly Dictionary<string, BotSession> _sessions = new(StringComparer.OrdinalIgnoreCase);
    public ProfileStatusViewModel StatusViewModel { get; } = new();
    private readonly RotatingLog _log = new(Path.Combine(AppPaths.Logs, "manager.log"));
    private ManagerSettings _settings = SettingsStore.Load();
    private string _profile = "Profile 1";
    private string _page = "Dashboard";
    private bool _busy;

    public MainWindow()
    {
        InitializeComponent();
        DataContext = this;
        Directory.CreateDirectory(AppPaths.Profiles);
        foreach (var dir in Directory.GetDirectories(AppPaths.Profiles))
            if (!File.Exists(Path.Combine(dir, "hidden"))) ProfileSelector.Items.Add(Path.GetFileName(dir));
        if (ProfileSelector.Items.Count == 0) { Directory.CreateDirectory(AppPaths.ProfileRoot(_profile)); ProfileSelector.Items.Add(_profile); }
        ProfileSelector.SelectedIndex = 0;
        _ = Navigate("Dashboard");
        ApplyTheme();
    }

    private BotSession? Current => _sessions.TryGetValue(_profile, out var current) ? current : null;
    private string RuntimeRoot => BotDistribution.StageRuntime(_settings.BotFolder, Path.Combine(AppContext.BaseDirectory, "BotPatch"));
    private string BridgePath => Path.Combine(AppContext.BaseDirectory, "BotPatch", "OasisManager.Bridge.dll");

    private async Task Guard(Func<Task> action)
    {
        if (_busy) return;
        _busy = true;
        try { await action(); }
        catch (Exception ex) { Notice.Text = ex.Message; _log.Write("Error", "Manager", ex.ToString()); }
        finally { _busy = false; Refresh(); }
    }

    private async void Navigate_Click(object sender, RoutedEventArgs e) => await Navigate(((Button)sender).Tag.ToString()!);

    private Task Navigate(string page)
    {
        _page = page;
        foreach (var button in Navigation.Children.OfType<Button>()) button.FontWeight = button.Tag?.ToString() == page ? FontWeights.SemiBold : FontWeights.Normal;
        PageTitle.Text = page switch { "Original" => "Original Bot", _ => page };
        PageSubtitle.Text = page switch
        {
            "Dashboard" => "Process and automation are controlled independently.",
            "General" => "Verified general settings only. Login credentials are never exposed.",
            "Skills" => "Verified scalar settings. Skill lists and mastery selection stay in Original Bot.",
            "Protection" => "Verified recovery thresholds and protection toggles.",
            "Original" => "Safe fallback: the complete original OasisBot window remains a native top-level window.",
            "Logs" => "Bounded local logs. Tokens and credentials are redacted.",
            "Coverage" => "Honest feature coverage — no parity is claimed.",
            _ => "Choose compatible local installations and profile data locations."
        };
        PageHost.Content = page switch
        {
            "General" => new SettingsPage("general", RequestAsync),
            "Skills" => new SettingsPage("skills", RequestAsync),
            "Protection" => new SettingsPage("protection", RequestAsync),
            "Logs" => new LogsPage(_log),
            "Coverage" => new CoveragePage(RequestAsync),
            "Settings" => new SettingsPanel(_settings, updated =>
            {
                _settings = updated;
                SettingsStore.Save(updated);
                ApplyTheme();
                if (!_settings.FirstRunCompleted)
                {
                    _settings = _settings with { FirstRunCompleted = true };
                    SettingsStore.Save(_settings);
                }
                Notice.Text = "Settings saved. Bots are kept running when the Manager exits."; // explicit, user-changeable default
            }),
            "Original" => OriginalPage(),
            _ => Dashboard()
        };
        Refresh();
        return Task.CompletedTask;
    }

    private FrameworkElement Dashboard()
    {
        var panel = new StackPanel();
        var header = new TextBlock { Text = "Your local bot workspace", FontSize = 20, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 16) };
        header.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
        panel.Children.Add(header);
        foreach (var line in new[]
        {
            "1  Launch process — opens OasisBot and authenticates the local Bridge.",
            "2  Log in manually in Original Bot. Complete captcha and character selection yourself.",
            "3  Select a botbase in Original Bot, then return here to start automation.",
            "4  Stop automation does not close OasisBot. Shutdown process closes the selected bot.",
            "Profiles use separate User directories and exclusive locks. No network listener is created."
        })
        {
            var card = new Border { Background = new SolidColorBrush(Color.FromRgb(25, 29, 37)), CornerRadius = new CornerRadius(8), Padding = new Thickness(16), Margin = new Thickness(0, 0, 0, 10) };
            card.Child = new TextBlock { Text = line, TextWrapping = TextWrapping.Wrap, FontSize = 14, Foreground = new SolidColorBrush(Color.FromRgb(190, 199, 212)) };
            panel.Children.Add(card);
        }
        return panel;
    }

    private FrameworkElement OriginalPage()
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = "This build deliberately does not reparent the OasisBot HWND.", FontSize = 17, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, Margin = new Thickness(0, 0, 0, 12) });
        panel.Children.Add(new TextBlock { Text = "The complete original UI is available through Show/Hide. This verified-by-source fallback avoids invisible windows, broken focus, DPI problems and cross-thread Win32 manipulation. Native embedding remains NOT VERIFIED.", TextWrapping = TextWrapping.Wrap, FontSize = 14, Foreground = new SolidColorBrush(Color.FromRgb(170, 179, 194)), Margin = new Thickness(0, 0, 0, 20) });
        var show = new Button { Content = "Show Original Bot", Padding = new Thickness(18, 10, 18, 10), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 8) };
        show.Click += (_, _) => ShowOriginal();
        var hide = new Button { Content = "Hide Original Bot", Padding = new Thickness(18, 10, 18, 10), HorizontalAlignment = HorizontalAlignment.Left };
        hide.Click += (_, _) => HideOriginal();
        panel.Children.Add(show); panel.Children.Add(hide);
        return panel;
    }

    private async void Launch_Click(object sender, RoutedEventArgs e) => await Guard(async () =>
    {
        if (Current != null) throw new InvalidOperationException("This profile already has an active session.");
        ValidateSetup();
        BotDistribution.SeedProfile(_profile, _settings.GameFolder, Path.Combine(_settings.GameFolder, "sro_client.exe"));
        var ownedLock = ProfileLock.Acquire(_profile);
        var session = new BotSession(_profile, ownedLock);
        _sessions[_profile] = session;
        session.StatusChanged += status => Dispatcher.Invoke(Refresh);
        session.ConnectionChanged += _ => Dispatcher.Invoke(Refresh);
        try { await session.LaunchAsync(RuntimeRoot, BridgePath, CancellationToken.None); }
        catch
        {
            _sessions.Remove(_profile);
            try { if (session.Process is { HasExited: false }) session.Process.Kill(); } catch { }
            session.Dispose();
            throw;
        }
        session.Process!.Exited += (_, _) => Dispatcher.Invoke(() =>
        {
            if (_sessions.TryGetValue(_profile, out var stale) && ReferenceEquals(stale, session)) { _sessions.Remove(_profile); session.Dispose(); }
            Refresh();
            });
        Notice.Text = "Process launched and Bridge authenticated. Log in through Original Bot; automation remains stopped.";
    });

    private void ValidateSetup()
    {
        if (string.IsNullOrWhiteSpace(_settings.BotFolder)) throw new InvalidOperationException("Select your OasisBot 2.10.1 folder in Settings.");
        if (string.IsNullOrWhiteSpace(_settings.GameFolder)) throw new InvalidOperationException("Select your Silkroad client folder in Settings.");
        BotDistribution.ValidateFolder(_settings.BotFolder);
    }

    private async void StartAutomation_Click(object sender, RoutedEventArgs e) => await Guard(async () =>
    {
        var response = await RequestAsync("system.startAutomation");
        if (!response.Success) throw new InvalidOperationException(response.Message);
        Notice.Text = "Automation start confirmed by the Bridge.";
    });
    private async void StopAutomation_Click(object sender, RoutedEventArgs e) => await Guard(async () =>
    {
        var response = await RequestAsync("system.stopAutomation");
        if (!response.Success) throw new InvalidOperationException(response.Message);
        Notice.Text = "Automation stop confirmed. The process is still running.";
    });
    private async void Shutdown_Click(object sender, RoutedEventArgs e) => await Guard(async () =>
    {
        if (MessageBox.Show("Shutdown the selected OasisBot process gracefully?", "Confirm shutdown", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        var session = Current ?? throw new InvalidOperationException("No running process for this profile.");
        await session.ShutdownAsync(false, CancellationToken.None);
        _sessions.Remove(_profile); session.Dispose();
        Notice.Text = "Process shut down. Profile lock released.";
    });

    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
    private void ShowOriginal()
    {
        var process = Current?.Process;
        if (process == null || process.HasExited) { Notice.Text = "Launch the selected profile first."; return; }
        IntPtr handle = process.MainWindowHandle;
        if (handle == IntPtr.Zero) { Notice.Text = "Original Bot has not created its main window yet. Wait for startup/login to finish."; return; }
        ShowWindow(handle, 9); SetForegroundWindow(handle);
        Notice.Text = "Original Bot shown. Reparenting is not enabled in this build.";
    }
    private void HideOriginal()
    {
        var process = Current?.Process;
        if (process == null || process.HasExited || process.MainWindowHandle == IntPtr.Zero) { Notice.Text = "Original Bot is not running."; return; }
        if (!ShowWindow(process.MainWindowHandle, 0)) Notice.Text = "Windows did not accept Hide. Use the original window controls.";
    }
    private void ShowOriginal_Click(object sender, RoutedEventArgs e) => ShowOriginal();
    private void HideOriginal_Click(object sender, RoutedEventArgs e) => HideOriginal();

    private async Task<Envelope> RequestAsync(string operation, object? payload = null)
    {
        var session = Current;
        if (session?.Client?.Connected != true) throw new InvalidOperationException("Bridge is disconnected. Launch the process and wait for authentication.");
        var response = await session.Client.RequestAsync(operation, payload);
        if (!response.Success) throw new InvalidOperationException(response.Message ?? "The Bridge rejected the operation.");
        return response;
    }

    private void AddProfile_Click(object sender, RoutedEventArgs e)
    {
        string name = Microsoft.VisualBasic.Interaction.InputBox("Profile name (letters, numbers, spaces, - and _):", "Add profile", "Profile " + (ProfileSelector.Items.Count + 1))?.Trim() ?? "";
        try
        {
            ProfileName.SafeOrThrow(name);
            if (ProfileSelector.Items.Cast<string>().Any(p => p.Equals(name, StringComparison.OrdinalIgnoreCase))) throw new InvalidOperationException("This profile already exists.");
            Directory.CreateDirectory(AppPaths.ProfileRoot(name));
            ProfileSelector.Items.Add(name);
            ProfileSelector.SelectedItem = name;
            Notice.Text = "Profile created. Its bot data will stay in its own User directory.";
        }
        catch (Exception ex) { Notice.Text = ex.Message; }
    }

    private void RemoveProfile_Click(object sender, RoutedEventArgs e)
    {
        if (_sessions.ContainsKey(_profile)) { Notice.Text = "Shutdown this profile before removing it from the list."; return; }
        if (MessageBox.Show($"Remove '{_profile}' from the Manager list? Its data will be retained, not deleted.", "Remove profile", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        var hidden = Path.Combine(AppPaths.Profiles, _profile, "hidden");
        Atomic.WriteAllText(hidden, DateTime.UtcNow.ToString("O"));
        ProfileSelector.Items.Remove(_profile);
        if (ProfileSelector.Items.Count > 0) ProfileSelector.SelectedIndex = 0;
        Notice.Text = "Removed from the list. Profile data was retained and can be restored by deleting its hidden marker.";
    }

    private void ProfileSelector_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ProfileSelector.SelectedItem is string profile) { _profile = profile; ProfileLabel.Text = profile; _ = Navigate(_page); }
    }
    private void Refresh()
    {
        var session = Current;
        var status = session?.Client?.LastStatus;
        StatusViewModel.Process = session?.Process is { HasExited: false } ? "Process: running" : "Process: stopped";
        StatusViewModel.Automation = "Automation: " + (status?.AutomationRunning == true ? "running" : "stopped");
        StatusViewModel.Connection = "Bridge: " + (session?.Client?.Connected == true ? "connected" : "disconnected");
        ConnectionState.Foreground = new SolidColorBrush(session?.Client?.Connected == true ? Color.FromRgb(116, 218, 160) : Color.FromRgb(255, 184, 107));
        LaunchButton.IsEnabled = !_busy && session == null;
        ShutdownButton.IsEnabled = !_busy && session?.Process is { HasExited: false };
        StartButton.IsEnabled = !_busy && session?.Client?.Connected == true && status?.CharacterLoaded == true && status.AutomationRunning != true;
        StopButton.IsEnabled = !_busy && session?.Client?.Connected == true && status?.AutomationRunning == true;
    }
    private void ApplyTheme()
    {
        Wpf.Ui.Appearance.ApplicationThemeManager.Apply(this);
        Background = new System.Windows.Media.SolidColorBrush(_settings.Theme == "Light" ? System.Windows.Media.Color.FromRgb(246, 247, 251) : System.Windows.Media.Color.FromRgb(16, 18, 23));
    }
    protected override async void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (_settings.KeepBotsOnExit) { base.OnClosing(e); return; }
        e.Cancel = true;
        try
        {
            foreach (var session in _sessions.Values.ToArray()) await session.ShutdownAsync(false, CancellationToken.None);
            _sessions.Clear();
            base.OnClosing(e);
        }
        catch (Exception ex) { e.Cancel = true; Notice.Text = "Not all bots closed. Choose 'Keep bots running on exit' or close them manually. " + ex.Message; }
    }
}
