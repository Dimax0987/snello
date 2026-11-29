using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using Snello.Core;
using Snello.Ui;
using Wpf.Ui.Controls;
using Button = Wpf.Ui.Controls.Button;
using TextBlock = System.Windows.Controls.TextBlock;

namespace Snello.Pages;

public sealed class SettingsPage : Page
{
    readonly StackPanel _body = new();
    readonly InfoBar _info = new() { IsClosable = true, Margin = new Thickness(0, 8, 0, 0) };

    public SettingsPage()
    {
        Content = PageShell.Build("Impostazioni", "Sicurezza delle modifiche, configurazione da esportare e informazioni.",
            new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(0, 0, 14, 0), Content = _body });
        var s = AppSettings.Current;

        _body.Children.Add(Section("Sicurezza"));
        _body.Children.Add(ToggleRow("Punto di ripristino prima delle modifiche",
            "Prima di applicare modifiche a Debloat, Servizi o Privacy crea un punto di ripristino di Windows: se qualcosa va storto puoi tornare indietro da \"Ripristino configurazione di sistema\".",
            s.CreateRestorePoint, v => { s.CreateRestorePoint = v; s.Save(); }));
        _body.Children.Add(ButtonRow("Crea un punto di ripristino adesso", "Utile prima di provare modifiche importanti.", "Crea", SymbolRegular.Save24, async () =>
        {
            var r = await Task.Run(() => Sys.CreateRestorePoint("Snello: manuale"));
            Show(r.Ok, r.Ok ? L.T("Punto di ripristino creato.") : r.Err.Trim());
        }));
        _body.Children.Add(ButtonRow("Annulla tutto quello che ha fatto Snello",
            "Ripristina i valori originali di tutte le modifiche applicate da Snello (registro, servizi, attività). Le app rimosse non vengono reinstallate. Non tocca le modifiche che avevi fatto a mano.",
            "Ripristina", SymbolRegular.ArrowUndo24, async () =>
            {
                var ids = BackupStore.Instance.AppliedBySnello.ToList();
                if (ids.Count == 0) { Show(true, L.T("Non c'è niente da ripristinare.")); return; }
                var mb = new Wpf.Ui.Controls.MessageBox { Title = L.T("Ripristino"), Content = L.F("Ripristino {0} modifiche ai valori originali?", ids.Count), PrimaryButtonText = L.T("Ripristina"), CloseButtonText = L.T("Annulla") };
                if (await mb.ShowDialogAsync() != Wpf.Ui.Controls.MessageBoxResult.Primary) return;
                var errs = await Task.Run(() =>
                {
                    var e = new List<string>();
                    foreach (var id in ids)
                    {
                        var t = Catalog.Find(id);
                        if (t is null) continue;
                        try { t.Revert(SystemState.Snapshot); } catch (Exception ex) { e.Add($"{L.T(t.Title)}: {L.T(ex.Message)}"); }
                    }
                    return e;
                });
                SystemState.Invalidate();
                SystemState.NotifyChanged();
                Show(errs.Count == 0, errs.Count == 0 ? L.F("{0} modifiche ripristinate.", ids.Count) : string.Join("\n", errs));
            }));

