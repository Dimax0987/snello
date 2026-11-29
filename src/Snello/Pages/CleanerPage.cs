using System.Windows;
using System.Windows.Controls;
using Snello.Core;
using Snello.Ui;
using Wpf.Ui.Controls;
using Button = Wpf.Ui.Controls.Button;
using TextBlock = System.Windows.Controls.TextBlock;

namespace Snello.Pages;

/// <summary>Pulizia in stile BleachBit + pulizia profonda di sistema.</summary>
public sealed class CleanerPage : Page, ILoadablePage
{
    public Task Loading { get; }

    sealed class Row
    {
        public required CleanItem Item;
        public required CheckBox Check;
        public required TextBlock Size;
        public required TextBlock Note;
        public CleanScan? Scan;
    }

    readonly List<Row> _rows = [];
    readonly StackPanel _list = new();
    readonly TextBlock _status = new() { VerticalAlignment = VerticalAlignment.Center, Text = L.T("Premi Analizza per vedere quanto spazio puoi liberare.") };
    readonly ProgressRing _busy = new() { IsIndeterminate = true, Width = 18, Height = 18, Margin = new Thickness(0, 0, 10, 0), Visibility = Visibility.Collapsed };
    readonly Button _scan = new() { Content = L.T("Analizza"), Icon = new SymbolIcon(SymbolRegular.Search24), Margin = new Thickness(0, 0, 8, 0) };
    readonly Button _clean = new() { Content = L.T("Pulisci selezionati"), Appearance = ControlAppearance.Primary, Icon = new SymbolIcon(SymbolRegular.Broom24), IsEnabled = false };
    readonly Button _stop = new() { Content = L.T("Interrompi"), Margin = new Thickness(0, 0, 8, 0), Visibility = Visibility.Collapsed, Icon = new SymbolIcon(SymbolRegular.DismissCircle24) };
    readonly InfoBar _info = new() { IsClosable = true, Margin = new Thickness(0, 0, 0, 8) };
    CancellationTokenSource? _cts;

