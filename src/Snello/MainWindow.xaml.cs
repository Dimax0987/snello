using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Snello.Core;
using Snello.Pages;
using Snello.Ui;
using Wpf.Ui.Abstractions;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace Snello;

public partial class MainWindow : FluentWindow
{
    public static MainWindow? Instance { get; private set; }
    readonly PageCache _pages = new();

    public MainWindow()
    {
        Instance = this;
        InitializeComponent();
        Nav.SetPageProviderService(_pages);
        // Le pagine hanno già il loro scorrimento: lo ScrollViewer automatico di NavigationView
        // darebbe altezza infinita alle pagine e "ruberebbe" la rotellina del mouse.
        Nav.Navigated += (_, _) => DisableOuterScroll();
        Loaded += OnLoaded;
    }

    async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (AppSettings.Current.Theme == "system") SystemThemeWatcher.Watch(this);
        Nav.Navigate(typeof(OverviewPage));
        if (App.ShotDir is not null) await TakeShots(App.ShotDir);
    }

    public void NavigateTo(Type page) => Nav.Navigate(page);

    static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        var n = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < n; i++)
        {
            var c = VisualTreeHelper.GetChild(root, i);
            if (c is T t) yield return t;
            foreach (var d in Descendants<T>(c)) yield return d;
        }
    }

    void DisableOuterScroll()
    {
        void Off()
        {
            foreach (var p in Descendants<NavigationViewContentPresenter>(Nav))
                p.SetCurrentValue(NavigationViewContentPresenter.IsDynamicScrollViewerEnabledProperty, false);
        }
        Off();
        Dispatcher.BeginInvoke(Off, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>Modalità test: naviga su ogni pagina, aspetta che carichi e salva un PNG.</summary>
    async Task TakeShots(string dir)
    {
        Directory.CreateDirectory(dir);
        Type[] pages = [typeof(OverviewPage), typeof(DefenderPage), typeof(UpdatePage), typeof(CleanerPage), typeof(MemoryPage), typeof(DebloatPage),
            typeof(ServicesPage), typeof(PrivacyPage), typeof(StartupPage), typeof(UninstallPage), typeof(ReinstallPage), typeof(RegistryPage), typeof(SettingsPage)];
        var report = new List<string>();
        foreach (var t in pages)
        {
            try
            {
                Nav.Navigate(t);
                var page = _pages.GetPage(t);
                if (page is ILoadablePage lp) await Task.WhenAny(lp.Loading, Task.Delay(120_000));
                await Task.Delay(800);
                Save(Path.Combine(dir, t.Name + ".png"));
                // anche la fine della pagina, se scorre
                if (page is DependencyObject po && Descendants<System.Windows.Controls.ScrollViewer>(po).FirstOrDefault(s => s.ScrollableHeight > 0) is { } sv)
                {
                    sv.ScrollToEnd();
                    await Task.Delay(400);
                    Save(Path.Combine(dir, t.Name + "-end.png"));
                }
                report.Add($"{t.Name}: ok" + (page is ILoadablePage l2 && l2.Loading.IsFaulted ? " (caricamento fallito: " + l2.Loading.Exception?.InnerException?.Message + ")" : ""));
            }
            catch (Exception ex) { report.Add($"{t.Name}: ERRORE {ex}"); }
        }
        File.WriteAllLines(Path.Combine(dir, "report.txt"), report);
        // testi arrivati a L.T senza traduzione (solo in inglese)
        if (L.English) File.WriteAllLines(Path.Combine(dir, "i18n-missing.txt"), L.Missing.Keys.OrderBy(k => k));
        Application.Current.Shutdown();
    }

    void Save(string file)
    {
        UpdateLayout();
        var dpi = VisualTreeHelper.GetDpi(this);
        var w = (int)(ActualWidth * dpi.DpiScaleX); var h = (int)(ActualHeight * dpi.DpiScaleY);
        var rtb = new RenderTargetBitmap(w, h, dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        // Mica non viene catturata: disegno uno sfondo pieno sotto la finestra
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRectangle(ApplicationThemeManager.GetAppTheme() == ApplicationTheme.Light ? Brushes.WhiteSmoke : new SolidColorBrush(Color.FromRgb(32, 32, 32)), null, new Rect(0, 0, ActualWidth, ActualHeight));
            dc.DrawRectangle(new VisualBrush(this), null, new Rect(0, 0, ActualWidth, ActualHeight));
        }
        rtb.Render(dv);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(rtb));
        using var fs = File.Create(file);
        enc.Save(fs);
    }

    /// <summary>Tiene in memoria le pagine già aperte, così non rifanno la scansione a ogni clic.</summary>
    sealed class PageCache : INavigationViewPageProvider
    {
        readonly Dictionary<Type, object> _cache = new();
        public object? GetPage(Type pageType)
        {
            if (!_cache.TryGetValue(pageType, out var p)) _cache[pageType] = p = Activator.CreateInstance(pageType)!;
            return p;
        }
    }
}
