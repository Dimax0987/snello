using System.Windows;
using System.Windows.Controls;
using Snello.Core;
using Wpf.Ui.Controls;

namespace Snello.Ui;

/// <summary>Elenco di modifiche con interruttori, profili, ricerca e barra "Applica".</summary>
public partial class TweakListView : UserControl
{
    List<TweakVm> _all = [];
    public string PageName { get; set; } = "";
    public bool ShowProfiles { get; set; } = true;
    public Task Loading { get; private set; } = Task.CompletedTask;
    bool _busy;

    public TweakListView() { InitializeComponent(); }

    /// <summary>Carica le modifiche e ne legge lo stato reale sul sistema.</summary>
    public Task Load(IEnumerable<Tweak> tweaks)
    {
        // senza profili (es. opzioni di Windows Update) le voci sono poche: niente barra superiore
        TopBar.Visibility = ShowProfiles ? Visibility.Visible : Visibility.Collapsed;
        _all = tweaks.Select(t => new TweakVm(t)).ToList();
        foreach (var vm in _all) vm.PendingChanged += UpdateStatus;
        Rebuild();
        Loading = CheckAll();
        SystemState.Changed += async () => { if (!_busy) await CheckAll(); };
        return Loading;
    }

    async Task CheckAll()
    {
        Loader.Visibility = LoaderText.Visibility = Visibility.Visible;
        await SystemState.WarmupAsync();
        var results = await Task.Run(() => _all.Select(vm => (vm, st: vm.T.Check(SystemState.Snapshot))).ToList());
        foreach (var (vm, st) in results) { vm.State = st; vm.Desired = vm.IsOn; vm.ForceRaise(); }
        Loader.Visibility = LoaderText.Visibility = Visibility.Collapsed;
        UpdateStatus();
        DetectProfile();
    }

    void Rebuild()
    {
        var q = Search.Text?.Trim() ?? "";
        var items = _all.Where(v => q.Length == 0
            || v.Title.Contains(q, StringComparison.OrdinalIgnoreCase)
            || v.Description.Contains(q, StringComparison.OrdinalIgnoreCase));
        Groups.ItemsSource = items.GroupBy(v => v.Group).Select(g => new GroupedList<TweakVm>(g.Key, g)).ToList();
    }

    void Search_TextChanged(object sender, TextChangedEventArgs e) => Rebuild();

    bool _settingProfile;
    void ProfileBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_settingProfile || ProfileBox.SelectedItem is not ComboBoxItem it) return;
        var p = it.Tag as string ?? "";
        ProfileHint.Text = L.T(p switch
        {
            "leggero" => "Solo pubblicità, suggerimenti e cose inutili per tutti. Nessun rischio.",
            "bilanciato" => "Toglie anche IA, OneDrive, Xbox e servizi superflui. Adatto all'uso quotidiano.",
            "aggressivo" => "Il massimo alleggerimento: anche Edge, Store e servizi che potresti usare. Controlla gli avvisi gialli e rossi.",
            _ => "Scegli tu, interruttore per interruttore.",
        });
        if (p.Length == 0) return;
        foreach (var vm in _all.Where(v => v.CanToggle))
        {
            var inProfile = vm.T.Profiles.Contains(p);
            // un profilo più leggero non "spegne" quello che era già attivo prima
            vm.Desired = inProfile || vm.IsOn;
        }
        UpdateStatus();
    }

    void DetectProfile()
    {
        if (!ShowProfiles) return;
        string? match = null;
        foreach (var p in new[] { "aggressivo", "bilanciato", "leggero" })
            if (_all.Where(v => v.T.Profiles.Contains(p) && v.State != TweakState.NotPresent && v.State != TweakState.Unknown).All(v => v.IsOn)) { match = p; break; }
        _settingProfile = true;
        ProfileBox.SelectedIndex = match switch { "leggero" => 1, "bilanciato" => 2, "aggressivo" => 3, _ => 0 };
        _settingProfile = false;
        var applied = _all.Count(v => v.State == TweakState.Applied);
        var byHand = _all.Count(v => v.State == TweakState.Applied && !v.BySnello);
        ProfileHint.Text = (match is null ? L.T("Configurazione personalizzata. ") : L.F("Il sistema corrisponde già al profilo \"{0}\". ", L.T(char.ToUpper(match[0]) + match[1..])))
            + L.F("{0} attive", applied) + (byHand > 0 ? L.F(", di cui {0} fatte fuori da Snello.", byHand) : ".");
    }

    void UpdateStatus()
    {
        if (_busy) return;
        var n = _all.Count(v => v.Pending);
        Status.Text = n == 0 ? L.T("Nessuna modifica in sospeso.") : L.F("{0} modifiche da applicare.", n);
        ApplyBtn.IsEnabled = CancelBtn.IsEnabled = n > 0;
    }

    void Cancel_Click(object sender, RoutedEventArgs e)
    {
        foreach (var vm in _all) vm.Desired = vm.IsOn;
        DetectProfile();
        UpdateStatus();
    }

    async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        SystemState.Invalidate();
        await CheckAll();
    }

    async void Apply_Click(object sender, RoutedEventArgs e)
    {
        var pending = _all.Where(v => v.Pending).ToList();
        if (pending.Count == 0) return;
        var risky = pending.Where(v => v.Desired && v.T.Risk == Risk.Risky).Select(v => "• " + v.Title).ToList();
        if (risky.Count > 0)
        {
            var mb = new Wpf.Ui.Controls.MessageBox
            {
                Title = L.T("Modifiche rischiose"),
                Content = L.T("Stai per applicare modifiche segnate come rischiose:") + "\n\n" + string.Join("\n", risky) + "\n\n" + L.T("Vuoi continuare?"),
                PrimaryButtonText = L.T("Continua"),
                CloseButtonText = L.T("Annulla"),
            };
            if (await mb.ShowDialogAsync() != Wpf.Ui.Controls.MessageBoxResult.Primary) return;
        }

        _busy = true;
        Busy.Visibility = Visibility.Visible;
        ApplyBtn.IsEnabled = CancelBtn.IsEnabled = RefreshBtn.IsEnabled = false;
        IsHitTestVisible = true;
        Groups.IsEnabled = false;
        var progress = new Progress<string>(s => Status.Text = s);
        var (ok, errors, reboot) = await TweakRunner.RunAsync(pending, progress, PageName);
        _busy = false;
        Busy.Visibility = Visibility.Collapsed;
        Groups.IsEnabled = RefreshBtn.IsEnabled = true;

        Info.Title = L.T(errors.Count == 0 ? "Fatto" : "Completato con errori");
        Info.Severity = errors.Count == 0 ? InfoBarSeverity.Success : InfoBarSeverity.Warning;
        Info.Message = L.F("{0} modifiche eseguite.", ok) + (reboot ? L.T(" Riavvia il PC per completare.") : "")
                       + (errors.Count > 0 ? "\n" + string.Join("\n", errors) : "");
        Info.IsOpen = true;
        DetectProfile();
        UpdateStatus();
    }
}
