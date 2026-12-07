using Weims.Core;
// SPDX-License-Identifier: GPL-2.0-or-later
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Runtime.InteropServices;

namespace Weims.Manager;
public partial class App : Application
{
    public bool CreateStartupWindow { get; set; } = true;
    public string Theme { get; private set; } = "light";
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern int SetCurrentProcessExplicitAppUserModelID(string appId);
    protected override void OnStartup(StartupEventArgs e)
    {
        if (!CreateStartupWindow) return;
        base.OnStartup(e);
        SetCurrentProcessExplicitAppUserModelID("Weims.Manager");
        DispatcherUnhandledException += (_, args) =>
        {
            args.Handled = true;
            // The Manager's own card where it can be drawn; Windows' message box where drawing is what failed.
            try { ConfirmDialog.Tell(null, Text.Get("操作未完成", "Operation incomplete", "操作が完了していません"), args.Exception.Message); }
            catch { MessageBox.Show(args.Exception.Message, Text.Get("Weims · 操作未完成", "Weims · Operation incomplete", "Weims · 操作が完了していません"), MessageBoxButton.OK, MessageBoxImage.Error); }
        };
        SystemParameters.StaticPropertyChanged += SystemAppearanceChanged;
        string? Arg(string name) { int i = Array.IndexOf(e.Args, name); return i >= 0 && i + 1 < e.Args.Length ? e.Args[i + 1] : null; }
        var repo = Arg("--repo");
        if (repo == null) for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent) if (File.Exists(Path.Combine(dir.FullName, "sources.json"))) { repo = dir.FullName; break; }
        var data = ProfileDirectory.Resolve(Arg("--data-dir"), AppContext.BaseDirectory);
        var languageFile = Path.Combine(data, "language.txt");
        string language = File.Exists(languageFile) ? File.ReadAllText(languageFile).Trim() : "en";
        ApplyLanguage(language);
        var window = new MainWindow(new MainViewModel(data, repo)); MainWindow = window; window.Show();
        // A reinstall puts the light icon back on the shortcuts; once the window is up, match them to the appearance.
        Dispatcher.BeginInvoke(SyncShortcutIcons, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }
    public void ApplyLanguage(string language)
    {
        Text.Current = Text.Parse(language);
        Resources.MergedDictionaries[0] = new ResourceDictionary { Source = new Uri("pack://application:,,,/Weims.Manager;component/Strings/" + Text.Code(Text.Current) + ".xaml", UriKind.Absolute) };
        // Kanji take their Japanese forms from a Japanese font; Chinese and English keep the Chinese one for Han characters.
        Resources["UiFont"] = new FontFamily(Text.Current == Weims.Core.Language.Japanese ? "Segoe UI, Yu Gothic UI, Meiryo UI" : "Segoe UI, Microsoft YaHei UI");
    }
    public void LoadTheme(string dataDirectory)
    {
        var file = Path.Combine(dataDirectory, "theme.txt");
        string choice = "light";
        try { if (File.Exists(file)) choice = File.ReadAllText(file).Trim(); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        ApplyTheme(choice);
    }
    public void ApplyTheme(string choice)
    {
        Theme = choice == "dark" ? "dark" : "light";
        var palette = new ResourceDictionary { Source = new Uri("pack://application:,,,/Weims.Manager;component/Themes/" + (Theme == "dark" ? "Dark" : "Light") + ".xaml", UriKind.Absolute) };
        foreach (var key in palette.Keys) Resources.Remove(key);
        Resources.MergedDictionaries[1] = palette;
        if (SystemParameters.HighContrast)
        {
            // No picture and no glass: the system's own colours, plain.
            Resources["Ink"] = Resources["Muted"] = Resources["Good"] = SystemColors.WindowTextBrush;
            Resources["Canvas"] = Resources["Base"] = Resources["Card"] = Resources["Glass"] = Resources["Inset"] = Resources["PopupFill"] = Resources["Wallpaper"] = SystemColors.WindowBrush;
            Resources["Sidebar"] = SystemColors.ControlBrush;
            Resources["Veil"] = Resources["Highlight"] = Resources["Shadow"] = Brushes.Transparent;
            Resources["Line"] = Resources["InputBorder"] = Resources["Edge"] = SystemColors.WindowTextBrush;
            Resources["Accent"] = Resources["Hover"] = Resources["Tint"] = Resources["PrimaryFill"] = Resources["PrimaryEdge"] = Resources["MeterFill"] = Resources["Tile"] = SystemColors.HighlightBrush;
            Resources["OnAccent"] = SystemColors.HighlightTextBrush;
            Resources["SwitchOff"] = SystemColors.GrayTextBrush;
            Resources["Danger"] = Resources["Badge"] = SystemColors.HighlightBrush;
            Resources["OnDanger"] = SystemColors.HighlightTextBrush;
            Backdrop.Use(null, null);
        }
        else Backdrop.Use(palette["WallpaperImage"] as System.Windows.Media.Imaging.BitmapSource, palette["Veil"] as LinearGradientBrush);
        // The windows' icon (title bar, taskbar, Alt+Tab) is the appearance's: windows take it as {DynamicResource AppIcon}.
        Resources["AppIcon"] = Theme == "dark" ? darkIcon.Value : lightIcon.Value;
        foreach (Window window in Windows) ApplyTitleBar(window);
    }
    // BitmapFrame of the whole .ico, so that Windows picks the right size for each place.
    static readonly Lazy<System.Windows.Media.Imaging.BitmapFrame> lightIcon = new(() => System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/Weims.Manager;component/Assets/weims.ico", UriKind.Absolute)));
    static readonly Lazy<System.Windows.Media.Imaging.BitmapFrame> darkIcon = new(() => System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/Weims.Manager;component/Assets/weims-dark.ico", UriKind.Absolute)));
    /// Gives the app's shortcuts (Start menu, desktop, taskbar pins) the appearance's icon; see ShortcutIcons.
    public void SyncShortcutIcons()
    {
        if (Environment.ProcessPath is { } exe) ShortcutIcons.Sync(exe, Theme == "dark", ShortcutIcons.Known());
    }
    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
    internal void ApplyTitleBar(Window window)
    {
        var handle = new System.Windows.Interop.WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero) return;
        int dark = Theme == "dark" && !SystemParameters.HighContrast ? 1 : 0;
        _ = DwmSetWindowAttribute(handle, 20, ref dark, sizeof(int));
    }
    void SystemAppearanceChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SystemParameters.HighContrast)) Dispatcher.Invoke(() => ApplyTheme(Theme));
    }
    protected override void OnExit(ExitEventArgs e)
    {
        SystemParameters.StaticPropertyChanged -= SystemAppearanceChanged;
        base.OnExit(e);
    }
}
