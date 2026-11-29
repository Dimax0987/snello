using System.Windows;
using System.Windows.Controls;
using Snello.Core;
using Snello.Ui;
using Wpf.Ui.Controls;
using Button = Wpf.Ui.Controls.Button;
using TextBlock = System.Windows.Controls.TextBlock;

namespace Snello.Pages;

public sealed class UpdatePage : Page, ILoadablePage
{
    public Task Loading { get; }
    readonly ToggleSwitch _switch = new() { VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock _state = new() { FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
    readonly StackPanel _details = new() { Margin = new Thickness(0, 8, 0, 0) };
    readonly InfoBar _info = new() { IsClosable = true, Margin = new Thickness(0, 8, 0, 0) };
    readonly ProgressRing _busy = new() { IsIndeterminate = true, Width = 20, Height = 20, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 12, 0) };
    readonly Button _now = new() { Content = L.T("Aggiorna adesso"), Icon = new SymbolIcon(SymbolRegular.ArrowDownload24), Margin = new Thickness(0, 10, 8, 0) };
    readonly TweakListView _options = new() { ShowProfiles = false, PageName = "Windows Update" };
    bool _updating;
    static bool _temporarilyOn { get => AppSettings.Current.WuTemporarilyOn; set { AppSettings.Current.WuTemporarilyOn = value; AppSettings.Current.Save(); } }

    public UpdatePage()
    {
        var top = new StackPanel();
        var card = new Border { Padding = new Thickness(20, 16, 20, 16), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1) }
            .WithRes(Border.BackgroundProperty, "CardBackgroundFillColorDefaultBrush").WithRes(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var sp = new StackPanel();
        sp.Children.Add(new TextBlock { Text = "Windows Update", FontSize = 18, FontWeight = FontWeights.SemiBold }.WithRes(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush"));
        sp.Children.Add(_state);
        sp.Children.Add(new TextBlock
        {
            Style = (Style)Application.Current.FindResource("Desc"), Margin = new Thickness(0, 6, 0, 0),
            Text = L.T("Spento: i servizi di aggiornamento (compreso quello che li riaccende da solo) sono disattivati e il PC non scarica niente in background. Le definizioni di Defender vengono comunque aggiornate da un'attività separata direttamente dai server Microsoft. Quando vuoi aggiornare usa \"Aggiorna adesso\": lo accende, aggiorni e poi lo rispegni con un clic."),
        });
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(_now);
        sp.Children.Add(row);
        sp.Children.Add(_details);
        g.Children.Add(sp);
        Grid.SetColumn(_busy, 1); g.Children.Add(_busy);
        Grid.SetColumn(_switch, 2); g.Children.Add(_switch);
        card.Child = g;
        top.Children.Add(card);
        top.Children.Add(_info);
        top.Children.Add(new TextBlock { Text = L.T("Opzioni (valgono quando Windows Update è acceso)"), Style = (Style)Application.Current.FindResource("Section") });

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.Children.Add(top);
        Grid.SetRow(_options, 1);
        root.Children.Add(_options);

        Content = PageShell.Build("Windows Update",
            "Interruttore per accendere e spegnere gli aggiornamenti di Windows, che in background consumano CPU, disco e rete. Mostra lo stato reale anche se lo hai spento con altri programmi (es. Windows Update Blocker).",
            root);

        _switch.Click += async (_, _) => await Toggle(_switch.IsChecked == true);
        _now.Click += async (_, _) => await UpdateNow();
        Loading = Task.WhenAll(Refresh(), _options.Load(WindowsUpdate.Options));
    }

    async Task Refresh()
    {
        var (st, svcs, task) = await Task.Run(() => (WindowsUpdate.GetState(), WindowsUpdate.ServiceDetails().ToList(), WindowsUpdate.SignatureTaskPresent()));
        _updating = true;
        _switch.IsChecked = st != WuState.Off;
        _switch.Content = L.T(st == WuState.Off ? "Spento" : "Acceso");
        _updating = false;
        _state.Text = L.T(WindowsUpdate.StateText(st));
        _state.Foreground = st switch { WuState.On => Brushes2.Green, WuState.Off => Brushes2.Blue, _ => Brushes2.Yellow };
        _now.Content = L.T(_temporarilyOn ? "Ho finito: rispegni" : "Aggiorna adesso");
        _now.Visibility = st == WuState.Off || _temporarilyOn ? Visibility.Visible : Visibility.Collapsed;
        _details.Children.Clear();
        foreach (var (name, desc, start) in svcs)
            _details.Children.Add(new TextBlock
            {
                FontSize = 12, Foreground = Brushes2.Gray,
                Text = $"• {L.T(desc)} ({name}): {L.T(start is int s ? ServiceAction.StartName(s) : "non presente")}",
            });
        _details.Children.Add(new TextBlock
        {
            FontSize = 12, Foreground = task ? Brushes2.Green : Brushes2.Gray,
            Text = L.T(task ? "• Aggiornamento automatico delle definizioni di Defender: attivo (ogni 8 ore e all'avvio)"
                        : "• Aggiornamento separato delle definizioni di Defender: non necessario (ci pensa Windows Update)"),
        });
    }

    async Task Toggle(bool on)
    {
        if (_updating) return;
        _busy.Visibility = Visibility.Visible;
        _switch.IsEnabled = _now.IsEnabled = false;
        var problems = await Task.Run(() => on ? WindowsUpdate.TurnOn() : WindowsUpdate.TurnOff());
        _busy.Visibility = Visibility.Collapsed;
        _switch.IsEnabled = _now.IsEnabled = true;
        if (problems.Count == 0)
        {
            _info.Severity = InfoBarSeverity.Success;
            _info.Title = L.T(on ? "Windows Update acceso" : "Windows Update spento");
            _info.Message = L.T(on ? "Gli aggiornamenti funzionano di nuovo normalmente." : "Nessun aggiornamento in background. Le definizioni di Defender continuano ad aggiornarsi.");
        }
        else
        {
            _info.Severity = InfoBarSeverity.Error;
            _info.Title = L.T("Non completato");
            _info.Message = string.Join("\n", problems.Select(p => L.T(p))) + (Sys.IsAdmin ? "" : "\n" + L.T("Serve avviare Snello come amministratore."));
        }
        _info.IsOpen = true;
        await Refresh();
    }

    async Task UpdateNow()
    {
        if (_temporarilyOn)
        {
            _temporarilyOn = false;
            await Toggle(false);
            return;
        }
        await Toggle(true);
        if (WindowsUpdate.GetState() == WuState.On)
        {
            _temporarilyOn = true;
            WindowsUpdate.OpenSettings();
            _info.Severity = InfoBarSeverity.Informational;
            _info.Title = L.T("Windows Update acceso temporaneamente");
            _info.Message = L.T("Nelle Impostazioni premi \"Verifica disponibilità aggiornamenti\" e installa. Quando hai finito (anche dopo il riavvio) torna qui e premi \"Ho finito: rispegni\".");
            _info.IsOpen = true;
            await Refresh();
        }
    }
}
