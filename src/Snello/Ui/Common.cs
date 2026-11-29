using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Snello.Core;

namespace Snello.Ui;

public abstract class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    protected void Raise([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new(name));
    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value; Raise(name); return true;
    }
}

public sealed class Relay(Action<object?> run, Func<object?, bool>? can = null) : ICommand
{
    public event EventHandler? CanExecuteChanged { add => CommandManager.RequerySuggested += value; remove => CommandManager.RequerySuggested -= value; }
    public bool CanExecute(object? p) => can?.Invoke(p) ?? true;
    public void Execute(object? p) => run(p);
}

/// <summary>Pagine che caricano dati in background (usato anche dai test con screenshot).</summary>
public interface ILoadablePage { Task Loading { get; } }

public static class Brushes2
{
    static Brush B(byte r, byte g, byte b, byte a = 255) { var x = new SolidColorBrush(Color.FromArgb(a, r, g, b)); x.Freeze(); return x; }
    public static readonly Brush Green = B(0x2E, 0xA0, 0x43);
    public static readonly Brush GreenBg = B(0x2E, 0xA0, 0x43, 0x30);
    public static readonly Brush Yellow = B(0xC8, 0x8A, 0x04);
    public static readonly Brush YellowBg = B(0xE0, 0xA0, 0x10, 0x30);
    public static readonly Brush Red = B(0xD1, 0x34, 0x38);
    public static readonly Brush RedBg = B(0xD1, 0x34, 0x38, 0x30);
    public static readonly Brush Blue = B(0x35, 0x8F, 0xE0);
    public static readonly Brush BlueBg = B(0x35, 0x8F, 0xE0, 0x30);
    public static readonly Brush Gray = B(0x8A, 0x8A, 0x8A);
    public static readonly Brush GrayBg = B(0x8A, 0x8A, 0x8A, 0x28);

    public static (string text, Brush fg, Brush bg) RiskPill(Risk r) => r switch
    {
        Risk.Safe => (L.T("Sicuro"), Green, GreenBg),
        Risk.Caution => (L.T("Attenzione"), Yellow, YellowBg),
        _ => (L.T("Rischioso"), Red, RedBg),
    };
}

/// <summary>Stato condiviso della scansione, così tutte le pagine leggono lo stesso sistema.</summary>
public static class SystemState
{
    public static SystemSnapshot Snapshot { get; } = new();
    static Task? _warm;
    public static Task WarmupAsync() => _warm ??= Task.Run(Snapshot.Warmup);
    public static void Invalidate() { Snapshot.Invalidate(); _warm = null; }
    public static event Action? Changed;
    public static void NotifyChanged() => Application.Current.Dispatcher.BeginInvoke(() => Changed?.Invoke());
}

// ───────────────────────── ViewModel di una modifica ─────────────────────────

public sealed class TweakVm : Observable
{
    public Tweak T { get; }
    public TweakVm(Tweak t) { T = t; }

    public string Title => L.T(T.Title);
    public string Description => L.T(T.Description);
    public string Group => L.T(T.Group);
    public string? Warning => L.T(T.Warning);
    public bool HasWarning => !string.IsNullOrEmpty(T.Warning);
    public string RiskText => Brushes2.RiskPill(T.Risk).text;
    public Brush RiskFg => Brushes2.RiskPill(T.Risk).fg;
    public Brush RiskBg => Brushes2.RiskPill(T.Risk).bg;
    public string Extra => string.Join(" · ", new[]
    {
        T.NeedsReboot ? L.T("Richiede riavvio") : null,
        !T.CanRevert ? L.T("Per ripristinare: reinstalla con winget o dallo Store") : null,
    }.Where(x => x is not null));
    public bool HasExtra => Extra.Length > 0;

    TweakState _state = TweakState.Unknown;
    public TweakState State
    {
        get => _state;
        set
        {
            if (!Set(ref _state, value)) return;
            _desired = IsOn;
            Raise(nameof(Desired)); Raise(nameof(IsOn)); Raise(nameof(StateText)); Raise(nameof(StateFg)); Raise(nameof(StateBg));
            Raise(nameof(CanToggle)); Raise(nameof(Pending));
        }
    }

