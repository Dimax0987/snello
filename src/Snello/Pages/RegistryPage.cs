using System.IO;
using System.Windows;
using System.Windows.Controls;
using Snello.Core;
using Snello.Ui;
using Wpf.Ui.Controls;
using Button = Wpf.Ui.Controls.Button;
using TextBlock = System.Windows.Controls.TextBlock;

namespace Snello.Pages;

/// <summary>Pulizia del registro solo su categorie sicure, con backup e ripristino.</summary>
public sealed class RegistryPage : Page, ILoadablePage
{
    public Task Loading { get; private set; }
    List<RegIssue> _issues = [];
    readonly List<(CheckBox cb, RegIssue issue)> _boxes = [];
    readonly StackPanel _list = new();
    readonly StackPanel _backups = new();
    readonly TextBlock _status = new() { VerticalAlignment = VerticalAlignment.Center };
    readonly Button _fix = new() { Content = L.T("Correggi selezionati"), Appearance = ControlAppearance.Primary, Icon = new SymbolIcon(SymbolRegular.CheckmarkCircle24), IsEnabled = false };
    readonly InfoBar _info = new() { IsClosable = true, Margin = new Thickness(0, 0, 0, 8) };

    public RegistryPage()
    {
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var body = new StackPanel();
        body.Children.Add(new InfoBar
        {
            IsOpen = true, IsClosable = false, Severity = InfoBarSeverity.Informational, Margin = new Thickness(0, 0, 0, 8),
            Title = L.T("Cosa aspettarsi"),
            Message = L.T("Sui Windows moderni pulire il registro non rende il PC più veloce: serve a togliere voci rimaste da programmi disinstallati. Snello controlla solo categorie sicure (voci che puntano a file o cartelle che non esistono più su un disco locale), ricontrolla ogni voce prima di toccarla e salva sempre un backup."),
        });
        body.Children.Add(_list);
        body.Children.Add(new TextBlock { Text = L.T("Backup (per annullare una pulizia)"), Style = (Style)Application.Current.FindResource("Section") });
        body.Children.Add(_backups);
        root.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(0, 0, 14, 0), Content = body });

        var bottom = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        bottom.Children.Add(_info);
        var bar = new Border { Padding = new Thickness(16, 10, 16, 10), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1) }
            .WithRes(Border.BackgroundProperty, "CardBackgroundFillColorDefaultBrush").WithRes(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");
        var bg = new Grid();
        bg.ColumnDefinitions.Add(new ColumnDefinition());
        bg.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bg.Children.Add(_status);
        var r = new StackPanel { Orientation = Orientation.Horizontal };
        var scan = new Button { Content = L.T("Analizza"), Icon = new SymbolIcon(SymbolRegular.Search24), Margin = new Thickness(0, 0, 8, 0) };
        scan.Click += async (_, _) => await ScanAsync();
        r.Children.Add(scan); r.Children.Add(_fix);
        Grid.SetColumn(r, 1); bg.Children.Add(r);
        bar.Child = bg;
        bottom.Children.Add(bar);
        Grid.SetRow(bottom, 1); root.Children.Add(bottom);

        Content = PageShell.Build("Registro",
            "Trova le voci di registro orfane lasciate dai programmi rimossi: programmi nell'elenco di disinstallazione che non esistono più, avvii automatici verso file mancanti, cronologie di compatibilità e simili.",
            root);
        _fix.Click += async (_, _) => await FixAsync();
        Loading = ScanAsync();
    }

    async Task ScanAsync()
    {
        _list.Children.Clear();
        _list.Children.Add(new ProgressRing { IsIndeterminate = true, Margin = new Thickness(0, 20, 0, 0) });
        _status.Text = L.T("Analizzo il registro…");
        _issues = await Task.Run(RegistryCleaner.Scan);
        _list.Children.Clear();
        _boxes.Clear();
        foreach (var grp in _issues.GroupBy(i => i.Category))
        {
            var exp = new CardExpander { Margin = new Thickness(0, 0, 0, 4) };
            var head = new Grid();
            head.ColumnDefinitions.Add(new ColumnDefinition());
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var all = new CheckBox { IsChecked = grp.All(i => i.Selected), Content = new TextBlock { Text = $"{L.T(grp.Key)} ({grp.Count()})", FontWeight = FontWeights.SemiBold } };
            head.Children.Add(all);
            exp.Header = head;
            var sp = new StackPanel();
            var mine = new List<CheckBox>();
            foreach (var issue in grp)
            {
                var cb = new CheckBox
                {
                    IsChecked = issue.Selected, Margin = new Thickness(0, 2, 0, 2),
                    Content = new StackPanel
                    {
                        Children =
                        {
                            new TextBlock { Text = issue.Description, TextWrapping = TextWrapping.Wrap },
                            new TextBlock { Text = issue.KeyPath + (issue.ValueName is null ? "" : " → " + issue.ValueName), FontSize = 11, Foreground = Brushes2.Gray, TextTrimming = TextTrimming.CharacterEllipsis },
                        },
                    },
                };
                cb.Checked += (_, _) => Count(); cb.Unchecked += (_, _) => Count();
                _boxes.Add((cb, issue));
                mine.Add(cb);
                sp.Children.Add(cb);
            }
            all.Click += (_, _) => { foreach (var c in mine) c.IsChecked = all.IsChecked == true; };
            exp.Content = sp;
            _list.Children.Add(exp);
        }
        if (_issues.Count == 0) _list.Children.Add(new TextBlock { Text = L.T("Nessun problema trovato."), Style = (Style)Application.Current.FindResource("Desc") });
        Count();
        RefreshBackups();
    }

    void Count()
    {
        var n = _boxes.Count(b => b.cb.IsChecked == true);
        _status.Text = L.F("{0} voci trovate · {1} selezionate.", _issues.Count, n);
        _fix.IsEnabled = n > 0;
    }

    async Task FixAsync()
    {
        foreach (var (cb, issue) in _boxes) issue.Selected = cb.IsChecked == true;
        var sel = _issues.Where(i => i.Selected).ToList();
        _fix.IsEnabled = false;
        _status.Text = L.T("Salvo il backup e correggo…");
        string backup;
        try { backup = await Task.Run(() => RegistryCleaner.Fix(sel)); }
        catch (Exception ex) { _info.Severity = InfoBarSeverity.Error; _info.Title = L.T("Errore"); _info.Message = L.T(ex.Message); _info.IsOpen = true; return; }
        var fixedN = sel.Count(i => i.Fixed);
        var errs = sel.Where(i => i.Error is not null).ToList();
        _info.Severity = errs.Count == 0 ? InfoBarSeverity.Success : InfoBarSeverity.Warning;
        _info.Title = L.T("Registro corretto");
        _info.Message = L.F("{0} voci rimosse.", fixedN) + (backup.Length > 0 ? $" Backup: {Path.GetFileName(backup)}" : "")
                        + (errs.Count > 0 ? "\n" + string.Join("\n", errs.Take(10).Select(e => e.Description + ": " + L.T(e.Error))) : "");
        _info.IsOpen = true;
        await ScanAsync();
    }

    void RefreshBackups()
    {
        _backups.Children.Clear();
        var list = RegistryCleaner.ListBackups();
        if (list.Count == 0) { _backups.Children.Add(new TextBlock { Text = L.T("Nessun backup."), Style = (Style)Application.Current.FindResource("Desc") }); return; }
        foreach (var f in list.Take(20))
        {
            var row = new Border { Padding = new Thickness(12, 6, 12, 6), CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 0, 3) }
                .WithRes(Border.BackgroundProperty, "CardBackgroundFillColorDefaultBrush").WithRes(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.Children.Add(new TextBlock { Text = $"{Path.GetFileName(f)}  ·  {File.GetLastWriteTime(f):dd/MM/yyyy HH:mm}", VerticalAlignment = VerticalAlignment.Center });
            var b = new Button { Content = L.T("Ripristina"), Icon = new SymbolIcon(SymbolRegular.ArrowUndo24) };
            b.Click += async (_, _) =>
            {
                try { await Task.Run(() => RegistryCleaner.Restore(f)); _info.Severity = InfoBarSeverity.Success; _info.Title = L.T("Ripristinato"); _info.Message = Path.GetFileName(f); }
                catch (Exception ex) { _info.Severity = InfoBarSeverity.Error; _info.Title = L.T("Errore"); _info.Message = L.T(ex.Message); }
                _info.IsOpen = true;
                await ScanAsync();
            };
            Grid.SetColumn(b, 1); g.Children.Add(b);
            row.Child = g;
            _backups.Children.Add(row);
        }
    }
}
