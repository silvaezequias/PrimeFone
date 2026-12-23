using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using PrimeFone.Services;

namespace PrimeFone;

public partial class MainWindow : Window
{
    readonly AppSettings _settings = DesignMode ? new AppSettings { Ramal = "101", DisplayName = "Recepção" } : AppSettings.Load();
    readonly SipPhone _phone;
    readonly DispatcherTimer _callTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    readonly DispatcherTimer _toastTimer = new() { Interval = TimeSpan.FromSeconds(4) };
    readonly DispatcherTimer _clearConfirmTimer = new() { Interval = TimeSpan.FromSeconds(3) };
    bool _quitting;
    bool _loadingSettings;

    RegState _reg = RegState.Offline;
    string _regText = "";
    CallState _lastCall = CallState.Idle;
    bool _callMinimized;
    string _logFilter = "all";

    static readonly (string Key, string Letters)[] Keys =
    {
        ("1", ""), ("2", "ABC"), ("3", "DEF"),
        ("4", "GHI"), ("5", "JKL"), ("6", "MNO"),
        ("7", "PQRS"), ("8", "TUV"), ("9", "WXYZ"),
        ("*", ""), ("0", "+"), ("#", ""),
    };

    static readonly CultureInfo PtBr = new("pt-BR");

    public MainWindow()
    {
        InitializeComponent();
        _phone = new SipPhone(_settings)
        {
            DoNotDisturb = _settings.DoNotDisturb,
            AutoAnswerAll = _settings.AutoAnswerAll,
        };
        _phone.RegistrationChanged += (s, t) => Dispatcher.Invoke(() => OnRegistration(s, t));
        _phone.CallChanged += s => Dispatcher.Invoke(() => OnCallState(s));
        _phone.CallEnded += r => Dispatcher.Invoke(() => OnCallEnded(r));
        _phone.CallBlocked += n => Dispatcher.Invoke(() => OnCallBlocked(n));

        BuildKeypad(Keypad, DialKey_Click, big: true);
        BuildKeypad(DtmfPad, DtmfKey_Click, big: false);

        _callTimer.Tick += (s, e) => UpdateCallTimer();
        _toastTimer.Tick += (s, e) => { Toast.Visibility = Visibility.Collapsed; _toastTimer.Stop(); };
        _clearConfirmTimer.Tick += (s, e) => ResetClearButton();

        VersionText.Text = $"PrimeFone {typeof(MainWindow).Assembly.GetName().Version?.ToString(3)} · Nvoip SIP/TCP";
        RamalBox.Text = _settings.Ramal;
        NameBox.Text = _settings.DisplayName;
        RememberBox.IsChecked = _settings.RememberLogin;

        if (!_settings.StartupConfigured && !DesignMode)
        {
            try { Startup.Set(true); } catch { }
            _settings.StartupConfigured = true;
            _settings.Save();
        }

        Update55Pill();
        UpdateModeButtons();
        RefreshStatus();
        Loaded += (s, e) => AutoLogin();
    }

    // ---------- window ----------

    bool _previewMode;

    /// <summary>Set before the window is created for --preview/--snapshot: never connects.</summary>
    public static bool DesignMode;

    /// <summary>Design check only (--preview=login|dial|recent|settings|call|dtmf|incoming|banner): shows a screen without connecting.</summary>
    public void Preview(string screen)
    {
        _previewMode = true;
        if (screen == "login") { ShowLogin(); return; }
        ShowMain();
        _reg = RegState.Online;
        RefreshStatus();
        switch (screen)
        {
            case "recent": NavRecent_Click(this, new RoutedEventArgs()); break;
            case "settings": NavSettings_Click(this, new RoutedEventArgs()); break;
            case "call":
            case "dtmf":
                CallNumber.Text = NumberRules.Pretty("5511987654321"); CallName.Text = ""; CallStatus.Text = "01:24";
                if (screen == "dtmf") { DtmfToggle_Click(this, new RoutedEventArgs()); DtmfEcho.Text = "12#"; }
                CallPanel.Visibility = Visibility.Visible; break;
            case "incoming":
                IncomingNumber.Text = NumberRules.Pretty("551133224455"); IncomingName.Text = "Cliente";
                IncomingPanel.Visibility = Visibility.Visible; StartPulse(); break;
            case "banner":
                BannerText.Text = NumberRules.Pretty("5511987654321"); BannerTime.Text = "01:24";
                CallBanner.Visibility = Visibility.Visible;
                ShowStatus("Em chamada", true);
                break;
            default: NumberBox.Text = "11987654321"; NumberBox.CaretIndex = NumberBox.Text.Length; break;
        }
    }

