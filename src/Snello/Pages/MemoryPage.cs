using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Snello.Core;
using Snello.Ui;
using Wpf.Ui.Controls;
using Button = Wpf.Ui.Controls.Button;
using TextBlock = System.Windows.Controls.TextBlock;

namespace Snello.Pages;

/// <summary>Stato della RAM in tempo reale, svuotamento manuale e automatico della cache.</summary>
public sealed class MemoryPage : Page
{
    readonly StackPanel _body = new();
    readonly Grid _bar = new() { Height = 26, Margin = new Thickness(0, 6, 0, 8) };
    readonly WrapPanel _legend = new();
    readonly InfoBar _info = new() { IsClosable = true, Margin = new Thickness(0, 8, 0, 0) };
    readonly StackPanel _history = new();
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };
    MemorySettings _s = MemorySettings.Load();

    static readonly (string name, Brush color, string desc)[] Parts =
    [
        ("In uso", B(0x35, 0x8F, 0xE0), "programmi e Windows"),
        ("Compressa", B(0x8E, 0x6C, 0xD8), "RAM risparmiata comprimendo le pagine poco usate"),
        ("Modificata", B(0xE0, 0xA0, 0x10), "dati in attesa di essere scritti su disco"),
        ("In cache", B(0x2E, 0xA0, 0x43), "file pronti, si liberano da soli quando serve"),
        ("Libera", B(0x70, 0x70, 0x70), "vuota"),
    ];
    static Brush B(byte r, byte g, byte b) { var x = new SolidColorBrush(Color.FromRgb(r, g, b)); x.Freeze(); return x; }

    public MemoryPage()
    {
        Content = PageShell.Build("Memoria",
            "Come è usata la RAM in questo momento, e svuotamento della RAM in cache: a mano oppure in automatico quando supera i limiti che scegli.",
            new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(0, 0, 14, 0), Content = _body });

        // ── stato ──
        _body.Children.Add(Section("Stato della RAM"));
        var card = Card();
        var sp = new StackPanel();
        sp.Children.Add(_bar);
        sp.Children.Add(_legend);
        card.Child = sp;
        _body.Children.Add(card);

        // ── manuale ──
        _body.Children.Add(Section("Svuota adesso"));
        _body.Children.Add(ActionRow("Svuota cache (delicato)",
            "Toglie solo la cache a bassa priorità: file vecchi o letti una volta sola. Libera molta RAM senza rallentare i programmi che stai usando.",
            "Svuota", () => MemoryCache.Purge(PurgeMode.Delicate), "Cache a bassa priorità svuotata"));
        _body.Children.Add(ActionRow("Svuota cache (completo)",
            "Toglie tutta la cache. I programmi aperti potrebbero essere un attimo più lenti mentre Windows rilegge i loro file dal disco.",
            "Svuota tutto", () => MemoryCache.Purge(PurgeMode.Full), "Cache svuotata"));
        _body.Children.Add(ActionRow("Scrivi su disco i dati in attesa",
            "Salva subito sul disco la memoria \"modificata\" (dati che Windows avrebbe scritto più tardi), così quella RAM diventa riutilizzabile.",
            "Scrivi", MemoryCache.FlushModified, "Dati scritti su disco"));

        // ── automatico ──
        _body.Children.Add(Section("Svuotamento automatico"));
        _body.Children.Add(AutoCard());
        _body.Children.Add(_info);

        _body.Children.Add(Section("Ultimi svuotamenti"));
        _body.Children.Add(_history);

        _timer.Tick += (_, _) => Refresh();
        Loaded += (_, _) => { Refresh(); RefreshHistory(); _timer.Start(); };
        Unloaded += (_, _) => _timer.Stop();
        if (!Sys.IsAdmin) Show(InfoBarSeverity.Warning, "Serve l'amministratore", "Per svuotare la memoria avvia Snello come amministratore.");
    }

    static Border Card() => new Border { Padding = new Thickness(16, 12, 16, 12), CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 0, 4) }
        .WithRes(Border.BackgroundProperty, "CardBackgroundFillColorDefaultBrush").WithRes(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");
    static TextBlock Section(string t) => new() { Text = L.T(t), Style = (Style)Application.Current.FindResource("Section") };
    static TextBlock Desc(string t) => new() { Text = L.T(t), Style = (Style)Application.Current.FindResource("Desc") };

    void Refresh()
    {
        MemoryCache.Stats s;
        try { s = MemoryCache.Read(); } catch { return; }
        long[] v = [s.InUse - s.Compressed, s.Compressed, s.Modified, s.Standby, s.Free];
        _bar.ColumnDefinitions.Clear(); _bar.Children.Clear();
        double tot = Math.Max(1, v.Sum());
        for (int i = 0; i < v.Length; i++)
        {
            _bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0, v[i]) / tot, GridUnitType.Star) });
            var r = new Border { Background = Parts[i].color, ToolTip = $"{L.T(Parts[i].name)}: {Sys.FormatSize(v[i])}" };
            Grid.SetColumn(r, i); _bar.Children.Add(r);
        }
        _legend.Children.Clear();
        for (int i = 0; i < v.Length; i++)
        {
            var p = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 18, 4), ToolTip = L.T(Parts[i].desc) };
            p.Children.Add(new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(2), Background = Parts[i].color, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center });
            p.Children.Add(new TextBlock { Text = $"{L.T(Parts[i].name)} {Sys.FormatSize(Math.Max(0, v[i]))}" }.WithRes(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush"));
            _legend.Children.Add(p);
        }
        _legend.Children.Add(new TextBlock { Text = L.F("Totale {0} · disponibile {1:0}% · cache a bassa priorità {2}", Sys.FormatSize(s.Total), s.FreePercent, Sys.FormatSize(s.StandbyLow)), Foreground = Brushes2.Gray });
    }

    UIElement ActionRow(string title, string desc, string btn, Func<long> act, string done)
    {
        var c = Card();
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var sp = new StackPanel { Margin = new Thickness(0, 0, 16, 0) };
        sp.Children.Add(new TextBlock { Text = L.T(title), FontWeight = FontWeights.SemiBold, FontSize = 14 }.WithRes(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush"));
        sp.Children.Add(Desc(desc));
        g.Children.Add(sp);
        var b = new Button { Content = L.T(btn), Icon = new SymbolIcon(SymbolRegular.Broom24), VerticalAlignment = VerticalAlignment.Center, IsEnabled = Sys.IsAdmin };
        b.Click += async (_, _) =>
        {
            b.IsEnabled = false;
            try { var f = await Task.Run(act); Show(InfoBarSeverity.Success, done, L.F("Liberati {0}.", Sys.FormatSize(f))); }
            catch (Exception ex) { Show(InfoBarSeverity.Error, "Non riuscito", ex.Message); }
            Refresh(); RefreshHistory(); b.IsEnabled = true;
        };
        Grid.SetColumn(b, 1); g.Children.Add(b);
        c.Child = g;
        return c;
    }

    UIElement AutoCard()
    {
        var c = Card();
        var sp = new StackPanel();
        var en = new ToggleSwitch { Content = L.T("Svuotamento automatico"), IsChecked = _s.Enabled };
        sp.Children.Add(en);
        sp.Children.Add(Desc("Un'attività di Windows controlla la RAM a intervalli regolari e svuota la cache solo quando una delle condizioni è vera. Non resta in background: ogni controllo dura meno di un secondo."));

        StackPanel Line(params UIElement[] els)
        {
            var l = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
            foreach (var e in els) { if (e is FrameworkElement fe) fe.VerticalAlignment = VerticalAlignment.Center; l.Children.Add(e); }
            return l;
        }
        TextBlock T(string t) => new TextBlock { Text = L.T(t), Margin = new Thickness(0, 0, 8, 0) }.WithRes(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");

        var interval = new ComboBox { Width = 130 };
        foreach (var m in new[] { 5, 10, 15, 30, 60, 120 }) interval.Items.Add(new ComboBoxItem { Content = m < 60 ? L.F("{0} minuti", m) : m == 60 ? L.T("1 ora") : L.F("{0} ore", m / 60), Tag = m, IsSelected = m == _s.IntervalMinutes });
        if (interval.SelectedItem is null) interval.SelectedIndex = 1;
        var useCache = new CheckBox { Content = L.T("se la RAM in cache supera"), IsChecked = _s.UseCacheLimit };
        var cacheGb = new NumberBox { Width = 120, Minimum = 0.25, Maximum = 256, SmallChange = 0.25, LargeChange = 1, MaxDecimalPlaces = 2, Value = _s.CacheLimitGb, ClearButtonEnabled = false };
        var useFree = new CheckBox { Content = L.T("se la RAM disponibile scende sotto il"), IsChecked = _s.UseFreeLimit };
        var freePct = new NumberBox { Width = 110, Minimum = 1, Maximum = 90, SmallChange = 1, MaxDecimalPlaces = 0, Value = _s.FreeLimitPercent, ClearButtonEnabled = false };
        var mode = new ComboBox { Width = 230 };
        mode.Items.Add(new ComboBoxItem { Content = L.T("Delicato (solo bassa priorità)"), Tag = PurgeMode.Delicate, IsSelected = _s.Mode == PurgeMode.Delicate });
        mode.Items.Add(new ComboBoxItem { Content = L.T("Completo (tutta la cache)"), Tag = PurgeMode.Full, IsSelected = _s.Mode == PurgeMode.Full });
        var idle = new CheckBox { Content = L.T("solo quando il PC è inattivo da 5 minuti (nessun rallentamento mentre lo usi)"), IsChecked = _s.OnlyWhenIdle };

        sp.Children.Add(Line(T("Controlla ogni"), interval));
        sp.Children.Add(Line(T("Svuota"), useCache, cacheGb, T("GB")));
        sp.Children.Add(Line(T("oppure"), useFree, freePct, T("%")));
        sp.Children.Add(Line(T("Modalità"), mode));
        sp.Children.Add(Line(idle));
        var save = new Button { Content = L.T("Salva"), Appearance = ControlAppearance.Primary, Icon = new SymbolIcon(SymbolRegular.Save24), Margin = new Thickness(0, 12, 0, 0), IsEnabled = Sys.IsAdmin };
        sp.Children.Add(save);
        save.Click += async (_, _) =>
        {
            _s.Enabled = en.IsChecked == true;
            _s.IntervalMinutes = (int)((ComboBoxItem)interval.SelectedItem).Tag;
            _s.UseCacheLimit = useCache.IsChecked == true; _s.CacheLimitGb = cacheGb.Value ?? 1;
            _s.UseFreeLimit = useFree.IsChecked == true; _s.FreeLimitPercent = (int)(freePct.Value ?? 15);
            _s.Mode = (PurgeMode)((ComboBoxItem)mode.SelectedItem).Tag;
            _s.OnlyWhenIdle = idle.IsChecked == true;
            if (_s.Enabled && !_s.UseCacheLimit && !_s.UseFreeLimit) { Show(InfoBarSeverity.Warning, "Manca una condizione", "Spunta almeno una delle due condizioni."); return; }
            var cli = CliPath();
            if (cli is null) { Show(InfoBarSeverity.Error, "Snello.Cli.exe non trovato", "Deve stare nella stessa cartella di Snello.exe."); return; }
            try
            {
                await Task.Run(() => _s.Save(cli));
                Show(InfoBarSeverity.Success, _s.Enabled ? "Svuotamento automatico acceso" : "Svuotamento automatico spento",
                    _s.Enabled ? L.F("Ogni {0} minuti: {1}.", _s.IntervalMinutes, _s.Describe()) : "La RAM in cache non verrà più svuotata in automatico.");
            }
            catch (Exception ex) { Show(InfoBarSeverity.Error, "Non salvato", ex.Message); }
        };
        c.Child = sp;
        return c;
    }

    static string? CliPath()
    {
        var dir = AppContext.BaseDirectory;
        foreach (var p in new[] { Path.Combine(dir, "Snello.Cli.exe"), Path.Combine(dir, "cli", "Snello.Cli.exe") })
            if (File.Exists(p)) return p;
        return null;
    }

    void RefreshHistory()
    {
        _history.Children.Clear();
        var list = MemoryCache.History.Last(15);
        if (list.Count == 0) { _history.Children.Add(Desc("Nessuno svuotamento finora.")); return; }
        foreach (var (when, mode, freed, reason) in list)
            _history.Children.Add(new TextBlock { Text = $"{when:dd/MM HH:mm}   {Sys.FormatSize(freed),10}   {L.T(mode)}   {Reason(reason)}", FontFamily = new FontFamily("Consolas"), FontSize = 12, Margin = new Thickness(2, 1, 0, 1) }
                .WithRes(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush"));
    }

    /// <summary>Motivo salvato nel registro (in italiano) mostrato nella lingua dell'interfaccia.</summary>
    static string Reason(string r)
    {
        if (!L.English) return r;
        const string auto = "automatico: ";
        if (!r.StartsWith(auto)) return L.T(r);
        return L.T(auto) + r[auto.Length..].Replace("RAM libera", L.T("RAM libera"));
    }

    void Show(InfoBarSeverity sev, string title, string msg) { _info.Severity = sev; _info.Title = L.T(title); _info.Message = L.T(msg); _info.IsOpen = true; }
}
