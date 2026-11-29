using System.Windows;
using System.Windows.Controls;
using Snello.Core;
using Snello.Ui;
using Wpf.Ui.Controls;
using Button = Wpf.Ui.Controls.Button;
using TextBlock = System.Windows.Controls.TextBlock;

namespace Snello.Pages;

/// <summary>Programmi che partono con Windows (come la scheda Avvio di Gestione attività, ma completa).</summary>
public sealed class StartupPage : Page, ILoadablePage
{
    public Task Loading { get; private set; }
    readonly StackPanel _list = new();
    readonly CheckBox _ms = new() { Content = L.T("Mostra anche le attività di Microsoft"), Margin = new Thickness(0, 0, 16, 0) };
    readonly CheckBox _svc = new() { Content = L.T("Mostra i servizi di terze parti") };
    readonly TextBlock _summary = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0) };
    readonly InfoBar _info = new() { IsClosable = true, Margin = new Thickness(0, 8, 0, 0) };

    public StartupPage()
    {
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var top = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        var refresh = new Button { Content = L.T("Aggiorna"), Icon = new SymbolIcon(SymbolRegular.ArrowClockwise24), Margin = new Thickness(0, 0, 16, 0) };
        refresh.Click += async (_, _) => await Reload();
        top.Children.Add(refresh); top.Children.Add(_ms); top.Children.Add(_svc); top.Children.Add(_summary);
        foreach (var c in new[] { _ms, _svc }) { c.Checked += async (_, _) => await Reload(); c.Unchecked += async (_, _) => await Reload(); }
        root.Children.Add(top);
        var sv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(0, 0, 14, 0), Content = _list };
        Grid.SetRow(sv, 1); root.Children.Add(sv);
        Grid.SetRow(_info, 2); root.Children.Add(_info);
        Content = PageShell.Build("Avvio",
            "Programmi, attività pianificate e servizi che partono da soli all'accensione. Disattivarli rende l'avvio più rapido e libera RAM; il programma resta installato e puoi sempre aprirlo a mano. Lo stato è lo stesso di Gestione attività: quello che hai già disattivato lì risulta disattivato anche qui.",
            root);
        Loading = Reload();
    }

    async Task Reload()
    {
        _list.Children.Clear();
        _list.Children.Add(new ProgressRing { IsIndeterminate = true, Margin = new Thickness(0, 30, 0, 0) });
        bool ms = _ms.IsChecked == true, svc = _svc.IsChecked == true;
        var (entries, deleted) = await Task.Run(() => (StartupManager.List(ms, svc), StartupManager.ListDeleted()));
        _list.Children.Clear();
        _summary.Text = L.F("{0} attivi · {1} disattivati", entries.Count(e => e.Enabled), entries.Count(e => !e.Enabled));
        _summary.Foreground = Brushes2.Gray;

        foreach (var grp in entries.GroupBy(e => e.Kind switch
                 {
                     StartupKind.ScheduledTask => "Attività pianificate",
                     StartupKind.Service => "Servizi di terze parti",
                     _ => "Programmi",
                 }))
        {
            _list.Children.Add(new TextBlock { Text = L.T(grp.Key), Style = (Style)Application.Current.FindResource("Section") });
            foreach (var e in grp.OrderByDescending(e => e.Enabled).ThenBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase))
                _list.Children.Add(MakeRow(e));
        }
        if (entries.Count == 0) _list.Children.Add(new TextBlock { Text = L.T("Nessun programma all'avvio."), Style = (Style)Application.Current.FindResource("Desc") });

        if (deleted.Count > 0)
        {
            _list.Children.Add(new TextBlock { Text = L.T("Eliminati (ripristinabili)"), Style = (Style)Application.Current.FindResource("Section") });
            foreach (var d in deleted)
            {
                var row = Card();
                var g = Cols();
                g.Children.Add(Texts(d.Name, L.T(d.LocationText), d.Command));
                var b = new Button { Content = L.T("Ripristina"), Icon = new SymbolIcon(SymbolRegular.ArrowUndo24), VerticalAlignment = VerticalAlignment.Center };
                b.Click += async (_, _) => await Do(() => StartupManager.RestoreDeleted(d.Id), L.F("\"{0}\" ripristinato.", d.Name));
                Grid.SetColumn(b, 2); g.Children.Add(b);
                row.Child = g;
                _list.Children.Add(row);
            }
        }
    }

    static Border Card() => new Border { Padding = new Thickness(16, 10, 16, 10), CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 0, 4) }
        .WithRes(Border.BackgroundProperty, "CardBackgroundFillColorDefaultBrush").WithRes(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");

    static Grid Cols()
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        return g;
    }

    static StackPanel Texts(string title, string sub, string cmd, string? warn = null, string? badge = null)
    {
        var sp = new StackPanel { Margin = new Thickness(0, 0, 16, 0) };
        var h = new StackPanel { Orientation = Orientation.Horizontal };
        h.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, FontSize = 14, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center }.WithRes(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush"));
        if (badge is not null)
            h.Children.Add(new Border { Style = (Style)Application.Current.FindResource("Pill"), Background = Brushes2.BlueBg, Child = new TextBlock { Text = badge, FontSize = 11, Foreground = Brushes2.Blue } });
        sp.Children.Add(h);
        sp.Children.Add(new TextBlock { Text = sub, Style = (Style)Application.Current.FindResource("Desc") });
        sp.Children.Add(new TextBlock { Text = cmd, FontSize = 11.5, Foreground = Brushes2.Gray, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = cmd, Margin = new Thickness(0, 2, 0, 0) });
        if (warn is not null) sp.Children.Add(new TextBlock { Text = "⚠ " + warn, Style = (Style)Application.Current.FindResource("Desc"), Foreground = Brushes2.Yellow });
        return sp;
    }

    UIElement MakeRow(StartupEntry e)
    {
        var row = Card();
        var g = Cols();
        var sub = string.Join(" · ", new[] { e.Publisher ?? L.T("Editore sconosciuto"), e.FileDescription, L.T(e.LocationText) }.Where(s => !string.IsNullOrWhiteSpace(s)));
        g.Children.Add(Texts(e.Name, sub, e.Command,
            e.FileExists ? null : L.T("Il file non esiste più: la voce è inutile e si può eliminare."),
            e.IsMicrosoft ? "Microsoft" : e.NeedsAdmin && !Sys.IsAdmin ? L.T("Serve amministratore") : null));

        var ts = new ToggleSwitch { IsChecked = e.Enabled, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0), ToolTip = L.T("Avvio automatico") };
        ts.Click += async (_, _) =>
        {
            var on = ts.IsChecked == true;
            var ok = await Do(() => StartupManager.SetEnabled(e, on), on ? L.F("\"{0}\" partirà con Windows.", e.Name) : L.F("\"{0}\" non partirà più con Windows.", e.Name), reload: false);
            if (!ok) ts.IsChecked = !on;
            else _summary.Text = L.T("Modificato. Premi Aggiorna per ricontare.");
        };
        Grid.SetColumn(ts, 1); g.Children.Add(ts);

        if (e.Kind != StartupKind.Service)
        {
            var del = new Button { Icon = new SymbolIcon(SymbolRegular.Delete24), ToolTip = L.T("Elimina la voce (si può ripristinare)"), VerticalAlignment = VerticalAlignment.Center };
            del.Click += async (_, _) => await Do(() => StartupManager.Delete(e), L.F("\"{0}\" eliminato dall'avvio. Puoi ripristinarlo in fondo alla pagina.", e.Name));
            Grid.SetColumn(del, 2); g.Children.Add(del);
        }
        row.Child = g;
        return row;
    }

    async Task<bool> Do(Action a, string okMsg, bool reload = true)
    {
        try
        {
            await Task.Run(a);
            _info.Severity = InfoBarSeverity.Success; _info.Title = L.T("Fatto"); _info.Message = okMsg; _info.IsOpen = true;
            if (reload) await Reload();
            return true;
        }
        catch (Exception ex)
        {
            _info.Severity = InfoBarSeverity.Error; _info.Title = L.T("Non riuscito"); _info.Message = L.T(ex.Message); _info.IsOpen = true;
            return false;
        }
    }
}
