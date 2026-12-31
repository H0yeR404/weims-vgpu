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
    /// <summary>The appearances, as ThemeFile names them: Light (the default) and Dark are plain, in VS Code's default
    /// colours; Snow and Shadow are frosted glass over their pictures; Custom is glass over the user's own picture.</summary>
    public static readonly string[] Themes = ["light", "dark", "snow", "shadow", "custom"];
    public string Theme { get; private set; } = "light";
    /// <summary>
    /// The saved appearance. Not theme.txt, which 1.3.0 and before wrote and which is left unread: there Light and Dark
    /// were the snow and shadow pictures. After this update everyone starts on the plain Light and chooses again.
    /// </summary>
    public const string ThemeFile = "appearance.txt";
    /// <summary>Whether the appearance in use is dark: the title bar, the icon and the shortcuts follow this.</summary>
    public bool IsDark { get; private set; }
    /// <summary>The appearance's app icon, one of Assets' .ico files: VS Code's colours for Light and Dark, the snow
    /// and shadow icons for Snow and Shadow (and for a custom picture, by its glass). weims.ico is the exe's own.</summary>
    public string IconFile { get; private set; } = ShortcutIcons.VsCodeLightIconFile;
    string? themeDirectory;
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern int SetCurrentProcessExplicitAppUserModelID(string appId);
    protected override void OnStartup(StartupEventArgs e)
    {
        if (!CreateStartupWindow) return;
        base.OnStartup(e);
        SetCurrentProcessExplicitAppUserModelID("Weims.Manager.Preview");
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
        var window = new MainWindow(new MainViewModel(data, repo)); MainWindow = window;
        if (Arg("--display") is { } screen && !WindowPlacement.Place(window, screen))
        {
            // An explicitly requested monitor must not silently fall back to the primary screen.
            Shutdown(2);
            return;
        }
        window.Show();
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
        themeDirectory = dataDirectory;
        var file = Path.Combine(dataDirectory, ThemeFile);
        string choice = "light";
        try { if (File.Exists(file)) choice = File.ReadAllText(file).Trim(); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        ApplyTheme(choice);
    }
    public void ApplyTheme(string choice)
    {
        // The custom appearance needs its picture; without one that can be read it is the default.
        var picture = choice == "custom" ? CustomBackground.Load(themeDirectory) : null;
        Theme = Array.IndexOf(Themes, choice) >= 0 && (choice != "custom" || picture != null) ? choice : "light";
        // The user's picture takes the glass of Snow or of Shadow, whichever its brightness reads better under.
        string paletteName = Theme switch { "dark" => "Dark", "snow" => "Snow", "shadow" => "Shadow", "custom" => picture!.Dark ? "Shadow" : "Snow", _ => "Light" };
        IsDark = paletteName is "Dark" or "Shadow";
        IconFile = paletteName switch { "Dark" => ShortcutIcons.VsCodeDarkIconFile, "Snow" => ShortcutIcons.ExeIconFile, "Shadow" => ShortcutIcons.DarkIconFile, _ => ShortcutIcons.VsCodeLightIconFile };
        var palette = new ResourceDictionary { Source = new Uri("pack://application:,,,/Weims.Manager;component/Themes/" + paletteName + ".xaml", UriKind.Absolute) };
        foreach (var key in palette.Keys) Resources.Remove(key);
        Resources.MergedDictionaries[1] = palette;
        var wallpaper = palette["WallpaperImage"] as System.Windows.Media.Imaging.BitmapSource;
        string? wallpaperKey = null;
        if (picture != null)
        {
            wallpaper = picture.Image; wallpaperKey = picture.Key;
            Resources["Wallpaper"] = new ImageBrush(picture.Image) { Stretch = Stretch.UniformToFill, AlignmentX = AlignmentX.Right, AlignmentY = AlignmentY.Top };
        }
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
        else Backdrop.Use(wallpaper, palette["Veil"] as LinearGradientBrush, wallpaperKey);
        // The windows' icon (title bar, taskbar, Alt+Tab) is the appearance's: windows take it as {DynamicResource AppIcon}.
        Resources["AppIcon"] = AppIcon(IconFile);
        foreach (Window window in Windows) ApplyTitleBar(window);
    }
    // BitmapFrame of the whole .ico, so that Windows picks the right size for each place.
    static readonly Dictionary<string, System.Windows.Media.Imaging.BitmapFrame> appIcons = new(StringComparer.Ordinal);
    static System.Windows.Media.Imaging.BitmapFrame AppIcon(string file)
    {
        if (!appIcons.TryGetValue(file, out var icon))
            appIcons[file] = icon = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/Weims.Manager;component/Assets/" + file, UriKind.Absolute));
        return icon;
    }
    /// Gives the app's shortcuts (Start menu, desktop, taskbar pins) the appearance's icon; see ShortcutIcons.
    public void SyncShortcutIcons()
    {
        if (Environment.ProcessPath is { } exe) ShortcutIcons.Sync(exe, IconFile, ShortcutIcons.Known());
    }
    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
    internal void ApplyTitleBar(Window window)
    {
        var handle = new System.Windows.Interop.WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero) return;
        int dark = IsDark && !SystemParameters.HighContrast ? 1 : 0;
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
