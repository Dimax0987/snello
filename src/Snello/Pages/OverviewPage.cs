using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Microsoft.Win32;
using Snello.Core;
using Snello.Ui;
using Wpf.Ui.Controls;
using Button = Wpf.Ui.Controls.Button;
using TextBlock = System.Windows.Controls.TextBlock;

namespace Snello.Pages;

/// <summary>
/// Panoramica: all'apertura controlla cosa è già stato fatto sul PC (anche a mano o con altri programmi)
/// e lo riassume per sezione.
/// </summary>
public sealed class OverviewPage : Page, ILoadablePage
{
    public Task Loading { get; }
    readonly StackPanel _body = new();

    public OverviewPage()
    {
        Content = PageShell.Build("Panoramica",
            "Stato attuale del PC. Snello legge le impostazioni reali di Windows: tutto quello che hai già fatto a mano o con altri programmi viene riconosciuto e risulta già attivo.",
            new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(0, 0, 14, 0), Content = _body });
        Loading = LoadAsync();
        SystemState.Changed += async () => await LoadAsync();
    }

    static Border Card() => new Border { Padding = new Thickness(16, 12, 16, 12), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 8, 8) }
        .WithRes(Border.BackgroundProperty, "CardBackgroundFillColorDefaultBrush").WithRes(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");

    async Task LoadAsync()
    {
        _body.Children.Clear();
        _body.Children.Add(new ProgressRing { IsIndeterminate = true, Margin = new Thickness(0, 30, 0, 8) });
        _body.Children.Add(new TextBlock { Text = L.T("Controllo il sistema: app, servizi, privacy, Defender, Windows Update…"), HorizontalAlignment = HorizontalAlignment.Center, Style = (Style)Application.Current.FindResource("Desc") });

        await SystemState.WarmupAsync();
        var data = await Task.Run(() =>
        {
            var checks = Catalog.All.Select(t => (t, st: t.Check(SystemState.Snapshot))).ToList();
            DefenderStatus? ds = null; string? prof = null; bool low = false;
            try { ds = Defender.GetStatus(); var cur = Defender.Read(); prof = Defender.MatchProfile(cur); low = Defender.LowImpactActive(cur); } catch { }
            var wu = WindowsUpdate.GetState();
            return (checks, ds, prof, low, wu, Info: SysInfo.Read());
        });

        _body.Children.Clear();
        if (!Sys.IsAdmin)
            _body.Children.Add(new InfoBar { IsOpen = true, IsClosable = false, Severity = InfoBarSeverity.Warning, Title = L.T("Snello non è avviato come amministratore"), Message = L.T("Puoi guardare, ma per modificare il sistema serve avviarlo come amministratore."), Margin = new Thickness(0, 0, 0, 8) });

        // ── primo avvio: cosa era già stato fatto ──
        var byHand = data.checks.Where(c => c.st == TweakState.Applied && !BackupStore.Instance.AppliedBySnello.Contains(c.t.Id)).ToList();
        var first = !AppSettings.Current.FirstRunDone;
        if (byHand.Count > 0)
        {
            var groups = byHand.GroupBy(c => c.t.Category switch { "privacy" => "Privacy", "debloat" => "Debloat", "services" => "Servizi", _ => "Windows Update" })
                .Select(g => $"{L.T(g.Key)}: {g.Count()}");
            _body.Children.Add(new InfoBar
            {
                IsOpen = true, IsClosable = true, Severity = InfoBarSeverity.Informational, Margin = new Thickness(0, 0, 0, 8),
                Title = L.T(first ? "Primo controllo completato" : "Modifiche già presenti"),
                Message = L.F("{0} modifiche risultano già attive senza essere state fatte da Snello (a mano o con altri programmi), e i relativi interruttori sono già accesi. ", byHand.Count) + string.Join(" · ", groups),
            });
        }
        if (first) { AppSettings.Current.FirstRunDone = true; try { AppSettings.Current.Save(); } catch { } }

        // ── sistema ──
        _body.Children.Add(new TextBlock { Text = L.T("Questo PC"), Style = (Style)Application.Current.FindResource("Section") });
        var sys = new UniformGrid { Columns = 4 };
        sys.Children.Add(Tile("Windows", data.Info.Os, data.Info.Build, Brushes2.Blue, null));
        sys.Children.Add(Tile("Processore", data.Info.Cpu, L.F("{0} thread", Environment.ProcessorCount), Brushes2.Blue, null));
        sys.Children.Add(Tile("Memoria", $"{data.Info.RamUsedGb:0.0} / {data.Info.RamTotalGb:0.0} GB", L.F("{0:P0} in uso · {1} processi", data.Info.RamUsedGb / Math.Max(0.1, data.Info.RamTotalGb), data.Info.Processes), Brushes2.Blue, null));
        sys.Children.Add(Tile("Disco di sistema", L.F("{0:0.0} GB liberi", data.Info.DiskFreeGb), L.F("su {0:0} GB", data.Info.DiskTotalGb), data.Info.DiskFreeGb < 15 ? Brushes2.Yellow : Brushes2.Blue, null));
        _body.Children.Add(sys);

        // ── sezioni ──
        _body.Children.Add(new TextBlock { Text = L.T("Stato delle sezioni"), Style = (Style)Application.Current.FindResource("Section") });
        var grid = new UniformGrid { Columns = 3 };
        string Count(string cat)
        {
            var l = data.checks.Where(c => c.t.Category == cat && c.st != TweakState.NotPresent).ToList();
            return L.F("{0} di {1} attive", l.Count(c => c.st == TweakState.Applied), l.Count);
        }
        Brush Col(string cat)
        {
            var l = data.checks.Where(c => c.t.Category == cat && c.st != TweakState.NotPresent).ToList();
            var r = l.Count == 0 ? 1 : (double)l.Count(c => c.st == TweakState.Applied) / l.Count;
            return r > 0.7 ? Brushes2.Green : r > 0.3 ? Brushes2.Yellow : Brushes2.Gray;
        }
        if (data.ds is { Available: true } ds)
            grid.Children.Add(Tile("Defender", ds.RealTime ? "Protezione attiva" : "Protezione SPENTA",
                L.F("Profilo: {0} · consumo minimo: {1}", L.T(data.prof ?? "personalizzato"), L.T(data.low ? "sì" : "no")), ds.RealTime ? Brushes2.Green : Brushes2.Red, typeof(DefenderPage)));
        else
            grid.Children.Add(Tile("Defender", "Non leggibile", "Avvia come amministratore", Brushes2.Gray, typeof(DefenderPage)));
        grid.Children.Add(Tile("Windows Update", data.wu switch { WuState.On => "Acceso", WuState.Off => "Spento", _ => "Parziale" },
            data.wu == WuState.Off ? "Nessun aggiornamento in background" : "Aggiornamenti automatici", data.wu == WuState.Off ? Brushes2.Blue : Brushes2.Green, typeof(UpdatePage)));
        grid.Children.Add(Tile("Debloat", Count("debloat"), "App, componenti, funzionalità", Col("debloat"), typeof(DebloatPage)));
        grid.Children.Add(Tile("Servizi", Count("services"), "Servizi inutili disattivati", Col("services"), typeof(ServicesPage)));
        grid.Children.Add(Tile("Privacy", Count("privacy"), "Telemetria, pubblicità, cronologia", Col("privacy"), typeof(PrivacyPage)));
        grid.Children.Add(Tile("Pulizia", "Analizza", "File temporanei, cache, sistema", Brushes2.Gray, typeof(CleanerPage)));
        _body.Children.Add(grid);

        var refresh = new Button { Content = L.T("Ricontrolla tutto"), Icon = new SymbolIcon(SymbolRegular.ArrowClockwise24), Margin = new Thickness(0, 8, 0, 0) };
        refresh.Click += async (_, _) => { SystemState.Invalidate(); await LoadAsync(); };
        _body.Children.Add(refresh);
    }

    static Border Tile(string title, string value, string sub, Brush color, Type? page)
    {
        title = L.T(title); value = L.T(value); sub = L.T(sub);
        var c = Card();
        var sp = new StackPanel();
        sp.Children.Add(new TextBlock { Text = title, FontSize = 12, Foreground = Brushes2.Gray });
        sp.Children.Add(new TextBlock { Text = value, FontSize = 18, FontWeight = FontWeights.SemiBold, Foreground = color, Margin = new Thickness(0, 2, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis });
        sp.Children.Add(new TextBlock { Text = sub, FontSize = 12, Foreground = Brushes2.Gray, TextTrimming = TextTrimming.CharacterEllipsis });
        c.Child = sp;
        if (page is not null)
        {
            c.Cursor = System.Windows.Input.Cursors.Hand;
            c.ToolTip = L.F("Apri {0}", title);
            c.MouseLeftButtonUp += (_, _) => MainWindow.Instance?.NavigateTo(page);
        }
        return c;
    }
}

public sealed record SysInfo(string Os, string Build, string Cpu, double RamUsedGb, double RamTotalGb, int Processes, double DiskFreeGb, double DiskTotalGb)
{
    public static SysInfo Read()
    {
        string Reg(string name) => RegAction.Read(@"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion", name)?.ToString() ?? "";
        var build = int.TryParse(Reg("CurrentBuildNumber"), out var b) ? b : 0;
        var name = Reg("ProductName").Replace("Windows 10", build >= 22000 ? "Windows 11" : "Windows 10");
        var cpu = RegAction.Read(@"HKLM\HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString")?.ToString()?.Trim() ?? "?";
        var ms = new MemStatus();
        GlobalMemoryStatusEx(ms);
        var drive = new System.IO.DriveInfo(System.IO.Path.GetPathRoot(Environment.SystemDirectory)!);
        return new(name, $"{Reg("DisplayVersion")} · build {build}.{Reg("UBR")}", cpu,
            (ms.ullTotalPhys - ms.ullAvailPhys) / 1073741824.0, ms.ullTotalPhys / 1073741824.0,
            System.Diagnostics.Process.GetProcesses().Length,
            drive.AvailableFreeSpace / 1073741824.0, drive.TotalSize / 1073741824.0);
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    sealed class MemStatus
    {
        public uint dwLength = 64; public uint dwMemoryLoad; public ulong ullTotalPhys; public ulong ullAvailPhys;
        public ulong ullTotalPageFile; public ulong ullAvailPageFile; public ulong ullTotalVirtual; public ulong ullAvailVirtual; public ulong ullAvailExtendedVirtual;
    }
    [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx([System.Runtime.InteropServices.In, System.Runtime.InteropServices.Out] MemStatus m);
}
