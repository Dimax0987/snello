using System.Windows;
using System.Windows.Controls;
using Snello.Core;
using Snello.Ui;
using Wpf.Ui.Controls;
using Button = Wpf.Ui.Controls.Button;
using TextBlock = System.Windows.Controls.TextBlock;
using TextBox = Wpf.Ui.Controls.TextBox;

namespace Snello.Pages;

/// <summary>Disinstallazione multipla con ricerca e rimozione dei residui.</summary>
public sealed class UninstallPage : Page, ILoadablePage
{
    public Task Loading { get; private set; }
    List<InstalledApp> _apps = [];
    readonly HashSet<string> _selected = [];
    readonly StackPanel _list = new();
    readonly StackPanel _leftoverPanel = new();
    readonly TextBox _search = new() { PlaceholderText = L.T("Cerca programma o editore…"), Width = 280, Icon = new SymbolIcon(SymbolRegular.Search24) };
    readonly CheckBox _store = new() { Content = L.T("Mostra app dello Store"), IsChecked = true, Margin = new Thickness(16, 0, 0, 0) };
    readonly CheckBox _quiet = new() { Content = L.T("Disinstallazione silenziosa quando possibile"), IsChecked = true, Margin = new Thickness(16, 0, 0, 0) };
    readonly TextBlock _status = new() { VerticalAlignment = VerticalAlignment.Center };
    readonly ProgressRing _busy = new() { IsIndeterminate = true, Width = 18, Height = 18, Margin = new Thickness(0, 0, 10, 0), Visibility = Visibility.Collapsed };
    readonly Button _go = new() { Content = L.T("Disinstalla selezionati"), Appearance = ControlAppearance.Primary, Icon = new SymbolIcon(SymbolRegular.Delete24), IsEnabled = false };
    readonly InfoBar _info = new() { IsClosable = true, Margin = new Thickness(0, 0, 0, 8) };