    public bool IsOn => State is TweakState.Applied or TweakState.NotPresent;
    public bool BySnello => BackupStore.Instance.AppliedBySnello.Contains(T.Id);

    bool _desired;
    public bool Desired
    {
        get => _desired;
        set { if (Set(ref _desired, value)) { Raise(nameof(Pending)); PendingChanged?.Invoke(); } }
    }
    public event Action? PendingChanged;

    public bool Pending => CanToggle && Desired != IsOn;
    public bool CanToggle => State is TweakState.Applied or TweakState.NotApplied or TweakState.Partial
                             && !(State == TweakState.Applied && !T.CanRevert);

    public string StateText => L.T(State switch
    {
        TweakState.Applied when BySnello => "Attivo (applicato da Snello)",
        TweakState.Applied => "Già attivo: fatto a mano o da un altro programma",
        TweakState.NotApplied => "Non attivo",
        TweakState.Partial => "Parziale: alcune parti sono già attive",
        TweakState.NotPresent => "Non presente su questo PC: niente da fare",
        _ => "Controllo in corso…",
    });
    public Brush StateFg => State switch
    {
        TweakState.Applied => Brushes2.Green,
        TweakState.Partial => Brushes2.Yellow,
        TweakState.NotPresent => Brushes2.Blue,
        _ => Brushes2.Gray,
    };
    public Brush StateBg => State switch
    {
        TweakState.Applied => Brushes2.GreenBg,
        TweakState.Partial => Brushes2.YellowBg,
        TweakState.NotPresent => Brushes2.BlueBg,
        _ => Brushes2.GrayBg,
    };

    public void RefreshFromSystem(SystemSnapshot s) => State = T.Check(s);
    public void ForceRaise() { Raise(nameof(StateText)); Raise(nameof(Pending)); }
}

public static class TweakRunner
{
    /// <summary>Applica/ripristina le modifiche in sospeso. Restituisce (riusciti, errori, serve riavvio).</summary>
    public static async Task<(int ok, List<string> errors, bool reboot)> RunAsync(IReadOnlyList<TweakVm> pending, IProgress<string> progress, string what)
    {
        var errors = new List<string>();
        int ok = 0; bool reboot = false;
        await Task.Run(() =>
        {
            if (AppSettings.Current.CreateRestorePoint && pending.Count > 0)
            {
                progress.Report(L.T("Creo un punto di ripristino del sistema…"));
                var r = Sys.CreateRestorePoint("Snello: " + what);
                if (!r.Ok) Log.Warn("punto di ripristino non creato: " + r.Err.Trim());
            }
            foreach (var vm in pending)
            {
                progress.Report(L.T(vm.Desired ? "Applico: " : "Ripristino: ") + vm.Title);
                try
                {
                    if (vm.Desired) vm.T.Apply(SystemState.Snapshot); else vm.T.Revert(SystemState.Snapshot);
                    ok++;
                    if (vm.T.NeedsReboot) reboot = true;
                }
                catch (Exception ex)
                {
                    Log.Error($"{vm.T.Id}: {ex.Message}");
                    errors.Add($"{vm.Title}: {L.T(ex.Message)}");
                }
            }
            progress.Report(L.T("Ricontrollo lo stato del sistema…"));
            SystemState.Snapshot.Invalidate();
            SystemState.Snapshot.Warmup();
            foreach (var vm in pending)
            {
                var st = vm.T.Check(SystemState.Snapshot);
                Application.Current.Dispatcher.Invoke(() => { vm.State = st; vm.Desired = vm.IsOn; vm.ForceRaise(); });
            }
        });
        SystemState.NotifyChanged();
        return (ok, errors, reboot);
    }
}

public sealed class GroupedList<T>(string key, IEnumerable<T> items) : ObservableCollection<T>(items)
{
    public string Key { get; } = key;
}
