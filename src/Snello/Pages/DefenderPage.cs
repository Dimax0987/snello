using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Snello.Core;
using Snello.Ui;
using Wpf.Ui.Controls;
using Button = Wpf.Ui.Controls.Button;
using TextBlock = System.Windows.Controls.TextBlock;
using TextBox = Wpf.Ui.Controls.TextBox;

namespace Snello.Pages;

/// <summary>Configurazione di Microsoft Defender in stile DefenderUI.</summary>
public sealed class DefenderPage : Page, ILoadablePage
{
    public Task Loading { get; }

    readonly StackPanel _body = new();
    readonly InfoBar _info = new() { IsClosable = true, Margin = new Thickness(0, 0, 0, 8) };
    readonly TextBlock _status = new() { VerticalAlignment = VerticalAlignment.Center, Text = L.T("Caricamento…") };
    readonly ProgressRing _busy = new() { IsIndeterminate = true, Width = 18, Height = 18, Margin = new Thickness(0, 0, 10, 0), Visibility = Visibility.Collapsed };
    readonly Button _apply = new() { Content = L.T("Applica"), Appearance = ControlAppearance.Primary, Icon = new SymbolIcon(SymbolRegular.CheckmarkCircle24) };
    readonly Button _cancel = new() { Content = L.T("Annulla"), Margin = new Thickness(0, 0, 8, 0), Icon = new SymbolIcon(SymbolRegular.ArrowUndo24) };

    Dictionary<string, object?> _current = new();
    readonly Dictionary<string, object> _desired = new();
    readonly Dictionary<string, Action> _refreshers = new();
    readonly Dictionary<string, Border> _profileCards = new();
    bool _tamper;

    public DefenderPage()
    {
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(0, 0, 14, 0), Content = _body };
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.Children.Add(scroll);
        var bottom = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        bottom.Children.Add(_info);
        var bar = Card(new Thickness(16, 10, 16, 10));
        var bg = new Grid();
        bg.ColumnDefinitions.Add(new ColumnDefinition());
        bg.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var left = new StackPanel { Orientation = Orientation.Horizontal };
        left.Children.Add(_busy); left.Children.Add(_status);
        var right = new StackPanel { Orientation = Orientation.Horizontal };
        right.Children.Add(_cancel); right.Children.Add(_apply);
        Grid.SetColumn(right, 1);
        bg.Children.Add(left); bg.Children.Add(right);
        bar.Child = bg;
        bottom.Children.Add(bar);
        Grid.SetRow(bottom, 1);
        root.Children.Add(bottom);

        Content = PageShell.Build("Microsoft Defender",
            "Configura l'antivirus di Windows: profili di protezione già pronti, regole avanzate e consumo di risorse. Le impostazioni mostrano i valori attuali del PC, anche quelli cambiati con altri programmi (es. DefenderUI).",
            root);