    public void StartHidden()
    {
        // Create the window handle without showing it, so the phone can register at boot.
        var helper = new System.Windows.Interop.WindowInteropHelper(this);
        helper.EnsureHandle();
        AutoLogin();
    }

    public void BringToFront()
    {
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        Topmost = true;
        Topmost = false;
        Focus();
    }

    public void Shutdown()
    {
        _quitting = true;
        _phone.Dispose();
        Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_quitting)
        {
            e.Cancel = true;
            Hide();
        }
        base.OnClosing(e);
    }

    void TitleBar_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    void Root_SizeChanged(object sender, SizeChangedEventArgs e) =>
        Root.Clip = new RectangleGeometry(new Rect(0, 0, Root.ActualWidth, Root.ActualHeight), 11, 11);

    void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    void Close_Click(object sender, RoutedEventArgs e) => Hide();

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (CallPanel.Visibility == Visibility.Visible && DtmfPad.Visibility == Visibility.Visible)
        {
            var ch = KeyToChar(e);
            if (ch is char c) { SendDtmf(c); e.Handled = true; }
        }
        else if (IncomingPanel.Visibility == Visibility.Visible && e.Key == Key.Enter)
        {
            Answer_Click(this, new RoutedEventArgs());
            e.Handled = true;
        }
    }

    // ---------- login ----------

    void AutoLogin()
    {
        if (_previewMode || DesignMode || _phone.Registration != RegState.Offline) return;
        var pass = _settings.GetPassword();
        if (_settings.RememberLogin && !string.IsNullOrEmpty(_settings.Ramal) && !string.IsNullOrEmpty(pass))
        {
            ShowMain();
            _ = _phone.StartAsync(_settings.Ramal, pass, _settings.DisplayName);
        }
        else ShowLogin();
    }

    void Login_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) Login_Click(sender, e);
    }

    async void Login_Click(object sender, RoutedEventArgs e)
    {
        var ramal = new string(RamalBox.Text.Where(char.IsDigit).ToArray());
        var pass = PasswordBox.Password;
        if (ramal.Length == 0 || pass.Length == 0)
        {
            ShowLoginError("Preencha o ramal e a senha.");
            return;
        }

        LoginError.Visibility = Visibility.Collapsed;
        LoginButton.IsEnabled = false;
        LoginButton.Content = "Conectando…";

        _settings.Ramal = ramal;
        _settings.DisplayName = NameBox.Text.Trim();
        _settings.RememberLogin = RememberBox.IsChecked == true;
        _settings.SetPassword(_settings.RememberLogin ? pass : null);
        _settings.Save();

        _awaitingLogin = true;
        await _phone.StartAsync(ramal, pass, _settings.DisplayName);
    }

    bool _awaitingLogin;

    void ShowLoginError(string text)
    {
        LoginError.Text = text;
        LoginError.Visibility = Visibility.Visible;
        LoginButton.IsEnabled = true;
        LoginButton.Content = "Entrar";
    }

    void Logout_Click(object sender, RoutedEventArgs e)
    {
        _phone.Stop();
        _settings.SetPassword(null);
        _settings.Save();
        PasswordBox.Password = "";
        ShowLogin();
    }

    // ---------- registration / status ----------

    void OnRegistration(RegState state, string text)
    {
        _reg = state;
        _regText = text;
        RefreshStatus();

        if (state == RegState.Online)
        {
            if (_awaitingLogin) { _awaitingLogin = false; ShowMain(); }
        }
        else if (state == RegState.Failed)
        {
            if (_awaitingLogin)
            {
                _awaitingLogin = false;
                _phone.Stop();
                ShowLoginError(text);
            }
            else ShowToast(text);
        }
        UpdateDialHint();
        UpdateCallButton();
    }

    /// <summary>Title-bar chip and tray text: call &gt; connection problems &gt; do-not-disturb &gt; online.</summary>
    void RefreshStatus()
    {
        string label;
        bool active;
        if (_phone.Call != CallState.Idle)
        {
            (label, active) = (_phone.Call == CallState.Incoming ? "Tocando" : "Em chamada", true);
        }
        else
        {
            (label, active) = _reg switch
            {
                RegState.Online when _settings.DoNotDisturb => ("Não perturbe", false),
                RegState.Online when _settings.AutoAnswerAll => ("Online · auto", true),
                RegState.Online => ("Online", true),
                RegState.Connecting => ("Conectando", false),
                RegState.Failed => ("Erro", false),
                _ => ("Offline", false),
            };
        }
        ShowStatus(label, active);
        if (Application.Current is App app && !string.IsNullOrEmpty(_settings.Ramal))
            app.SetTrayStatus($"{_settings.Ramal} · {label}");
    }

    /// <summary>Filled dot = can talk; hollow dot = cannot. The label always says which.</summary>
    void ShowStatus(string label, bool active)
    {
        var brush = Res(active ? "OnBar" : "OnBarMuted");
        StatusDot.Stroke = brush;
        StatusDot.Fill = active ? brush : Brushes.Transparent;
        StatusText.Text = label;
        StatusText.Foreground = brush;
    }

    Brush Res(string key) => (Brush)FindResource(key);

    /// <summary>On/off look of a button: solid ink when on, gray when off.</summary>
    void SetToggle(Button b, bool on)
    {
        b.Background = Res(on ? "Ink" : "Surface");
        b.Tag = Res(on ? "InkHover" : "Surface2");
        b.Foreground = Res(on ? "OnInk" : "Text");
    }

    // ---------- navigation ----------

    FrameworkElement _currentTab = null!;

    void ShowLogin()
    {
        LoginPanel.Visibility = Visibility.Visible;
        DialPanel.Visibility = RecentPanel.Visibility = Visibility.Collapsed;
        SettingsPanel.Visibility = Visibility.Collapsed;
        NavBar.Visibility = Visibility.Collapsed;
        CallBanner.Visibility = Visibility.Collapsed;
        LoginButton.IsEnabled = true;
        LoginButton.Content = "Entrar";
        RamalBox.Focus();
    }

    void ShowMain()
    {
        LoginPanel.Visibility = Visibility.Collapsed;
        NavBar.Visibility = Visibility.Visible;
        ShowTab(DialPanel);
    }

    void ShowTab(FrameworkElement tab)
    {
        _currentTab = tab;
        DialPanel.Visibility = tab == DialPanel ? Visibility.Visible : Visibility.Collapsed;
        RecentPanel.Visibility = tab == RecentPanel ? Visibility.Visible : Visibility.Collapsed;
        SettingsPanel.Visibility = tab == SettingsPanel ? Visibility.Visible : Visibility.Collapsed;
        foreach (var (button, panel) in new (Button, FrameworkElement)[] { (NavDial, DialPanel), (NavRecent, RecentPanel), (NavSettings, SettingsPanel) })
        {
            button.Foreground = Res(tab == panel ? "Text" : "Muted");
            button.FontWeight = tab == panel ? FontWeights.Bold : FontWeights.Medium;
        }
        if (tab == DialPanel) NumberBox.Focus();
    }

    void NavDial_Click(object sender, RoutedEventArgs e) => ShowTab(DialPanel);

    void NavRecent_Click(object sender, RoutedEventArgs e)
    {
        LoadRecents();
        MissedDot.Visibility = Visibility.Collapsed;
        ShowTab(RecentPanel);
    }

    void NavSettings_Click(object sender, RoutedEventArgs e)
    {
        LoadSettingsTab();
        ShowTab(SettingsPanel);
    }

    // ---------- dialer ----------

    void BuildKeypad(UniformGrid grid, RoutedEventHandler handler, bool big)
    {
        foreach (var (key, letters) in Keys)
        {
            var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            stack.Children.Add(new TextBlock
            {
                Text = key, FontSize = big ? 24 : 22, FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = key is "*" ? new Thickness(0, 5, 0, -5) : new Thickness(0),
            });
            if (letters.Length > 0)
                stack.Children.Add(new TextBlock
                {
                    Text = letters, FontSize = 10, Foreground = Res("Muted"),
                    HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, -2, 0, 0),
                });
            var b = new Button { Style = (Style)FindResource("KeyButton"), Content = stack, DataContext = key };
            if (!big) { b.Height = 52; b.Margin = new Thickness(4, 3, 4, 3); }
            b.Click += handler;
            grid.Children.Add(b);
        }
    }

    void DialKey_Click(object sender, RoutedEventArgs e)
    {
        var key = (string)((Button)sender).DataContext;
        var pos = NumberBox.CaretIndex;
        NumberBox.Text = NumberBox.Text.Insert(pos, key);
        NumberBox.CaretIndex = pos + 1;
        NumberBox.Focus();
    }

    void Backspace_Click(object sender, RoutedEventArgs e)
    {
        var t = NumberBox.Text;
        if (t.Length == 0) return;
        var pos = NumberBox.CaretIndex == 0 ? t.Length : NumberBox.CaretIndex;
        NumberBox.Text = t.Remove(pos - 1, 1);
        NumberBox.CaretIndex = pos - 1;
        NumberBox.Focus();
    }

    void NumberBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        BackspaceButton.Visibility = NumberBox.Text.Length > 0 ? Visibility.Visible : Visibility.Hidden;
        NumberBox.FontSize = NumberBox.Text.Length > 13 ? 20 : 28;
        UpdateDialHint();
        UpdateCallButton();
    }

    void NumberBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) Call_Click(sender, e);
    }

    void UpdateDialHint()
    {
        if (_reg is RegState.Connecting or RegState.Failed && !_previewMode)
        {
            DialHint.Text = _regText;
            HighlightHint(_reg == RegState.Failed);
            return;
        }
        HighlightHint(false);
        var typed = NumberBox.Text;
        var digits = new string(typed.Where(c => char.IsDigit(c) || c is '*' or '#').ToArray());
        if (digits.Length == 0)
        {
            DialHint.Text = _settings.Add55 ? "Digite o número com DDD — o 55 entra sozinho" : "Digite o número com 55 e DDD";
            return;
        }
        var dial = NumberRules.ForDialing(typed, _settings.Add55);
        if (dial != digits)
        {
            DialHint.Text = "Será discado: " + NumberRules.Pretty(dial);
            HighlightHint(true);
        }
        else if (dial.StartsWith("55") && dial.Length is 12 or 13)
            DialHint.Text = NumberRules.Pretty(dial);
        else if (!_settings.Add55 && dial.Length is 10 or 11)
        {
            DialHint.Text = "Sem o 55 — a Nvoip pode recusar";
            HighlightHint(true);
        }
        else DialHint.Text = "";
    }

    void HighlightHint(bool on)
    {
        DialHint.Foreground = Res(on ? "Text" : "Muted");
        DialHint.FontWeight = on ? FontWeights.SemiBold : FontWeights.Medium;
    }

    void UpdateCallButton()
    {
        bool inCall = _phone.Call != CallState.Idle;
        CallButtonText.Text = inCall ? "Ver chamada" : "Ligar";
        CallButton.IsEnabled = inCall || _previewMode
            || (_phone.Registration == RegState.Online && NumberBox.Text.Any(char.IsDigit));
    }

    async void Call_Click(object sender, RoutedEventArgs e)
    {
        if (!CallButton.IsEnabled) return;
        if (_phone.Call != CallState.Idle)
        {
            // Already in a call: the button just brings the call screen back.
            OpenCallPanel();
            return;
        }
        var number = NumberRules.ForDialing(NumberBox.Text, _settings.Add55);
        if (number.Length == 0) return;
        _callMinimized = false;
        ResetCallPanel(number, null);
        CallStatus.Text = "Chamando…";
        await _phone.DialAsync(number);
    }

    void Add55_Click(object sender, RoutedEventArgs e)
    {
        _settings.Add55 = !_settings.Add55;
        _settings.Save();
        Update55Pill();
        UpdateDialHint();
        NumberBox.Focus();
    }

    void Update55Pill()
    {
        bool on = _settings.Add55;
        SetToggle(Add55Button, on);
        Add55Text.TextDecorations = on ? null : TextDecorations.Strikethrough;
        Add55Button.ToolTip = on
            ? "Adicionar 55 automaticamente: ligado\nSe você já digitou o 55, ele não é repetido."
            : "Adicionar 55 automaticamente: desligado";
    }

    // ---------- auto-answer / do not disturb ----------

    void AutoAnswerToggle_Click(object sender, RoutedEventArgs e)
    {
        _settings.AutoAnswerAll = !_settings.AutoAnswerAll;
        if (_settings.AutoAnswerAll) _settings.DoNotDisturb = false;
        ApplyModes();
        ShowToast(_settings.AutoAnswerAll ? "Atender automático ligado — toda chamada é atendida sozinha" : "Atender automático desligado");
    }

    void DndToggle_Click(object sender, RoutedEventArgs e)
    {
        _settings.DoNotDisturb = !_settings.DoNotDisturb;
        if (_settings.DoNotDisturb) _settings.AutoAnswerAll = false;
        ApplyModes();
        ShowToast(_settings.DoNotDisturb ? "Não perturbe ligado — chamadas recebidas são recusadas" : "Não perturbe desligado");
    }

    void ApplyModes()
    {
        _phone.AutoAnswerAll = _settings.AutoAnswerAll;
        _phone.DoNotDisturb = _settings.DoNotDisturb;
        _settings.Save();
        UpdateModeButtons();
        RefreshStatus();
        NumberBox.Focus();
    }

    void UpdateModeButtons()
    {
        bool auto = _settings.AutoAnswerAll, dnd = _settings.DoNotDisturb;

        SetToggle(AutoAnswerButton, auto);
        AutoAnswerIcon.Foreground = AutoAnswerBadge.Background = AutoAnswerButton.Foreground;
        AutoAnswerLetter.Foreground = AutoAnswerButton.Background;
        AutoAnswerButton.ToolTip = auto ? "Atender automático: ligado" : "Atender automático: desligado";

        SetToggle(DndButton, dnd);
        DndIcon.Foreground = DndButton.Foreground;
        DndButton.ToolTip = dnd ? "Não perturbe: ligado" : "Não perturbe: desligado";
    }

    void OnCallBlocked(string number)
    {
        MissedDot.Visibility = Visibility.Visible;
        ShowToast($"Recusada (não perturbe): {NumberRules.Pretty(number)}");
        if (RecentPanel.Visibility == Visibility.Visible) LoadRecents();
    }

    // ---------- call ----------

    void OnCallState(CallState state)
    {
        var previous = _lastCall;
        _lastCall = state;
        bool newCall = previous is CallState.Idle or CallState.Incoming;

        switch (state)
        {
            case CallState.Incoming:
                _callMinimized = false;
                CallBanner.Visibility = Visibility.Collapsed;
                IncomingNumber.Text = NumberRules.Pretty(_phone.RemoteNumber ?? "");
                IncomingName.Text = NameOrEmpty(_phone.RemoteName, _phone.RemoteNumber);
                IncomingPanel.Visibility = Visibility.Visible;
                StartPulse();
                BringToFront();
                break;
            case CallState.Dialing:
            case CallState.RemoteRinging:
            case CallState.Connected:
                IncomingPanel.Visibility = Visibility.Collapsed;
                StopPulse();
                if (newCall && CallPanel.Visibility != Visibility.Visible)
                    ResetCallPanel(_phone.RemoteNumber ?? NumberBox.Text, _phone.RemoteName);
                if (!_callMinimized) OpenCallPanel();
                CallStatus.Foreground = Res("Text");
                CallStatus.Text = state switch
                {
                    CallState.Dialing => "Chamando…",
                    CallState.RemoteRinging => "Tocando…",
                    _ => "00:00",
                };
                _callTimer.Start();
                UpdateCallTimer();
                break;
            case CallState.Idle:
                break;
        }
        RefreshStatus();
        UpdateCallButton();
    }

    /// <summary>Clears the call screen for a new call (mute off, keypad hidden).</summary>
    void ResetCallPanel(string number, string? name)
    {
        CallNumber.Text = NumberRules.Pretty(number);
        CallName.Text = NameOrEmpty(name, number);
        CallStatus.Foreground = Res("Text");
        DtmfEcho.Text = "";
        DtmfPad.Visibility = Visibility.Collapsed;
        CallAvatar.Visibility = Visibility.Visible;
        SetToggle(DtmfButton, false);
        SetMute(false);
    }

    void OpenCallPanel()
    {
        _callMinimized = false;
        CallBanner.Visibility = Visibility.Collapsed;
        CallPanel.Visibility = Visibility.Visible;
    }

    void CallMinimize_Click(object sender, RoutedEventArgs e)
    {
        if (_phone.Call == CallState.Idle && !_previewMode) { CallPanel.Visibility = Visibility.Collapsed; return; }
        _callMinimized = true;
        CallPanel.Visibility = Visibility.Collapsed;
        UpdateBanner();
        CallBanner.Visibility = Visibility.Visible;
        ShowTab(_currentTab ?? DialPanel);
    }

    void CallBanner_Click(object sender, RoutedEventArgs e)
    {
        if (_phone.Call == CallState.Idle && !_previewMode) { CallBanner.Visibility = Visibility.Collapsed; return; }
        OpenCallPanel();
    }

    void OnCallEnded(string reason)
    {
        _callTimer.Stop();
        StopPulse();
        _lastCall = CallState.Idle;
        _callMinimized = false;
        CallBanner.Visibility = Visibility.Collapsed;
        bool wasIncoming = IncomingPanel.Visibility == Visibility.Visible;
        IncomingPanel.Visibility = Visibility.Collapsed;
        if (CallPanel.Visibility == Visibility.Visible)
        {
            CallStatus.Text = reason;
            CallStatus.Foreground = Res("Muted");
            var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.6) };
            t.Tick += (s, e) =>
            {
                t.Stop();
                if (_phone.Call == CallState.Idle) CallPanel.Visibility = Visibility.Collapsed;
                CallStatus.Foreground = Res("Text");
            };
            t.Start();
        }
        if (wasIncoming || reason == "Chamada perdida") MissedDot.Visibility = Visibility.Visible;
        if (reason != "Chamada encerrada") ShowToast(reason);
        if (RecentPanel.Visibility == Visibility.Visible) LoadRecents();
        RefreshStatus();
        UpdateCallButton();
    }

    void UpdateCallTimer()
    {
        if (_phone.Call == CallState.Connected && _phone.ConnectedAt is DateTime t)
            CallStatus.Text = FormatDuration(DateTime.Now - t);
        UpdateBanner();
    }

    void UpdateBanner()
    {
        var who = _phone.RemoteName is { Length: > 0 } n && n != _phone.RemoteNumber ? n : NumberRules.Pretty(_phone.RemoteNumber ?? "");
        BannerText.Text = who.Length > 0 ? who : "Em chamada";
        BannerTime.Text = _phone.Call switch
        {
            CallState.Connected when _phone.ConnectedAt is DateTime t => FormatDuration(DateTime.Now - t),
            CallState.Dialing => "chamando…",
            CallState.RemoteRinging => "tocando…",
            _ => "",
        };
    }

    static string FormatDuration(TimeSpan d) => d.TotalHours >= 1 ? d.ToString(@"h\:mm\:ss") : d.ToString(@"mm\:ss");

    async void Answer_Click(object sender, RoutedEventArgs e)
    {
        StopPulse();
        IncomingPanel.Visibility = Visibility.Collapsed;
        ResetCallPanel(_phone.RemoteNumber ?? "", _phone.RemoteName);
        OpenCallPanel();
        CallStatus.Text = "Conectando…";
        await _phone.AnswerAsync();
    }

    void Reject_Click(object sender, RoutedEventArgs e) => _phone.Reject();
    void HangUp_Click(object sender, RoutedEventArgs e)
    {
        if (_phone.Call == CallState.Idle) { CallPanel.Visibility = Visibility.Collapsed; return; }
        _phone.HangUp();
    }

    void Mute_Click(object sender, RoutedEventArgs e) => SetMute(!_phone.Muted);

    void SetMute(bool muted)
    {
        _phone.Muted = muted;
        MuteGlyph.Text = muted ? "" : "";
        SetToggle(MuteButton, muted);
        MuteLabel.Text = muted ? "Mudo ativo" : "Mudo";
    }

    void DtmfToggle_Click(object sender, RoutedEventArgs e)
    {
        bool show = DtmfPad.Visibility != Visibility.Visible;
        DtmfPad.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        CallAvatar.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
        SetToggle(DtmfButton, show);
    }

    void DtmfKey_Click(object sender, RoutedEventArgs e) => SendDtmf(((string)((Button)sender).DataContext)[0]);

    void SendDtmf(char c)
    {
        _phone.SendDtmf(c);
        DtmfEcho.Text = (DtmfEcho.Text + c) is var s && s.Length > 16 ? s[^16..] : s;
    }

    static char? KeyToChar(KeyEventArgs e) => e.Key switch
    {
        >= Key.D0 and <= Key.D9 when Keyboard.Modifiers == ModifierKeys.None => (char)('0' + (e.Key - Key.D0)),
        >= Key.NumPad0 and <= Key.NumPad9 => (char)('0' + (e.Key - Key.NumPad0)),
        Key.Multiply => '*',
        Key.D8 when Keyboard.Modifiers == ModifierKeys.Shift => '*',
        Key.D3 when Keyboard.Modifiers == ModifierKeys.Shift => '#',
        _ => null,
    };

    void StartPulse()
    {
        var a = new DoubleAnimation(0.7, 1.0, TimeSpan.FromSeconds(1.1)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever };
        PulseScale.BeginAnimation(ScaleTransform.ScaleXProperty, a);
        PulseScale.BeginAnimation(ScaleTransform.ScaleYProperty, a);
    }

    void StopPulse()
    {
        PulseScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        PulseScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
    }

    // ---------- call log (Registros) ----------

    void LoadRecents()
    {
        var records = (DesignMode ? SampleLog() : CallHistory.Load()).Where(r => _logFilter switch
        {
            "missed" => r.Direction == CallDirection.Missed,
            "out" => r.Direction == CallDirection.Outgoing,
            "in" => r.Direction == CallDirection.Incoming,
            _ => true,
        }).OrderByDescending(r => r.Start).ToList();

        var rows = new List<LogRow>();
        DateTime? day = null;
        foreach (var r in records)
        {
            if (day != r.Start.Date)
            {
                day = r.Start.Date;
                rows.Add(new LogHeader { Text = DayLabel(r.Start.Date) });
            }
            rows.Add(ToEntry(r));
        }

        RecentList.ItemsSource = rows;
        RecentEmpty.Text = _logFilter switch
        {
            "missed" => "Nenhuma chamada perdida.",
            "out" => "Nenhuma ligação efetuada.",
            "in" => "Nenhuma ligação recebida.",
            _ => "Nenhuma ligação ainda.",
        };
        RecentEmpty.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ClearLogButton.Visibility = CallHistory.Load().Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Made-up calls for the design check, so nobody's real log ends up in a screenshot.</summary>
    static List<CallRecord> SampleLog()
    {
        static CallRecord Call(double hoursAgo, CallDirection d, string number, string? name, int seconds) => new()
        { Start = DateTime.Today.AddHours(11 - hoursAgo), Direction = d, Number = number, Name = name, DurationSeconds = seconds };
        return new()
        {
            Call(0.4, CallDirection.Missed, "5511987654321", null, 0),
            Call(1.2, CallDirection.Outgoing, "551133224455", "Fornecedor", 184),
            Call(2.1, CallDirection.Incoming, "102", "Laboratório", 47),
            Call(20, CallDirection.Outgoing, "5511912345678", null, 312),
            Call(21, CallDirection.Missed, "551140028922", null, 0),
        };
    }

    LogEntry ToEntry(CallRecord r)
    {
        var (glyph, label) = r.Direction switch
        {
            CallDirection.Outgoing => ("", "Efetuada"),
            CallDirection.Incoming => ("", "Recebida"),
            _ => ("", "Perdida"),
        };
        bool missed = r.Direction == CallDirection.Missed;
        var parts = new List<string> { label };
        if (r.DurationSeconds > 0) parts.Add(FormatDuration(TimeSpan.FromSeconds(r.DurationSeconds)));
        if (r.DurationSeconds == 0 && !string.IsNullOrWhiteSpace(r.Result) && r.Result != "Chamada encerrada" && r.Result != "Chamada perdida")
            parts.Add(r.Result!);
        var hasName = !string.IsNullOrWhiteSpace(r.Name) && r.Name != r.Number;
        var title = hasName ? r.Name! : NumberRules.Pretty(r.Number);
        if (hasName) parts.Insert(0, NumberRules.Pretty(r.Number));

        return new LogEntry
        {
            Record = r,
            Glyph = glyph,
            GlyphBrush = Res(missed ? "OnInk" : "Text"),
            GlyphBack = Res(missed ? "Ink" : "Surface2"),
            Title = title,
            TitleWeight = missed ? FontWeights.Bold : FontWeights.Medium,
            Subtitle = string.Join(" · ", parts),
            Time = r.Start.ToString("HH:mm"),
        };
    }

    static string DayLabel(DateTime d)
    {
        if (d == DateTime.Today) return "HOJE";
        if (d == DateTime.Today.AddDays(-1)) return "ONTEM";
        var fmt = d.Year == DateTime.Today.Year ? "ddd, dd/MM" : "dd/MM/yyyy";
        return d.ToString(fmt, PtBr).ToUpperInvariant();
    }

    void LogFilter_Checked(object sender, RoutedEventArgs e)
    {
        _logFilter = (string)((RadioButton)sender).Tag;
        if (IsLoaded) LoadRecents();
    }

    void RecentList_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (RecentList.SelectedItem is LogEntry item) DialFromLog(item.Record.Number);
    }

    void LogCall_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is LogEntry item) DialFromLog(item.Record.Number);
    }

    void LogCopy_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is LogEntry item)
        {
            try { Clipboard.SetText(item.Record.Number); ShowToast("Número copiado"); } catch { }
        }
    }

    void DialFromLog(string number)
    {
        if (_phone.Call != CallState.Idle) { ShowToast("Você já está em uma chamada"); OpenCallPanel(); return; }
        NumberBox.Text = number;
        NumberBox.CaretIndex = NumberBox.Text.Length;
        ShowTab(DialPanel);
        if (CallButton.IsEnabled) Call_Click(this, new RoutedEventArgs());
    }

    bool _clearArmed;

    void ClearLog_Click(object sender, RoutedEventArgs e)
    {
        if (!_clearArmed)
        {
            _clearArmed = true;
            ClearLogText.Text = "Confirmar limpeza?";
            ClearLogText.Foreground = Res("Text");
            ClearLogText.FontWeight = FontWeights.Bold;
            _clearConfirmTimer.Start();
            return;
        }
        ResetClearButton();
        CallHistory.Clear();
        MissedDot.Visibility = Visibility.Collapsed;
        LoadRecents();
        ShowToast("Registros apagados");
    }

    void ResetClearButton()
    {
        _clearConfirmTimer.Stop();
        _clearArmed = false;
        ClearLogText.Text = "Limpar";
        ClearLogText.Foreground = Res("Muted");
        ClearLogText.FontWeight = FontWeights.SemiBold;
    }

    // ---------- settings ----------

    void LoadSettingsTab()
    {
        _loadingSettings = true;
        AccountTitle.Text = string.IsNullOrWhiteSpace(_settings.DisplayName) ? $"Ramal {_settings.Ramal}" : _settings.DisplayName;
        AccountSubtitle.Text = $"Ramal {_settings.Ramal} · {SipPhone.Domain}";

        MicCombo.ItemsSource = new[] { "Padrão do Windows" }.Concat(AudioEngine.InputDevices()).ToList();
        MicCombo.SelectedIndex = Math.Clamp(_settings.InputDevice + 1, 0, MicCombo.Items.Count - 1);
        SpeakerCombo.ItemsSource = new[] { "Padrão do Windows" }.Concat(AudioEngine.OutputDevices()).ToList();
        SpeakerCombo.SelectedIndex = Math.Clamp(_settings.OutputDevice + 1, 0, SpeakerCombo.Items.Count - 1);

        StartupBox.IsChecked = Startup.IsEnabled();
        AutoAnswerBox.IsChecked = _settings.AutoAnswerEnabled;
        AutoAnswerNumbersBox.Text = _settings.AutoAnswerNumbers;
        AutoAnswerNumbersBox.IsEnabled = _settings.AutoAnswerEnabled;
        _loadingSettings = false;
    }

    void Device_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingSettings) return;
        _settings.InputDevice = MicCombo.SelectedIndex - 1;
        _settings.OutputDevice = SpeakerCombo.SelectedIndex - 1;
        _settings.Save();
    }

    void Startup_Click(object sender, RoutedEventArgs e)
    {
        try { Startup.Set(StartupBox.IsChecked == true); }
        catch (Exception ex) { ShowToast("Não foi possível alterar: " + ex.Message); }
    }

    void AutoAnswer_Click(object sender, RoutedEventArgs e)
    {
        _settings.AutoAnswerEnabled = AutoAnswerBox.IsChecked == true;
        AutoAnswerNumbersBox.IsEnabled = _settings.AutoAnswerEnabled;
        _settings.Save();
    }

    void AutoAnswerNumbers_LostFocus(object sender, RoutedEventArgs e)
    {
        _settings.AutoAnswerNumbers = AutoAnswerNumbersBox.Text.Trim();
        _settings.Save();
    }

    void OpenLogs_Click(object sender, RoutedEventArgs e) =>
        Process.Start(new ProcessStartInfo("explorer.exe", Paths.Logs) { UseShellExecute = true });

    // ---------- helpers ----------

    void ShowToast(string text)
    {
        ToastText.Text = text;
        Toast.Visibility = Visibility.Visible;
        _toastTimer.Stop();
        _toastTimer.Start();
    }

    static string NameOrEmpty(string? name, string? number) =>
        string.IsNullOrWhiteSpace(name) || name == number ? "" : name;
}
