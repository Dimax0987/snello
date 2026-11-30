using System.Windows;
using System.Windows.Controls;
using Snello.Core;
using Snello.Ui;
using Wpf.Ui.Controls;
using Button = Wpf.Ui.Controls.Button;
using TextBlock = System.Windows.Controls.TextBlock;

namespace Snello.Pages;

/// <summary>Reinstallazione delle app di Microsoft tolte dal debloat (Store, Xbox, Edge, OneDrive…).</summary>
public sealed class ReinstallPage : Page, ILoadablePage
{
    public Task Loading { get; private set; }
    readonly StackPanel _list = new();
    readonly InfoBar _info = new() { IsClosable = true, Margin = new Thickness(0, 8, 0, 0) };

    public ReinstallPage()
    {
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(0, 0, 14, 0), Content = _list });
        Grid.SetRow(_info, 1); root.Children.Add(_info);
        Content = PageShell.Build("Reinstalla app",
            "Rimetti le app di Microsoft tolte dal debloat, scaricandole dalle fonti ufficiali (Microsoft Store e winget). Se Snello aveva bloccato l'app con un criterio o spento i suoi servizi, prima li riattiva. Serve Internet.",
            root);
        Loading = Reload();
    }

    static TextBlock Desc(string t) => new() { Text = L.T(t), Style = (Style)Application.Current.FindResource("Desc") };

    async Task Reload()
    {
        _list.Children.Clear();
        _list.Children.Add(new ProgressRing { IsIndeterminate = true, Margin = new Thickness(0, 30, 0, 0) });
        var pk = await Task.Run(Reinstall.InstalledPackages);
        _list.Children.Clear();
        foreach (var grp in Reinstall.Apps.GroupBy(a => a.Group))
        {
            _list.Children.Add(new TextBlock { Text = L.T(grp.Key), Style = (Style)Application.Current.FindResource("Section") });
            foreach (var a in grp) _list.Children.Add(Row(a, Reinstall.IsInstalled(a, pk)));
        }
    }

    UIElement Row(ReinstallApp a, bool installed)
    {
        var card = new Border { Padding = new Thickness(16, 10, 16, 10), CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 0, 4) }
            .WithRes(Border.BackgroundProperty, "CardBackgroundFillColorDefaultBrush").WithRes(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var sp = new StackPanel { Margin = new Thickness(0, 0, 16, 0) };
        var h = new StackPanel { Orientation = Orientation.Horizontal };
        h.Children.Add(new TextBlock { Text = L.T(a.Name), FontWeight = FontWeights.SemiBold, FontSize = 14, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center }.WithRes(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush"));
        h.Children.Add(new Border
        {
            Style = (Style)Application.Current.FindResource("Pill"), Background = installed ? Brushes2.GreenBg : Brushes2.GrayBg,
            Child = new TextBlock { Text = L.T(installed ? "Installata" : "Non installata"), FontSize = 11, Foreground = installed ? Brushes2.Green : Brushes2.Gray },
        });
        sp.Children.Add(h);
        sp.Children.Add(Desc(a.Description));
        g.Children.Add(sp);
        var b = new Button
        {
            Content = L.T(installed ? "Reinstalla" : "Installa"), Icon = new SymbolIcon(SymbolRegular.ArrowDownload24),
            VerticalAlignment = VerticalAlignment.Center, IsEnabled = Sys.IsAdmin,
            Appearance = installed ? ControlAppearance.Secondary : ControlAppearance.Primary,
        };
        b.Click += async (_, _) =>
        {
            b.IsEnabled = false;
            b.Content = L.T("Installazione…");
            var r = await Task.Run(() => Reinstall.Install(a));
            var ok = r.Ok || r.Out.Contains("already installed", StringComparison.OrdinalIgnoreCase) || r.Out.Contains("già installato", StringComparison.OrdinalIgnoreCase);
            _info.Severity = ok ? InfoBarSeverity.Success : InfoBarSeverity.Error;
            _info.Title = ok ? L.F("{0} installata", L.T(a.Name)) : L.F("{0} non installata", L.T(a.Name));
            _info.Message = ok
                ? (a.Source == "wsreset" ? L.T("Il Microsoft Store si sta installando in background: comparirà nel menu Start tra qualche minuto.") : L.T("Installazione completata."))
                : L.T("Controlla la connessione a Internet e riprova.") + "\n" + (r.Out + r.Err).Trim().Split('\n').LastOrDefault();
            _info.IsOpen = true;
            await Reload();
        };
        Grid.SetColumn(b, 1); g.Children.Add(b);
        card.Child = g;
        return card;
    }
}