        _apply.Click += async (_, _) => await ApplyAsync();
        _cancel.Click += (_, _) => { _desired.Clear(); RefreshAll(); };
        Loading = LoadAsync();
    }

    static Border Card(Thickness? pad = null) => new Border
    {
        Padding = pad ?? new Thickness(16, 12, 16, 12), CornerRadius = new CornerRadius(6), Margin = new Thickness(0, 0, 0, 4),
        BorderThickness = new Thickness(1),
    }.WithRes(Border.BackgroundProperty, "CardBackgroundFillColorDefaultBrush").WithRes(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");

    static TextBlock Section(string t) => new() { Text = L.T(t), Style = (Style)Application.Current.FindResource("Section") };
    static TextBlock Desc(string t) => new() { Text = L.T(t), Style = (Style)Application.Current.FindResource("Desc") };

    async Task LoadAsync()
    {
        _body.Children.Clear();
        _body.Children.Add(new ProgressRing { IsIndeterminate = true, Margin = new Thickness(0, 40, 0, 0) });
        DefenderStatus st;
        try
        {
            (st, _current) = await Task.Run(() => (Defender.GetStatus(), Defender.Read()));
        }
        catch (Exception ex)
        {
            _body.Children.Clear();
            _body.Children.Add(new InfoBar { IsOpen = true, Severity = InfoBarSeverity.Error, Title = L.T("Defender non leggibile"), Message = L.T(ex.Message) + (Sys.IsAdmin ? "" : "\n" + L.T("Avvia Snello come amministratore.")), IsClosable = false });
            _status.Text = "";
            return;
        }
        _tamper = st.TamperProtected;
        _body.Children.Clear();
        BuildStatus(st);
        BuildProfiles();
        BuildSettings();
        BuildExclusions();
        BuildActions();
        RefreshAll();
    }

    void BuildStatus(DefenderStatus st)
    {
        if (!st.Available)
        {
            _body.Children.Add(new InfoBar { IsOpen = true, Severity = InfoBarSeverity.Error, IsClosable = false, Title = L.T("Defender non disponibile"), Message = L.T(st.Error ?? "Microsoft Defender non risponde (forse c'è un altro antivirus).") });
            return;
        }
        var grid = new UniformGrid4();
        grid.Add("Protezione in tempo reale", st.RealTime ? "Attiva" : "DISATTIVATA", st.RealTime ? Brushes2.Green : Brushes2.Red);
        grid.Add("Definizioni antivirus", st.SignaturesUpdated is { } d ? $"{d:dd/MM/yyyy HH:mm}" : "?", st.SignaturesUpdated is { } d2 && (DateTime.Now - d2).TotalDays > 3 ? Brushes2.Yellow : Brushes2.Green, st.SignatureVersion);
        grid.Add("Ultima scansione rapida", st.QuickScanAgeDays is < 0 or > 10000 ? "mai" : st.QuickScanAgeDays == 0 ? "oggi" : L.F("{0} giorni fa", st.QuickScanAgeDays), Brushes2.Gray);
        grid.Add("Protezione manomissioni", st.TamperProtected ? "Attiva" : "Disattivata", st.TamperProtected ? Brushes2.Yellow : Brushes2.Gray,
            st.TamperProtected ? "Blocca le modifiche dei programmi" : "Le modifiche sono permesse");
        _body.Children.Add(grid.Panel);

        if (st.TamperProtected)
        {
            var ib = new InfoBar
            {
                IsOpen = true, IsClosable = false, Severity = InfoBarSeverity.Warning, Margin = new Thickness(0, 8, 0, 0),
                Title = L.T("Protezione dalle manomissioni attiva"),
                Message = L.T(Defender.TamperHelp),
            };
            var open = new Button { Content = L.T("Apri Sicurezza di Windows"), Margin = new Thickness(0, 6, 0, 0), Icon = new SymbolIcon(SymbolRegular.Shield24) };
            open.Click += (_, _) => Process.Start(new ProcessStartInfo("windowsdefender://threatsettings") { UseShellExecute = true });
            var reload = new Button { Content = L.T("Ho fatto, ricarica"), Margin = new Thickness(8, 6, 0, 0), Icon = new SymbolIcon(SymbolRegular.ArrowClockwise24) };
            reload.Click += async (_, _) => await LoadAsync();
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            sp.Children.Add(open); sp.Children.Add(reload);
            ib.Content = sp;
            _body.Children.Add(ib);
        }
    }

    void BuildProfiles()
    {
        _body.Children.Add(Section("Profili di protezione"));
        _body.Children.Add(Desc("Un clic imposta tutte le opzioni di protezione. Le impostazioni di consumo risorse non vengono toccate. Dopo aver scelto, premi Applica."));
        var wrap = new UniformGrid { Columns = 4, Margin = new Thickness(0, 8, 0, 0) };
        foreach (var name in Defender.ProfileNames)
        {
            var card = Card(new Thickness(14, 12, 14, 12));
            card.Margin = new Thickness(0, 0, 6, 0);
            card.Cursor = System.Windows.Input.Cursors.Hand;
            var sp = new StackPanel();
            sp.Children.Add(new TextBlock { Text = L.T(name), FontWeight = FontWeights.SemiBold, FontSize = 14 }.WithRes(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush"));
            sp.Children.Add(Desc(Defender.ProfileDescription(name)));
            card.Child = sp;
            card.MouseLeftButtonUp += (_, _) =>
            {
                foreach (var kv in Defender.Profiles[name]) _desired[kv.Key] = kv.Value;
                RefreshAll();
            };
            _profileCards[name] = card;
            wrap.Children.Add(card);
        }
        _body.Children.Add(wrap);

        var low = Card();
        low.Margin = new Thickness(0, 8, 0, 0);
        var lg = new Grid();
        lg.ColumnDefinitions.Add(new ColumnDefinition());
        lg.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var lsp = new StackPanel { Margin = new Thickness(0, 0, 16, 0) };
        lsp.Children.Add(new TextBlock { Text = L.T("Consumo minimo di risorse"), FontWeight = FontWeights.SemiBold, FontSize = 14 }.WithRes(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush"));
        lsp.Children.Add(Desc("Scansioni a bassa priorità e al 10% di CPU, solo a PC inattivo, una scansione rapida a settimana e nessuna scansione completa recuperata mentre lavori. La protezione in tempo reale resta identica."));
        var lowState = new TextBlock { Margin = new Thickness(0, 4, 0, 0), FontSize = 12 };
        lsp.Children.Add(lowState);
        _refreshers["__low"] = () =>
        {
            var on = Defender.LowImpact.All(kv => Defender.Same(Effective(kv.Key), kv.Value));
            lowState.Text = L.T(on ? "✓ Attivo" : "Non attivo");
            lowState.Foreground = on ? Brushes2.Green : Brushes2.Gray;
        };
        var lb = new Button { Content = L.T("Imposta"), VerticalAlignment = VerticalAlignment.Center, Icon = new SymbolIcon(SymbolRegular.Gauge24) };
        lb.Click += (_, _) => { foreach (var kv in Defender.LowImpact) _desired[kv.Key] = kv.Value; RefreshAll(); };
        Grid.SetColumn(lb, 1);
        lg.Children.Add(lsp); lg.Children.Add(lb);
        low.Child = lg;
        _body.Children.Add(low);
    }

    object? Effective(string id) => _desired.TryGetValue(id, out var v) ? v : _current.GetValueOrDefault(id);

    void BuildSettings()
    {
        foreach (var grp in Defender.Settings.GroupBy(s => s.Group))
        {
            _body.Children.Add(Section(grp.Key));
            if (grp.First().IsAsr)
                _body.Children.Add(Desc("Regole che bloccano le tecniche usate dai malware (macro, script, furto di password). \"Blocca\" è la scelta normale; \"Avvisa\" blocca ma ti permette di sbloccare al volo."));
            foreach (var s in grp) _body.Children.Add(Row(s));
        }

        _body.Children.Add(Section("Notifiche"));
        var nc = Card();
        var ng = new Grid();
        ng.ColumnDefinitions.Add(new ColumnDefinition());
        ng.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var nsp = new StackPanel();
        nsp.Children.Add(new TextBlock { Text = L.T("Nascondi i riepiloghi \"nessuna minaccia trovata\""), FontWeight = FontWeights.SemiBold }.WithRes(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush"));
        nsp.Children.Add(Desc("Togli le notifiche informative dopo le scansioni. Gli avvisi quando viene trovata una minaccia restano sempre attivi."));
        var nt = new ToggleSwitch { VerticalAlignment = VerticalAlignment.Center, IsChecked = Defender.SummaryNotificationsOff };
        nt.Click += async (_, _) =>
        {
            var v = nt.IsChecked == true;
            try { await Task.Run(() => Defender.SummaryNotificationsOff = v); }
            catch (Exception ex) { Show(InfoBarSeverity.Error, "Notifiche", ex.Message); }
            nt.IsChecked = Defender.SummaryNotificationsOff;
        };
        Grid.SetColumn(nt, 1);
        ng.Children.Add(nsp); ng.Children.Add(nt);
        nc.Child = ng;
        _body.Children.Add(nc);
    }

    UIElement Row(DefSetting s)
    {
        var card = Card();
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var sp = new StackPanel { Margin = new Thickness(0, 0, 16, 0) };
        var head = new StackPanel { Orientation = Orientation.Horizontal };
        head.Children.Add(new TextBlock { Text = L.T(s.Title), FontWeight = FontWeights.SemiBold, FontSize = 14, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center }.WithRes(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush"));
        if (s.Risk != Risk.Safe)
        {
            var (t, fg, bgc) = Brushes2.RiskPill(s.Risk);
            head.Children.Add(new Border { Style = (Style)Application.Current.FindResource("Pill"), Background = bgc, Child = new TextBlock { Text = t, FontSize = 11, Foreground = fg } });
        }
        var changed = new Border { Style = (Style)Application.Current.FindResource("Pill"), Background = Brushes2.BlueBg, Child = new TextBlock { Text = L.T("Modificato"), FontSize = 11, Foreground = Brushes2.Blue } };
        head.Children.Add(changed);
        sp.Children.Add(head);
        sp.Children.Add(Desc(s.Description));
        if (s.Warning is not null) sp.Children.Add(new TextBlock { Text = "⚠ " + L.T(s.Warning), Style = (Style)Application.Current.FindResource("Desc"), Foreground = Brushes2.Yellow });
        g.Children.Add(sp);

        FrameworkElement ctl;
        bool updating = false;
        switch (s.Kind)
        {
            case DefKind.Toggle:
            {
                var ts = new ToggleSwitch();
                ts.Click += (_, _) => { if (!updating) Set(s.Id, ts.IsChecked == true ? s.OnValue : s.OffValue); };
                _refreshers[s.Id] = () => { updating = true; ts.IsChecked = Defender.Same(Effective(s.Id), s.OnValue); updating = false; };
                ctl = ts;
                break;
            }
            case DefKind.Choice:
            {
                var cb = new ComboBox { Width = 190, ItemsSource = s.Options, DisplayMemberPath = "Text" };
                cb.SelectionChanged += (_, _) => { if (!updating && cb.SelectedItem is DefOption o) Set(s.Id, o.Value); };
                _refreshers[s.Id] = () => { updating = true; cb.SelectedItem = s.Options.FirstOrDefault(o => Defender.Same(o.Value, Effective(s.Id))); updating = false; };
                ctl = cb;
                break;
            }
            default:
            {
                var nb = new NumberBox { Width = 150, Minimum = s.Min, Maximum = s.Max, SmallChange = 1, MaxDecimalPlaces = 0, ClearButtonEnabled = false };
                nb.ValueChanged += (_, _) => { if (!updating && nb.Value is double d) Set(s.Id, (int)Math.Round(d)); };
                _refreshers[s.Id] = () => { updating = true; nb.Value = Effective(s.Id) is int i ? i : null; updating = false; };
                var w = new StackPanel { Orientation = Orientation.Horizontal };
                w.Children.Add(nb);
                w.Children.Add(new TextBlock { Text = L.T(s.Unit) ?? "", Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
                ctl = w;
                break;
            }
        }
        ctl.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(ctl, 1);
        g.Children.Add(ctl);
        var prev = _refreshers[s.Id];
        _refreshers[s.Id] = () => { prev(); changed.Visibility = _desired.ContainsKey(s.Id) ? Visibility.Visible : Visibility.Collapsed; };
        card.Child = g;
        return card;
    }

    void Set(string id, object value)
    {
        if (Defender.Same(_current.GetValueOrDefault(id), value)) _desired.Remove(id); else _desired[id] = value;
        RefreshAll();
    }

    void RefreshAll()
    {
        // tolgo dai "desiderati" i valori uguali a quelli attuali
        foreach (var k in _desired.Keys.ToList())
            if (Defender.Same(_current.GetValueOrDefault(k), _desired[k])) _desired.Remove(k);
        foreach (var r in _refreshers.Values) r();
        var eff = Defender.Settings.ToDictionary(s => s.Id, s => Effective(s.Id));
        var match = Defender.MatchProfile(eff);
        foreach (var (name, card) in _profileCards)
        {
            card.BorderThickness = new Thickness(name == match ? 2 : 1);
            if (name == match) card.BorderBrush = Brushes2.Blue; else card.SetResourceReference(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");
        }
        var n = _desired.Count;
        _status.Text = (n == 0 ? L.T("Nessuna modifica in sospeso.") : L.F("{0} impostazioni da applicare.", n))
                       + "  " + L.F("Profilo attuale: {0}.", L.T(Defender.MatchProfile(_current) ?? "personalizzato"));
        _apply.IsEnabled = _cancel.IsEnabled = n > 0;
    }

    async Task ApplyAsync()
    {
        _busy.Visibility = Visibility.Visible;
        _apply.IsEnabled = _cancel.IsEnabled = false;
        _status.Text = L.T("Applico le impostazioni di Defender…");
        var values = new Dictionary<string, object>(_desired);
        try
        {
            var rejected = await Task.Run(() => Defender.Apply(values));
            _current = await Task.Run(Defender.Read);
            _desired.Clear();
            if (rejected.Count == 0)
                Show(InfoBarSeverity.Success, "Fatto", L.F("{0} impostazioni applicate e verificate.", values.Count));
            else
                Show(InfoBarSeverity.Warning, "Alcune impostazioni sono state rifiutate da Windows",
                    string.Join(", ", rejected.Select(id => L.T(Defender.Get(id)?.Title) ?? id)) + "\n\n" + L.T(_tamper ? Defender.TamperHelp : "Potrebbero essere gestite da un criterio di gruppo."));
        }
        catch (Exception ex) { Show(InfoBarSeverity.Error, "Errore", ex.Message); }
        _busy.Visibility = Visibility.Collapsed;
        RefreshAll();
    }

    void Show(InfoBarSeverity sev, string title, string msg)
    {
        _info.Severity = sev; _info.Title = L.T(title); _info.Message = L.T(msg); _info.IsOpen = true;
    }

    // ───────── Esclusioni ─────────

    readonly StackPanel _exList = new();

    void BuildExclusions()
    {
        _body.Children.Add(Section("Esclusioni"));
        _body.Children.Add(Desc("Cartelle, programmi o estensioni che Defender non controlla. Escludere cartelle con migliaia di piccoli file (cache di sviluppo, giochi) è il modo più efficace per non rallentare il PC. Non escludere mai Download o Desktop."));
        _body.Children.Add(_exList);

        var add = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        var folder = new Button { Content = L.T("Escludi cartella…"), Icon = new SymbolIcon(SymbolRegular.FolderOpen24), Margin = new Thickness(0, 0, 8, 0) };
        folder.Click += async (_, _) =>
        {
            var dlg = new Microsoft.Win32.OpenFolderDialog { Title = L.T("Cartella da escludere da Defender") };
            if (dlg.ShowDialog() == true) await ExAdd(Defender.ExclusionType.Path, dlg.FolderName);
        };
        var proc = new TextBox { Width = 220, PlaceholderText = L.T("programma.exe o .estensione"), Margin = new Thickness(0, 0, 8, 0) };
        var addp = new Button { Content = L.T("Aggiungi"), Icon = new SymbolIcon(SymbolRegular.Add24) };
        addp.Click += async (_, _) =>
        {
            var v = proc.Text.Trim();
            if (v.Length == 0) return;
            await ExAdd(v.StartsWith('.') ? Defender.ExclusionType.Extension : Defender.ExclusionType.Process, v);
            proc.Text = "";
        };
        add.Children.Add(folder); add.Children.Add(proc); add.Children.Add(addp);
        _body.Children.Add(add);
        _ = RefreshExclusions();
    }

    async Task RefreshExclusions()
    {
        var (list, sugg) = await Task.Run(() => (Defender.GetExclusions(), Defender.SuggestedExclusions()));
        _exList.Children.Clear();
        if (list.Count == 0) _exList.Children.Add(Desc(Sys.IsAdmin ? "Nessuna esclusione." : "Le esclusioni si possono leggere solo come amministratore."));
        foreach (var (type, value) in list)
            _exList.Children.Add(ExRow(type switch { Defender.ExclusionType.Path => "Cartella", Defender.ExclusionType.Process => "Programma", _ => "Estensione" },
                value, "Rimuovi", SymbolRegular.Delete24, () => ExRemove(type, value)));
        foreach (var (path, why) in sugg.Where(s => !list.Any(l => string.Equals(l.value.TrimEnd('\\'), s.path.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))))
            _exList.Children.Add(ExRow("Consigliata", path + "  —  " + L.T(why), "Escludi", SymbolRegular.Add24, () => ExAdd(Defender.ExclusionType.Path, path)));
    }

    UIElement ExRow(string kind, string value, string btn, SymbolRegular icon, Func<Task> act)
    {
        var c = Card(new Thickness(12, 6, 12, 6));
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.Children.Add(new TextBlock { Text = L.T(kind), VerticalAlignment = VerticalAlignment.Center, Foreground = Brushes2.Gray });
        var v = new TextBlock { Text = value, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        Grid.SetColumn(v, 1); g.Children.Add(v);
        var b = new Button { Content = L.T(btn), Icon = new SymbolIcon(icon) };
        b.Click += async (_, _) => await act();
        Grid.SetColumn(b, 2); g.Children.Add(b);
        c.Child = g;
        return c;
    }

    async Task ExAdd(Defender.ExclusionType t, string v)
    {
        try { await Task.Run(() => Defender.AddExclusion(t, v)); Show(InfoBarSeverity.Success, "Esclusione aggiunta", v); }
        catch (Exception ex) { Show(InfoBarSeverity.Error, "Esclusione non aggiunta", ex.Message); }
        await RefreshExclusions();
    }

    async Task ExRemove(Defender.ExclusionType t, string v)
    {
        try { await Task.Run(() => Defender.RemoveExclusion(t, v)); Show(InfoBarSeverity.Success, "Esclusione rimossa", v); }
        catch (Exception ex) { Show(InfoBarSeverity.Error, "Esclusione non rimossa", ex.Message); }
        await RefreshExclusions();
    }

    // ───────── Azioni ─────────

    void BuildActions()
    {
        _body.Children.Add(Section("Azioni"));
        var sp = new WrapPanel();
        void Act(string text, SymbolRegular icon, string running, Func<CmdResult> f)
        {
            var b = new Button { Content = L.T(text), Icon = new SymbolIcon(icon), Margin = new Thickness(0, 0, 8, 8) };
            b.Click += async (_, _) =>
            {
                b.IsEnabled = false; _busy.Visibility = Visibility.Visible; _status.Text = L.T(running);
                var r = await Task.Run(f);
                _busy.Visibility = Visibility.Collapsed; b.IsEnabled = true;
                Show(r.Ok ? InfoBarSeverity.Success : InfoBarSeverity.Error, text, r.Ok ? "Completato." : (r.Err + r.Out).Trim());
                RefreshAll();
            };
            sp.Children.Add(b);
        }
        Act("Scansione rapida", SymbolRegular.Play24, "Scansione rapida in corso (qualche minuto)…", Defender.QuickScan);
        Act("Scansione completa", SymbolRegular.Storage24, "Scansione completa in corso (può durare ore)…", Defender.FullScan);
        Act("Aggiorna definizioni", SymbolRegular.ArrowDownload24, "Scarico le definizioni…", Defender.UpdateSignatures);
        var hist = new Button { Content = L.T("Cronologia minacce"), Icon = new SymbolIcon(SymbolRegular.History24), Margin = new Thickness(0, 0, 8, 8) };
        var histPanel = new StackPanel();
        hist.Click += async (_, _) =>
        {
            histPanel.Children.Clear();
            var list = await Task.Run(Defender.Threats);
            if (list.Count == 0) histPanel.Children.Add(Desc("Nessuna minaccia trovata finora."));
            foreach (var t in list)
                histPanel.Children.Add(Card(new Thickness(12, 6, 12, 6)).With(new TextBlock { TextWrapping = TextWrapping.Wrap, Text = $"{t.When:dd/MM/yyyy HH:mm}  •  {t.Name}  •  {L.T(t.Action)}\n{t.Resources}" }));
        };
        sp.Children.Add(hist);
        _body.Children.Add(sp);
        _body.Children.Add(histPanel);
    }

    /// <summary>Riquadri di stato 4 colonne.</summary>
    sealed class UniformGrid4
    {
        public UniformGrid Panel { get; } = new() { Columns = 4 };
        public void Add(string title, string value, Brush color, string? sub = null)
        {
            var c = Card();
            c.Margin = new Thickness(0, 0, 6, 0);
            var sp = new StackPanel();
            sp.Children.Add(new TextBlock { Text = L.T(title), FontSize = 12, Foreground = Brushes2.Gray });
            sp.Children.Add(new TextBlock { Text = L.T(value), FontSize = 18, FontWeight = FontWeights.SemiBold, Foreground = color, Margin = new Thickness(0, 2, 0, 0) });
            if (sub is not null) sp.Children.Add(new TextBlock { Text = L.T(sub), FontSize = 11, Foreground = Brushes2.Gray, TextTrimming = TextTrimming.CharacterEllipsis });
            c.Child = sp;
            Panel.Children.Add(c);
        }
    }
}

public static class UiExt
{
    public static T WithRes<T>(this T el, DependencyProperty dp, string key) where T : FrameworkElement
    {
        el.SetResourceReference(dp, key);
        return el;
    }

    public static Border With(this Border b, UIElement child) { b.Child = child; return b; }
}