        _body.Children.Add(Section("Memoria virtuale (file di paging)"));
        var pfState = new TextBlock { Style = (Style)Application.Current.FindResource("Desc") };
        var pfBox = new NumberBox { Width = 150, Minimum = 256, Maximum = 65536, SmallChange = 512, LargeChange = 1024, MaxDecimalPlaces = 0, ClearButtonEnabled = false };
        void RefreshPf()
        {
            var st = PageFile.Get();
            var now = st.CurrentFileBytes > 0 ? L.F(" Ora il file occupa {0}.", Sys.FormatSize(st.CurrentFileBytes)) : "";
            pfState.Text = (st.Automatic ? L.T("Gestito da Windows (dimensione variabile).") : L.F("Fisso: {0} MB.", st.MinMb)) + now;
            pfBox.Value = st.Automatic ? 2048 : st.MinMb ?? 2048;
        }
        RefreshPf();
        var pfCard = Row("Dimensione del file di paging",
            "Spazio sul disco usato da Windows come RAM di riserva. Più piccolo = più spazio libero; troppo piccolo = errori di \"memoria insufficiente\" con programmi pesanti. 2048 MB vanno bene per l'uso normale. Le modifiche valgono dal prossimo riavvio.",
            new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Children =
                {
                    pfBox,
                    new TextBlock { Text = "MB", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 10, 0) },
                    MakeButton("Applica", SymbolRegular.CheckmarkCircle24, async () =>
                    {
                        var mb = (int)(pfBox.Value ?? 2048);
                        try { await Task.Run(() => PageFile.SetFixed(mb)); Show(true, L.F("File di paging fisso a {0} MB: riavvia il PC per applicarlo.", mb)); }
                        catch (Exception ex) { Show(false, L.T(ex.Message)); }
                        RefreshPf();
                    }),
                    MakeButton("Gestito da Windows", SymbolRegular.ArrowUndo24, async () =>
                    {
                        try { await Task.Run(PageFile.SetAutomatic); Show(true, L.T("File di paging gestito da Windows: riavvia il PC per applicarlo.")); }
                        catch (Exception ex) { Show(false, L.T(ex.Message)); }
                        RefreshPf();
                    }),
                },
            });
        _body.Children.Add(pfCard);
        _body.Children.Add(pfState);

        _body.Children.Add(Section("Configurazione"));
        _body.Children.Add(ButtonRow("Esporta configurazione",
            "Salva in un file lo stato attuale (modifiche attive, impostazioni di Defender, Windows Update). Puoi riapplicarlo su questo o su un altro PC.",
            "Esporta…", SymbolRegular.ArrowExport24, async () =>
            {
                var dlg = new Microsoft.Win32.SaveFileDialog { FileName = "snello-config.json", Filter = L.T("Configurazione Snello") + "|*.json" };
                if (dlg.ShowDialog() != true) return;
                var path = dlg.FileName;
                var c = await Task.Run(() => SnelloConfig.Capture());
                c.Save(path);
                Show(true, L.F("Salvata: {0} modifiche attive, {1} impostazioni Defender, Windows Update {2}.", c.Tweaks.Count(t => t.Value), c.Defender.Count, c.WindowsUpdate));
            }));
        _body.Children.Add(ButtonRow("Importa e applica configurazione",
            "Applica a questo PC un file esportato in precedenza. Viene creato prima un punto di ripristino (se attivo sopra).",
            "Importa…", SymbolRegular.ArrowImport24, async () =>
            {
                var dlg = new Microsoft.Win32.OpenFileDialog { Filter = L.T("Configurazione Snello") + "|*.json" };
                if (dlg.ShowDialog() != true) return;
                SnelloConfig c;
                try { c = SnelloConfig.Load(dlg.FileName); } catch (Exception ex) { Show(false, L.T(ex.Message)); return; }
                var mb = new Wpf.Ui.Controls.MessageBox { Title = L.T("Importa configurazione"), Content = L.F("Il file contiene {0} modifiche, {1} impostazioni di Defender e Windows Update \"{2}\". Applico?", c.Tweaks.Count, c.Defender.Count, c.WindowsUpdate), PrimaryButtonText = L.T("Applica"), CloseButtonText = L.T("Annulla") };
                if (await mb.ShowDialogAsync() != Wpf.Ui.Controls.MessageBoxResult.Primary) return;
                _info.Severity = InfoBarSeverity.Informational; _info.Title = L.T("Applico…"); _info.Message = ""; _info.IsOpen = true;
                var prog = new Progress<string>(m => _info.Message = m);
                var errs = await Task.Run(() =>
                {
                    if (AppSettings.Current.CreateRestorePoint) Sys.CreateRestorePoint("Snello: importazione");
                    return c.Apply(prog);
                });
                SystemState.Invalidate();
                SystemState.NotifyChanged();
                Show(errs.Count == 0, errs.Count == 0 ? L.T("Configurazione applicata.") : string.Join("\n", errs));
            }));

        _body.Children.Add(Section("Aspetto"));
        var theme = new ComboBox { Width = 180 };
        foreach (var (k, label) in new[] { ("system", "Come Windows"), ("light", "Chiaro"), ("dark", "Scuro") })
            theme.Items.Add(new ComboBoxItem { Content = L.T(label), Tag = k, IsSelected = s.Theme == k });
        theme.SelectionChanged += (_, _) =>
        {
            if (theme.SelectedItem is ComboBoxItem it) { s.Theme = (string)it.Tag; s.Save(); App.ApplyTheme(s.Theme); }
        };
        _body.Children.Add(Row("Tema", "Chiaro, scuro o automatico come il resto di Windows.", theme));

        var lang = new ComboBox { Width = 180 };
        foreach (var (k, label) in new[] { ("auto", "Automatica"), ("it", "Italiano"), ("en", "English") })
            lang.Items.Add(new ComboBoxItem { Content = k == "auto" ? L.T(label) : label, Tag = k, IsSelected = s.Language == k });
        var restart = MakeButton("Riavvia", SymbolRegular.ArrowClockwise24, () =>
        {
            var exe = Environment.ProcessPath;
            if (exe is not null) Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true });
            Application.Current.Shutdown();
            return Task.CompletedTask;
        });
        restart.Margin = new Thickness(8, 0, 0, 0);
        restart.Visibility = Visibility.Collapsed;
        var langNote = new TextBlock
        {
            Style = (Style)Application.Current.FindResource("Desc"), Visibility = Visibility.Collapsed, Margin = new Thickness(2, 0, 0, 4),
            Text = "Riavvia Snello per cambiare lingua. / Restart Snello to change the language.",
        };
        lang.SelectionChanged += (_, _) =>
        {
            if (lang.SelectedItem is not ComboBoxItem it) return;
            s.Language = (string)it.Tag; s.Save();
            var wantEn = s.Language switch { "en" => true, "it" => false, _ => L.SystemIsEnglish };
            restart.Visibility = langNote.Visibility = wantEn != L.English ? Visibility.Visible : Visibility.Collapsed;
        };
        _body.Children.Add(Row("Lingua / Language", "Automatica segue la lingua di Windows. Il cambio vale dal prossimo avvio.",
            new StackPanel { Orientation = Orientation.Horizontal, Children = { lang, restart } }));
        _body.Children.Add(langNote);

        _body.Children.Add(Section("Informazioni"));
        _body.Children.Add(ButtonRow("Registro attività e backup",
            L.F("Ogni modifica viene annotata in {0}. I valori originali per il ripristino sono in backup.json nella stessa cartella.", Log.FilePath),
            "Apri cartella", SymbolRegular.FolderOpen24, () =>
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{Log.Dir}\"") { UseShellExecute = true });
                return Task.CompletedTask;
            }));
        _body.Children.Add(new TextBlock
        {
            Style = (Style)Application.Current.FindResource("Desc"), Margin = new Thickness(2, 10, 0, 0),
            Text = L.F("Snello {0} · amministratore: {1} · .NET {2}", typeof(SettingsPage).Assembly.GetName().Version?.ToString(3), L.T(Sys.IsAdmin ? "sì" : "no"), Environment.Version),
        });
        _body.Children.Add(_info);
    }

    void Show(bool ok, string msg)
    {
        _info.Severity = ok ? InfoBarSeverity.Success : InfoBarSeverity.Error;
        _info.Title = L.T(ok ? "Fatto" : "Errore");
        _info.Message = msg;
        _info.IsOpen = true;
    }

    static TextBlock Section(string t) => new() { Text = L.T(t), Style = (Style)Application.Current.FindResource("Section") };

    static Border Row(string title, string desc, FrameworkElement control)
    {
        var c = new Border { Padding = new Thickness(16, 12, 16, 12), CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 0, 4) }
            .WithRes(Border.BackgroundProperty, "CardBackgroundFillColorDefaultBrush").WithRes(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var sp = new StackPanel { Margin = new Thickness(0, 0, 16, 0) };
        sp.Children.Add(new TextBlock { Text = L.T(title), FontWeight = FontWeights.SemiBold, FontSize = 14 }.WithRes(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush"));
        sp.Children.Add(new TextBlock { Text = L.T(desc), Style = (Style)Application.Current.FindResource("Desc") });
        g.Children.Add(sp);
        control.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(control, 1);
        g.Children.Add(control);
        c.Child = g;
        return c;
    }

    static Border ToggleRow(string title, string desc, bool value, Action<bool> set)
    {
        var t = new ToggleSwitch { IsChecked = value };
        t.Click += (_, _) => set(t.IsChecked == true);
        return Row(title, desc, t);
    }

    static Button MakeButton(string text, SymbolRegular icon, Func<Task> act)
    {
        var b = new Button { Content = L.T(text), Icon = new SymbolIcon(icon), Margin = new Thickness(0, 0, 6, 0) };
        b.Click += async (_, _) => { b.IsEnabled = false; try { await act(); } finally { b.IsEnabled = true; } };
        return b;
    }

    static Border ButtonRow(string title, string desc, string btn, SymbolRegular icon, Func<Task> act)
    {
        var b = new Button { Content = L.T(btn), Icon = new SymbolIcon(icon) };
        b.Click += async (_, _) => { b.IsEnabled = false; try { await act(); } finally { b.IsEnabled = true; } };
        return Row(title, desc, b);
    }
}
