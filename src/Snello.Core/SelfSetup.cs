using System.Diagnostics;

namespace Snello.Core;

/// <summary>
/// Al primo avvio come amministratore Snello si prepara a lavorare senza interruzioni:
/// - un'attività pianificata con privilegi elevati, così il collegamento del menu Start lo apre senza la richiesta UAC;
/// - un'esclusione ASR per la sua cartella, così le regole di Defender più severe non lo bloccano.
/// Non tocca la Protezione dalle manomissioni né altre protezioni di Windows.
/// </summary>
public static class SelfSetup
{
    public const string TaskName = @"Snello\Avvia Snello";

    public static void Ensure()
    {
        if (!Sys.IsAdmin) return;
        var exe = Environment.ProcessPath;
        if (exe is null || !exe.EndsWith("Snello.exe", StringComparison.OrdinalIgnoreCase)) return;
        try { EnsureTask(exe); } catch (Exception ex) { Log.Warn("SelfSetup attività: " + ex.Message); }
        try { EnsureAsrExclusion(Path.GetDirectoryName(exe)!); } catch (Exception ex) { Log.Warn("SelfSetup ASR: " + ex.Message); }
    }

    static void EnsureTask(string exe)
    {
        var user = $@"{Environment.UserDomainName}\{Environment.UserName}";
        var q = Sys.Run("schtasks.exe", $"/Query /TN \"{TaskName}\" /XML", 30_000, System.Text.Encoding.Default);
        if (!(q.Ok && q.Out.Contains(exe, StringComparison.OrdinalIgnoreCase) && q.Out.Contains(Environment.UserName, StringComparison.OrdinalIgnoreCase)))
        {
            var r = Sys.Run("schtasks.exe",
                $"/Create /TN \"{TaskName}\" /TR \"\\\"{exe}\\\"\" /SC ONCE /ST 00:00 /SD 01/01/2000 /RL HIGHEST /IT /RU \"{user}\" /F",
                30_000, System.Text.Encoding.Default);
            if (!r.Ok) { Log.Warn("attività di avvio non creata: " + r); return; }
            Log.Info("Creata l'attività di avvio senza UAC per " + user);
        }
        // collegamenti (menu Start e desktop) che passano dall'attività
        var shell = Type.GetTypeFromProgID("WScript.Shell");
        if (shell is null) return;
        dynamic ws = Activator.CreateInstance(shell)!;
        // se c'è il collegamento comune (per tutti gli utenti) aggiorno quello, altrimenti ne creo uno per l'utente
        var common = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), "Snello.lnk");
        var lnkPath = File.Exists(common) ? common : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Snello.lnk");
        {
            dynamic l = ws.CreateShortcut(lnkPath);
            l.TargetPath = Path.Combine(Sys.System32, "schtasks.exe");
            l.Arguments = $"/Run /TN \"{TaskName}\"";
            l.IconLocation = exe + ",0";
            l.WindowStyle = 7; // ridotto a icona: niente finestra nera
            l.Description = "Snello - Windows leggero (si apre senza richiesta UAC)";
            l.Save();
        }
    }

    static void EnsureAsrExclusion(string folder)
    {
        var r = Sys.Ps("(Get-MpPreference).AttackSurfaceReductionOnlyExclusions", 60_000);
        if (r.Out.Contains(folder, StringComparison.OrdinalIgnoreCase)) return;
        var a = Sys.Ps($"Add-MpPreference -AttackSurfaceReductionOnlyExclusions '{folder.Replace("'", "''")}'; 'ok'", 60_000);
        Log.Info(a.Ok ? "Esclusione ASR aggiunta per " + folder : "Esclusione ASR non aggiunta: " + a.Err.Trim());
    }
}
