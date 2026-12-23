using System.Windows;
using PrimeFone.Services;
using Forms = System.Windows.Forms;

namespace PrimeFone;

public partial class App : Application
{
    const string InstanceName = "PrimeFone.SingleInstance";
    Mutex? _mutex;
    EventWaitHandle? _showSignal;
    Forms.NotifyIcon? _tray;
    MainWindow? _window;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        LoadTheme(e.Args.Contains("--tema=escuro") || (!e.Args.Contains("--tema=claro") && WindowsUsesDarkTheme()));

        bool isPreview = e.Args.Any(a => a.StartsWith("--preview=") || a.StartsWith("--snapshot="));
        bool first = true;
        PrimeFone.MainWindow.DesignMode = isPreview;
        if (!isPreview) _mutex = new Mutex(true, InstanceName, out first);
        if (!first)
        {
            // Already running: ask the open copy to show itself.
            try { EventWaitHandle.OpenExisting(InstanceName + ".Show").Set(); } catch { }
            Shutdown();
            return;
        }
        _showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, InstanceName + (isPreview ? ".Preview" : ".Show"));
        new Thread(() =>
        {
            while (_showSignal.WaitOne()) Dispatcher.Invoke(ShowWindow);
        }) { IsBackground = true }.Start();

        DispatcherUnhandledException += (s, ex) =>
        {
            Log.Write("ui error: " + ex.Exception);
            ex.Handled = true;
        };

        var snapshot = e.Args.FirstOrDefault(a => a.StartsWith("--snapshot="));
        if (snapshot is not null) { RenderSnapshots(snapshot["--snapshot=".Length..]); return; }

        _window = new MainWindow();
        CreateTray();

        var preview = e.Args.FirstOrDefault(a => a.StartsWith("--preview="));
        if (preview is not null) { _window.Show(); _window.Preview(preview["--preview=".Length..]); return; }

        bool minimized = e.Args.Contains("--minimized");
        if (!minimized) _window.Show();
        else _window.StartHidden();
    }

    /// <summary>Colors first, then the control styles that use them. Follows Windows when the app starts.</summary>
    void LoadTheme(bool dark)
    {
        foreach (var name in new[] { dark ? "Escuro" : "Claro", "Estilos" })
            Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri($"pack://application:,,,/Themes/{name}.xaml") });
    }

    static bool WindowsUsesDarkTheme() =>
        Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is 0;

    void CreateTray()
    {
        var iconStream = GetResourceStream(new Uri("pack://application:,,,/Assets/app.ico"))!.Stream;
        _tray = new Forms.NotifyIcon
        {
            Icon = new System.Drawing.Icon(iconStream),
            Text = "PrimeFone",
            Visible = true,
            ContextMenuStrip = new Forms.ContextMenuStrip(),
        };
        _tray.ContextMenuStrip.Items.Add("Abrir PrimeFone", null, (s, e) => ShowWindow());
        _tray.ContextMenuStrip.Items.Add("Sair", null, (s, e) => Quit());
        _tray.MouseClick += (s, e) => { if (e.Button == Forms.MouseButtons.Left) ShowWindow(); };
    }

    public void SetTrayStatus(string text) { if (_tray is not null) _tray.Text = ("PrimeFone · " + text)[..Math.Min(63, 12 + text.Length)]; }

    public void ShowWindow() => _window?.BringToFront();

    public void Quit()
    {
        _window?.Shutdown();
        if (_tray is not null) { _tray.Visible = false; _tray.Dispose(); }
        Shutdown();
    }

    /// <summary>Design check: renders each screen to a PNG in the given folder, then exits.</summary>
    void RenderSnapshots(string dir)
    {
        System.IO.Directory.CreateDirectory(dir);
        foreach (var screen in new[] { "login", "dial", "recent", "settings", "banner", "call", "dtmf", "incoming" })
        {
            var w = new MainWindow { WindowStartupLocation = WindowStartupLocation.Manual, Left = -4000, Top = -4000, ShowActivated = false };
            w.Show();
            w.Preview(screen);
            w.UpdateLayout();
            w.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            var root = (System.Windows.FrameworkElement)w.Content;
            var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
            bmp.Render(root);
            var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
            enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
            using (var f = System.IO.File.Create(System.IO.Path.Combine(dir, screen + ".png"))) enc.Save(f);
            w.Shutdown();
        }
        Shutdown();
    }
}