    public CleanerPage()
    {
        foreach (var grp in Cleaner.Items.GroupBy(i => i.Group))
        {
            var head = new Grid();
            head.ColumnDefinitions.Add(new ColumnDefinition());
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.Children.Add(new TextBlock { Text = L.T(grp.Key), Style = (Style)Application.Current.FindResource("Section") });
            var all = new Button { Content = L.T("Seleziona tutto"), Appearance = ControlAppearance.Transparent, VerticalAlignment = VerticalAlignment.Bottom, FontSize = 12 };
            var items = grp.ToList();
            all.Click += (_, _) =>
            {
                var rows = _rows.Where(r => items.Contains(r.Item) && r.Check.IsEnabled).ToList();
                var v = !rows.All(r => r.Check.IsChecked == true);
                foreach (var r in rows) r.Check.IsChecked = v;
            };
            Grid.SetColumn(all, 1); head.Children.Add(all);
            _list.Children.Add(head);
            if (grp.Key == Cleaner.GroupDeep)
                _list.Children.Add(new TextBlock { Style = (Style)Application.Current.FindResource("Desc"), Margin = new Thickness(0, 0, 0, 6),
                    Text = L.T("Operazioni di Windows (DISM, Pulizia disco) che possono durare diversi minuti. Lo spazio liberato si vede solo alla fine.") });
            foreach (var it in grp) _list.Children.Add(MakeRow(it));
        }

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(0, 0, 14, 0), Content = _list });
        var bottom = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        bottom.Children.Add(_info);
        var bar = new Border { Padding = new Thickness(16, 10, 16, 10), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1) }
            .WithRes(Border.BackgroundProperty, "CardBackgroundFillColorDefaultBrush").WithRes(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");
        var bg = new Grid();
        bg.ColumnDefinitions.Add(new ColumnDefinition());
        bg.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var l = new StackPanel { Orientation = Orientation.Horizontal };
        l.Children.Add(_busy); l.Children.Add(_status);
        var r = new StackPanel { Orientation = Orientation.Horizontal };
        r.Children.Add(_stop); r.Children.Add(_scan); r.Children.Add(_clean);
        Grid.SetColumn(r, 1);
        bg.Children.Add(l); bg.Children.Add(r);
        bar.Child = bg;
        bottom.Children.Add(bar);
        Grid.SetRow(bottom, 1);
        root.Children.Add(bottom);

        Content = PageShell.Build("Pulizia",
            "Cancella file temporanei, cache e residui di Windows, dei browser e dei programmi (come BleachBit), più la pulizia profonda di sistema. I file in uso vengono saltati, i collegamenti non vengono mai seguiti e si cancella solo dentro le cartelle previste.",
            root);

        _scan.Click += async (_, _) => await ScanAsync();
        _clean.Click += async (_, _) => await CleanAsync();
        _stop.Click += (_, _) => _cts?.Cancel();
        Loading = ScanAsync();
    }

    UIElement MakeRow(CleanItem it)
    {
        var card = new Border { Padding = new Thickness(12, 8, 16, 8), CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 0, 4) }
            .WithRes(Border.BackgroundProperty, "CardBackgroundFillColorDefaultBrush").WithRes(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
        var cb = new CheckBox { IsChecked = it.DefaultSelected, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) };
        g.Children.Add(cb);
        var sp = new StackPanel();
        var head = new StackPanel { Orientation = Orientation.Horizontal };
        head.Children.Add(new TextBlock { Text = L.T(it.Title), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center }.WithRes(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush"));
        if (it.Risk != Risk.Safe)
        {
            var (t, fg, bgc) = Brushes2.RiskPill(it.Risk);
            head.Children.Add(new Border { Style = (Style)Application.Current.FindResource("Pill"), Background = bgc, Child = new TextBlock { Text = t, FontSize = 11, Foreground = fg } });
        }
        if (it.NeedsAdmin)
            head.Children.Add(new Border { Style = (Style)Application.Current.FindResource("Pill"), Background = Brushes2.GrayBg, Child = new TextBlock { Text = L.T("Amministratore"), FontSize = 11, Foreground = Brushes2.Gray } });
        sp.Children.Add(head);
        sp.Children.Add(new TextBlock { Text = L.T(it.Description), Style = (Style)Application.Current.FindResource("Desc") });
        if (it.Warning is not null) sp.Children.Add(new TextBlock { Text = "⚠ " + L.T(it.Warning), Style = (Style)Application.Current.FindResource("Desc"), Foreground = Brushes2.Yellow });
        var note = new TextBlock { Style = (Style)Application.Current.FindResource("Desc"), FontStyle = FontStyles.Italic, Visibility = Visibility.Collapsed };
        sp.Children.Add(note);
        Grid.SetColumn(sp, 1); g.Children.Add(sp);
        var size = new TextBlock { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeights.SemiBold, Foreground = Brushes2.Gray, Text = "—" };
        Grid.SetColumn(size, 2); g.Children.Add(size);
        card.Child = g;
        if (it.NeedsAdmin && !Sys.IsAdmin) { cb.IsEnabled = false; cb.IsChecked = false; }
        _rows.Add(new Row { Item = it, Check = cb, Size = size, Note = note });
        cb.Checked += (_, _) => UpdateTotal();
        cb.Unchecked += (_, _) => UpdateTotal();
        return card;
    }

    void SetBusy(bool b)
    {
        _busy.Visibility = b ? Visibility.Visible : Visibility.Collapsed;
        _stop.Visibility = b ? Visibility.Visible : Visibility.Collapsed;
        _scan.IsEnabled = !b;
        _clean.IsEnabled = !b && _rows.Any(r => r.Check.IsChecked == true);
        _list.IsEnabled = !b;
    }

    async Task ScanAsync()
    {
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        SetBusy(true);
        int i = 0;
        foreach (var row in _rows)
        {
            if (ct.IsCancellationRequested) break;
            _status.Text = L.F("Analizzo ({0}/{1}): {2}…", ++i, _rows.Count, L.T(row.Item.Title));
            row.Size.Text = "…";
            row.Scan = await Task.Run(() => Cleaner.Scan(row.Item, ct));
            ShowScan(row);
        }
        SetBusy(false);
        UpdateTotal();
    }

    void ShowScan(Row row)
    {
        var s = row.Scan!;
        if (!s.Available)
        {
            row.Size.Text = L.T("non presente");
            row.Check.IsChecked = false;
            row.Check.IsEnabled = false;
        }
        else
        {
            row.Size.Text = s.Bytes < 0 ? "?" : s.Bytes == 0 ? (s.Files > 0 ? L.F("{0} voci", s.Files) : L.T("vuoto")) : Sys.FormatSize(s.Bytes);
            row.Size.Foreground = s.Bytes > 100 * 1024 * 1024 ? Brushes2.Yellow : s.Bytes > 0 ? Brushes2.Blue : Brushes2.Gray;
            if (!(row.Item.NeedsAdmin && !Sys.IsAdmin)) row.Check.IsEnabled = true;
        }
        row.Note.Text = L.T(s.Note) ?? "";
        row.Note.Visibility = string.IsNullOrEmpty(s.Note) ? Visibility.Collapsed : Visibility.Visible;
    }

    void UpdateTotal()
    {
        var sel = _rows.Where(r => r.Check.IsChecked == true).ToList();
        var bytes = sel.Where(r => r.Scan is { Bytes: > 0 }).Sum(r => r.Scan!.Bytes);
        var unknown = sel.Any(r => r.Scan is { Bytes: < 0 });
        _status.Text = sel.Count == 0 ? L.T("Nessuna voce selezionata.")
            : L.F("{0} voci selezionate · circa {1}{2} da liberare.", sel.Count, Sys.FormatSize(bytes), unknown ? L.T(" + pulizia di sistema") : "");
        _clean.IsEnabled = sel.Count > 0 && _scan.IsEnabled;
    }

    async Task CleanAsync()
    {
        var sel = _rows.Where(r => r.Check.IsChecked == true).ToList();
        if (sel.Count == 0) return;
        var careful = sel.Where(r => r.Item.Risk != Risk.Safe).Select(r => "• " + L.T(r.Item.Title) + (r.Item.Warning is null ? "" : " — " + L.T(r.Item.Warning))).ToList();
        if (careful.Count > 0)
        {
            var mb = new Wpf.Ui.Controls.MessageBox
            {
                Title = L.T("Conferma pulizia"),
                Content = L.T("Tra le voci scelte ce ne sono alcune da usare con attenzione:") + "\n\n" + string.Join("\n", careful) + "\n\n" + L.T("Procedo?"),
                PrimaryButtonText = L.T("Pulisci"), CloseButtonText = L.T("Annulla"),
            };
            if (await mb.ShowDialogAsync() != Wpf.Ui.Controls.MessageBoxResult.Primary) return;
        }

        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        SetBusy(true);
        long freed = 0; int deleted = 0, skipped = 0;
        var errors = new List<string>();
        int i = 0;
        foreach (var row in sel)
        {
            if (ct.IsCancellationRequested) break;
            _status.Text = L.F("Pulisco ({0}/{1}): {2}…", ++i, sel.Count, L.T(row.Item.Title));
            row.Size.Text = L.T("pulizia…");
            var res = await Task.Run(() => Cleaner.Clean(row.Item, ct));
            freed += Math.Max(0, res.FreedBytes); deleted += res.Deleted; skipped += res.Skipped;
            if (res.Error is not null) errors.Add($"{L.T(row.Item.Title)}: {L.T(res.Error)}");
            row.Scan = await Task.Run(() => Cleaner.Scan(row.Item, CancellationToken.None));
            ShowScan(row);
        }
        SetBusy(false);
        UpdateTotal();
        _info.Severity = errors.Count == 0 ? InfoBarSeverity.Success : InfoBarSeverity.Warning;
        _info.Title = L.T(ct.IsCancellationRequested ? "Pulizia interrotta" : "Pulizia completata");
        _info.Message = L.F("Liberati {0} · {1} file cancellati", Sys.FormatSize(freed), deleted) + (skipped > 0 ? L.F(" · {0} saltati perché in uso", skipped) : "")
                        + (errors.Count > 0 ? "\n" + string.Join("\n", errors) : "");
        _info.IsOpen = true;
    }
}