    public UninstallPage()
    {
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var top = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        top.Children.Add(_search); top.Children.Add(_store); top.Children.Add(_quiet);
        root.Children.Add(top);
        var body = new StackPanel();
        body.Children.Add(_leftoverPanel);
        body.Children.Add(_list);
        var sv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(0, 0, 14, 0), Content = body };
        Grid.SetRow(sv, 1); root.Children.Add(sv);
        var bottom = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        bottom.Children.Add(_info);
        var bar = new Border { Padding = new Thickness(16, 10, 16, 10), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1) }
            .WithRes(Border.BackgroundProperty, "CardBackgroundFillColorDefaultBrush").WithRes(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");
        var bg = new Grid();
        bg.ColumnDefinitions.Add(new ColumnDefinition());
        bg.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var l = new StackPanel { Orientation = Orientation.Horizontal };
        l.Children.Add(_busy); l.Children.Add(_status);
        Grid.SetColumn(_go, 1);
        bg.Children.Add(l); bg.Children.Add(_go);
        bar.Child = bg;
        bottom.Children.Add(bar);
        Grid.SetRow(bottom, 2); root.Children.Add(bottom);

        Content = PageShell.Build("Disinstalla",
            "Rimuovi più programmi in una volta, anche in modo silenzioso. Dopo ogni disinstallazione Snello cerca i residui (cartelle, chiavi di registro, voci di avvio) e ti propone di eliminarli: i file vanno nel Cestino e il registro viene salvato prima, quindi è tutto recuperabile.",
            root);

        _search.TextChanged += (_, _) => Render();
        _store.Checked += async (_, _) => await Reload();
        _store.Unchecked += async (_, _) => await Reload();
        _go.Click += async (_, _) => await UninstallSelected();
        Loading = Reload();
    }

    async Task Reload()
    {
        _list.Children.Clear();
        _list.Children.Add(new ProgressRing { IsIndeterminate = true, Margin = new Thickness(0, 30, 0, 0) });
        var store = _store.IsChecked == true;
        _apps = await Task.Run(() => Uninstaller.List(store));
        _selected.RemoveWhere(id => _apps.All(a => a.Id != id));
        Render();
    }

    void Render()
    {
        _list.Children.Clear();
        var q = _search.Text?.Trim() ?? "";
        var shown = _apps.Where(a => q.Length == 0 || a.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase)
                                     || (a.Publisher?.Contains(q, StringComparison.CurrentCultureIgnoreCase) ?? false))
                         .OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        foreach (var a in shown) _list.Children.Add(MakeRow(a));
        UpdateStatus();
    }

    void UpdateStatus()
    {
        var total = _apps.Where(a => _selected.Contains(a.Id)).Sum(a => Math.Max(0, a.SizeBytes));
        _status.Text = _selected.Count == 0 ? L.F("{0} programmi installati.", _apps.Count) : L.F("{0} selezionati · {1}", _selected.Count, Sys.FormatSize(total));
        _go.IsEnabled = _selected.Count > 0;
    }

    UIElement MakeRow(InstalledApp a)
    {
        var card = new Border { Padding = new Thickness(12, 8, 16, 8), CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 0, 3) }
            .WithRes(Border.BackgroundProperty, "CardBackgroundFillColorDefaultBrush").WithRes(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(100) });
        var cb = new CheckBox { IsChecked = _selected.Contains(a.Id), VerticalAlignment = VerticalAlignment.Center };
        cb.Checked += (_, _) => { _selected.Add(a.Id); UpdateStatus(); };
        cb.Unchecked += (_, _) => { _selected.Remove(a.Id); UpdateStatus(); };
        g.Children.Add(cb);
        var sp = new StackPanel();
        var h = new StackPanel { Orientation = Orientation.Horizontal };
        h.Children.Add(new TextBlock { Text = a.Name, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 8, 0) }.WithRes(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush"));
        if (a.IsStoreApp) h.Children.Add(new Border { Style = (Style)Application.Current.FindResource("Pill"), Background = Brushes2.BlueBg, Child = new TextBlock { Text = "Store", FontSize = 11, Foreground = Brushes2.Blue } });
        if (a.IsMsi) h.Children.Add(new Border { Style = (Style)Application.Current.FindResource("Pill"), Background = Brushes2.GrayBg, Child = new TextBlock { Text = "MSI", FontSize = 11, Foreground = Brushes2.Gray } });
        sp.Children.Add(h);
        sp.Children.Add(new TextBlock { Text = string.Join(" · ", new[] { a.Publisher, a.Version is null ? null : L.T("versione ") + a.Version }.Where(x => !string.IsNullOrWhiteSpace(x))), Style = (Style)Application.Current.FindResource("Desc") });
        Grid.SetColumn(sp, 1); g.Children.Add(sp);
        var size = new TextBlock { Text = a.SizeBytes > 0 ? a.SizeText : "", HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Foreground = Brushes2.Gray };
        Grid.SetColumn(size, 2); g.Children.Add(size);
        var date = new TextBlock { Text = a.InstallDate?.ToString("dd/MM/yyyy") ?? "", HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Foreground = Brushes2.Gray };
        Grid.SetColumn(date, 3); g.Children.Add(date);
        card.Child = g;
        return card;
    }

    async Task UninstallSelected()
    {
        var targets = _apps.Where(a => _selected.Contains(a.Id)).ToList();
        var mb = new Wpf.Ui.Controls.MessageBox
        {
            Title = L.T("Disinstalla"),
            Content = L.F("Disinstallo {0} programmi?", targets.Count) + "\n\n" + string.Join("\n", targets.Take(15).Select(t => "• " + t.Name)) + (targets.Count > 15 ? "\n…" : ""),
            PrimaryButtonText = L.T("Disinstalla"), CloseButtonText = L.T("Annulla"),
        };
        if (await mb.ShowDialogAsync() != Wpf.Ui.Controls.MessageBoxResult.Primary) return;

        _busy.Visibility = Visibility.Visible;
        _go.IsEnabled = false;
        _list.IsEnabled = false;
        var quiet = _quiet.IsChecked == true;
        var allLeftovers = new List<(InstalledApp app, List<Leftover> items)>();
        var errors = new List<string>();
        int i = 0;
        foreach (var a in targets)
        {
            _status.Text = L.F("Disinstallo ({0}/{1}): {2}… (se si apre una finestra del programma, completala)", ++i, targets.Count, a.Name);
            var r = await Task.Run(() => Uninstaller.Uninstall(a, quiet));
            if (!r.Success) { errors.Add($"{a.Name}: {L.T(r.Message) ?? L.T("codice ") + r.ExitCode}"); continue; }
            _status.Text = L.F("Cerco i residui di {0}…", a.Name);
            var lo = await Task.Run(() => Uninstaller.ScanLeftovers(a));
            if (lo.Count > 0) allLeftovers.Add((a, lo));
            _selected.Remove(a.Id);
        }
        _busy.Visibility = Visibility.Collapsed;
        _list.IsEnabled = true;
        _info.Severity = errors.Count == 0 ? InfoBarSeverity.Success : InfoBarSeverity.Warning;
        _info.Title = L.T(errors.Count == 0 ? "Disinstallazione completata" : "Alcuni programmi non sono stati disinstallati");
        _info.Message = L.F("{0} di {1} disinstallati.", targets.Count - errors.Count, targets.Count) + (errors.Count > 0 ? "\n" + string.Join("\n", errors) : "")
                        + (allLeftovers.Count > 0 ? "\n" + L.T("Controlla i residui trovati qui sopra.") : "");
        _info.IsOpen = true;
        ShowLeftovers(allLeftovers);
        await Reload();
    }

    void ShowLeftovers(List<(InstalledApp app, List<Leftover> items)> found)
    {
        _leftoverPanel.Children.Clear();
        if (found.Count == 0) return;
        var card = new Border { Padding = new Thickness(16, 12, 16, 12), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(2), BorderBrush = Brushes2.Yellow, Margin = new Thickness(0, 0, 0, 12) }
            .WithRes(Border.BackgroundProperty, "CardBackgroundFillColorDefaultBrush");
        var sp = new StackPanel();
        sp.Children.Add(new TextBlock { Text = L.T("Residui trovati"), FontSize = 16, FontWeight = FontWeights.SemiBold }.WithRes(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush"));
        sp.Children.Add(new TextBlock { Style = (Style)Application.Current.FindResource("Desc"), Text = L.T("Sono preselezionati solo quelli sicuramente del programma rimosso. Le cartelle vanno nel Cestino, le voci di registro vengono salvate in un file .reg prima di essere cancellate.") });
        var boxes = new List<(CheckBox cb, Leftover lo)>();
        foreach (var (app, items) in found)
        {
            sp.Children.Add(new TextBlock { Text = app.Name, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 4) }.WithRes(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush"));
            foreach (var lo in items)
            {
                var kind = L.T(lo.Kind switch
                {
                    LeftoverKind.Folder => "Cartella", LeftoverKind.File => "File", LeftoverKind.RegistryKey => "Chiave registro",
                    LeftoverKind.RegistryValue => "Valore registro", LeftoverKind.StartupEntry => "Avvio", LeftoverKind.ScheduledTask => "Attività", _ => "Servizio",
                });
                var cb = new CheckBox
                {
                    IsChecked = lo.Selected,
                    Content = new TextBlock { TextWrapping = TextWrapping.Wrap, Text = $"{kind}: {lo.DisplayPath}  ({lo.SizeText}) — {L.T(lo.Reason)} · " + L.F("affidabilità {0}%", lo.Confidence) },
                };
                boxes.Add((cb, lo));
                sp.Children.Add(cb);
            }
        }
        var del = new Button { Content = L.T("Elimina residui selezionati"), Appearance = ControlAppearance.Primary, Icon = new SymbolIcon(SymbolRegular.Delete24), Margin = new Thickness(0, 10, 8, 0) };
        var skip = new Button { Content = L.T("Lascia stare"), Margin = new Thickness(0, 10, 0, 0) };
        skip.Click += (_, _) => _leftoverPanel.Children.Clear();
        del.Click += async (_, _) =>
        {
            var chosen = boxes.Where(b => b.cb.IsChecked == true).Select(b => b.lo).ToList();
            foreach (var b in boxes) b.lo.Selected = b.cb.IsChecked == true;
            del.IsEnabled = false;
            await Task.Run(() => Uninstaller.DeleteLeftovers(chosen));
            var failed = chosen.Where(c => !c.Deleted).ToList();
            _info.Severity = failed.Count == 0 ? InfoBarSeverity.Success : InfoBarSeverity.Warning;
            _info.Title = L.T("Residui");
            _info.Message = L.F("{0} residui eliminati.", chosen.Count - failed.Count) + (failed.Count > 0 ? "\n" + string.Join("\n", failed.Select(f => f.DisplayPath + ": " + L.T(f.Error))) : "");
            _info.IsOpen = true;
            _leftoverPanel.Children.Clear();
        };
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(del); row.Children.Add(skip);
        sp.Children.Add(row);
        card.Child = sp;
        _leftoverPanel.Children.Add(card);
    }
}
