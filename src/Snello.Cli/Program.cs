using System.Text;
using Snello.Core;

Console.OutputEncoding = Encoding.UTF8;
if (args.Length == 0)
{
    Console.WriteLine("""
snello-cli check [categoria]        stato di tutte le modifiche (privacy|debloat|services|wu)
snello-cli apply <id> | revert <id>
snello-cli dups                     controlla Id duplicati nel catalogo
snello-cli defender status|read|profile <nome>|lowimpact|exclusions|threats
snello-cli wu state|off|on
snello-cli cleaner|startup|uninstall ...  (moduli)
""");
    return 0;
}

var cmd = args[0].ToLowerInvariant();
var rest = args.Skip(1).ToArray();
Console.WriteLine($"[admin={Sys.IsAdmin}]");

switch (cmd)
{
    case "check":
    {
        var snap = new SystemSnapshot();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        snap.Warmup();
        Console.WriteLine($"warmup {sw.ElapsedMilliseconds} ms");
        var list = Catalog.All.Where(t => rest.Length == 0 || t.Category == rest[0]).ToList();
        var counts = new Dictionary<TweakState, int>();
        foreach (var t in list)
        {
            var st = t.Check(snap);
            counts[st] = counts.GetValueOrDefault(st) + 1;
            var by = BackupStore.Instance.AppliedBySnello.Contains(t.Id) ? "snello" : "";
            Console.WriteLine($"{st,-11} {t.Category,-9} {t.Id,-26} {t.Title} {by}");
        }
        Console.WriteLine($"totale {list.Count} in {sw.ElapsedMilliseconds} ms: " + string.Join(", ", counts.Select(kv => $"{kv.Key}={kv.Value}")));
        return 0;
    }
    case "selftest":
    {
        // Ciclo applica → verifica → ripristina → verifica, solo su modifiche reversibili (registro, servizi, attività).
        var skip = new HashSet<string>(rest);
        var snap = new SystemSnapshot();
        int ok = 0, fail = 0;
        foreach (var t in Catalog.All.Where(t => t.Actions.All(a => a is RegAction or ServiceAction or TaskAction) && !skip.Contains(t.Id)))
        {
            var before = t.Check(snap);
            if (before is TweakState.Applied or TweakState.NotPresent) { Console.WriteLine($"SKIP  {t.Id} già {before}"); continue; }
            var wasMine = BackupStore.Instance.AppliedBySnello.Contains(t.Id);
            string err = "";
            try { t.Apply(snap); } catch (Exception ex) { err = "apply: " + ex.Message; }
            snap.Invalidate();
            var mid = t.Check(snap);
            try { t.Revert(snap); } catch (Exception ex) { err += " revert: " + ex.Message; }
            snap.Invalidate();
            var after = t.Check(snap);
            var good = mid == TweakState.Applied && after == before && err == "";
            if (good) ok++; else fail++;
            Console.WriteLine($"{(good ? "OK  " : "FAIL")}  {t.Id,-26} prima={before} applicato={mid} ripristinato={after} {err}");
            if (!good && mid != TweakState.Applied)
                foreach (var a in t.Actions) Console.WriteLine($"        {a.Describe()} → {a.IsApplied(snap)}");
        }
        Console.WriteLine($"selftest: ok={ok} fail={fail}");
        return fail;
    }
    case "profile":
    {
        // profile <categoria> <profilo>: applica tutte le modifiche del profilo e verifica
        var cat = rest[0]; var prof = rest[1];
        var snap = new SystemSnapshot();
        snap.Warmup();
        int ok = 0, fail = 0;
        foreach (var t in Catalog.All.Where(t => t.Category == cat && t.Profiles.Contains(prof)))
        {
            var before = t.Check(snap);
            if (before is TweakState.Applied or TweakState.NotPresent) { Console.WriteLine($"GIÀ   {t.Id} {before}"); continue; }
            string err = "";
            var sw = System.Diagnostics.Stopwatch.StartNew();
            try { t.Apply(snap); } catch (Exception ex) { err = ex.Message; }
            snap.Invalidate();
            var after = t.Check(snap);
            var good = after == TweakState.Applied && err == "";
            if (good) ok++; else fail++;
            Console.WriteLine($"{(good ? "OK  " : "FAIL")}  {t.Id,-26} {before} → {after} ({sw.ElapsedMilliseconds} ms) {err}");
            if (!good) foreach (var a in t.Actions) Console.WriteLine($"        {a.Describe()} → {a.IsApplied(snap)}");
        }
        Console.WriteLine($"profilo {cat}/{prof}: ok={ok} fail={fail}");
        return fail;
    }
    case "revertall":
    {
        var snap = new SystemSnapshot();
        int ok = 0, fail = 0;
        foreach (var id in BackupStore.Instance.AppliedBySnello.ToList())
        {
            var t = Catalog.Find(id); if (t is null) continue;
            try { t.Revert(snap); snap.Invalidate(); var st = t.Check(snap); Console.WriteLine($"{id}: {st}"); ok++; }
            catch (Exception ex) { Console.WriteLine($"FAIL {id}: {ex.Message}"); fail++; }
        }
        Console.WriteLine($"revertall ok={ok} fail={fail}");
        return fail;
    }
    case "import":
    {
        var c = SnelloConfig.Load(rest[0]);
        var errs = rest.Contains("--user") ? c.ApplyUserOnly()
                 : rest.Contains("--default-user") ? c.ApplyDefaultUser()
                 : c.Apply(new Progress<string>(Console.WriteLine));
        Console.WriteLine(errs.Count == 0 ? "import ok" : "ERRORI:\n" + string.Join("\n", errs));
        return errs.Count;
    }
    case "export":
    {
        var c = SnelloConfig.Capture();
        c.Save(rest[0]);
        Console.WriteLine($"esportato: {c.Tweaks.Count} modifiche, {c.Defender.Count} Defender, WU {c.WindowsUpdate}");
        return 0;
    }
    case "ram":
    {
        // ram [stato] | purge [delicato] | flush | auto | config --interval N --cache-gb X --free-pct Y --mode delicato|completo --idle|--sempre | off
        var sub = rest.FirstOrDefault() ?? "stato";
        string Show(MemoryCache.Stats s) => $"totale {Sys.FormatSize(s.Total)} | in uso {Sys.FormatSize(s.InUse)} | compressa {Sys.FormatSize(s.Compressed)} | cache {Sys.FormatSize(s.Standby)} (bassa priorità {Sys.FormatSize(s.StandbyLow)}) | modificata {Sys.FormatSize(s.Modified)} | libera {Sys.FormatSize(s.Free)} ({s.FreePercent:0}% disponibile)";
        switch (sub)
        {
            case "stato": Console.WriteLine(Show(MemoryCache.Read())); break;
            case "purge":
                var m = rest.Contains("delicato") ? PurgeMode.Delicate : PurgeMode.Full;
                Console.WriteLine("prima: " + Show(MemoryCache.Read()));
                Console.WriteLine($"liberati {Sys.FormatSize(MemoryCache.Purge(m))}");
                Console.WriteLine("dopo:  " + Show(MemoryCache.Read()));
                break;
            case "flush": Console.WriteLine($"scritti su disco {Sys.FormatSize(MemoryCache.FlushModified())}"); break;
            case "auto": Console.WriteLine(MemorySettings.RunAuto()); break;
            case "off": { var s = MemorySettings.Load(); s.Enabled = false; s.Save(Environment.ProcessPath!); Console.WriteLine("spento"); break; }
            case "config":
            {
                var s = MemorySettings.Load(); s.Enabled = true;
                string? Arg(string n) { var i = Array.IndexOf(rest, n); return i >= 0 && i + 1 < rest.Length ? rest[i + 1] : null; }
                if (Arg("--interval") is { } iv) s.IntervalMinutes = int.Parse(iv);
                if (Arg("--cache-gb") is { } cg) { s.UseCacheLimit = true; s.CacheLimitGb = double.Parse(cg, System.Globalization.CultureInfo.InvariantCulture); }
                if (Arg("--free-pct") is { } fp) { s.UseFreeLimit = true; s.FreeLimitPercent = int.Parse(fp); }
                if (Arg("--mode") is { } md) s.Mode = md.StartsWith("compl") ? PurgeMode.Full : PurgeMode.Delicate;
                if (rest.Contains("--idle")) s.OnlyWhenIdle = true;
                if (rest.Contains("--sempre")) s.OnlyWhenIdle = false;
                s.Save(Environment.ProcessPath!);
                Console.WriteLine($"acceso: ogni {s.IntervalMinutes} min, {s.Describe()}");
                break;
            }
        }
        return 0;
    }
    case "detail":
    {
        var snap = new SystemSnapshot();
        foreach (var id in rest)
        {
            var t = Catalog.Find(id)!;
            Console.WriteLine($"{t.Id}: {t.Check(snap)}");
            foreach (var a in t.Actions) Console.WriteLine($"   {a.IsApplied(snap)}  {a.Describe()}");
        }
        return 0;
    }
    case "dups":
    {
        var d = Catalog.All.GroupBy(t => t.Id).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        Console.WriteLine(d.Count == 0 ? "nessun duplicato" : "DUPLICATI: " + string.Join(", ", d));
        var noProf = Catalog.All.Where(t => t.Profiles is null).Select(t => t.Id).ToList();
        Console.WriteLine(noProf.Count == 0 ? "profili ok" : "PROFILI NULL: " + string.Join(", ", noProf));
        return d.Count;
    }
    case "apply":
    case "revert":
    {
        var t = Catalog.Find(rest[0]) ?? throw new ArgumentException("id sconosciuto " + rest[0]);
        var snap = new SystemSnapshot();
        Console.WriteLine($"prima: {t.Check(snap)}");
        try { if (cmd == "apply") t.Apply(snap); else t.Revert(snap); }
        catch (Exception ex) { Console.WriteLine("ERRORE: " + ex.Message); }
        snap.Invalidate();
        Console.WriteLine($"dopo:  {t.Check(snap)}");
        return 0;
    }
    case "defender":
    {
        switch (rest.FirstOrDefault())
        {
            case "status": Console.WriteLine(Defender.GetStatus()); break;
            case "read":
                var v = Defender.Read();
                foreach (var s in Defender.Settings) Console.WriteLine($"{s.Id,-14} {s.Param,-36} = {v.GetValueOrDefault(s.Id)}");
                Console.WriteLine("profilo: " + (Defender.MatchProfile(v) ?? "personalizzato") + "  consumo minimo: " + Defender.LowImpactActive(v));
                break;
            case "profile":
                var name = string.Join(" ", rest.Skip(1));
                var rej = Defender.Apply(Defender.Profiles[name].ToDictionary(kv => kv.Key, kv => kv.Value));
                Console.WriteLine(rej.Count == 0 ? "applicato tutto" : "RIFIUTATE: " + string.Join(", ", rej));
                break;
            case "selftest":
            {
                // prova le funzioni di Defender non ancora verificate, rimettendo tutto com'era
                var dir = Path.Combine(Path.GetTempPath(), "SnelloDefTest");
                Directory.CreateDirectory(dir);
                Defender.AddExclusion(Defender.ExclusionType.Path, dir);
                Console.WriteLine("esclusione aggiunta: " + Defender.GetExclusions().Any(e => e.value.TrimEnd('\\').Equals(dir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)));
                Defender.RemoveExclusion(Defender.ExclusionType.Path, dir);
                Console.WriteLine("esclusione rimossa: " + !Defender.GetExclusions().Any(e => e.value.TrimEnd('\\').Equals(dir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)));
                Directory.Delete(dir);
                Defender.AddExclusion(Defender.ExclusionType.Process, "snellotest.exe");
                Console.WriteLine("esclusione processo: " + Defender.GetExclusions().Any(e => e.value == "snellotest.exe"));
                Defender.RemoveExclusion(Defender.ExclusionType.Process, "snellotest.exe");
                var before = Defender.SummaryNotificationsOff;
                Defender.SummaryNotificationsOff = !before;
                Console.WriteLine($"notifiche: {before} → {Defender.SummaryNotificationsOff}");
                Defender.SummaryNotificationsOff = before;
                Console.WriteLine($"notifiche ripristinate: {Defender.SummaryNotificationsOff == before}");
                var st0 = Defender.GetStatus();
                var up = Defender.UpdateSignatures();
                var st1 = Defender.GetStatus();
                Console.WriteLine($"aggiorna definizioni: ok={up.Ok} {st0.SignatureVersion} → {st1.SignatureVersion} ({st1.SignaturesUpdated})");
                Console.WriteLine($"cronologia minacce: {Defender.Threats().Count} voci");
                var sw = System.Diagnostics.Stopwatch.StartNew();
                var qs = Defender.QuickScan();
                var st2 = Defender.GetStatus();
                Console.WriteLine($"scansione rapida: ok={qs.Ok} in {sw.Elapsed.TotalSeconds:0} s, età ultima rapida = {st2.QuickScanAgeDays} giorni {qs.Err.Trim()}");
                break;
            }
            case "set":
                var kvs = rest.Skip(1).Select(a => a.Split('=')).ToDictionary(p => p[0], p => (object)(int.TryParse(p[1], out var n) ? n : bool.Parse(p[1])));
                var rj = Defender.Apply(kvs);
                Console.WriteLine(rj.Count == 0 ? "applicato tutto" : "RIFIUTATE: " + string.Join(", ", rj));
                break;
            case "lowimpact":
                var rej2 = Defender.Apply(Defender.LowImpact);
                Console.WriteLine(rej2.Count == 0 ? "applicato tutto" : "RIFIUTATE: " + string.Join(", ", rej2));
                break;
            case "exclusions": foreach (var e in Defender.GetExclusions()) Console.WriteLine(e); Console.WriteLine("suggerite: " + string.Join(" | ", Defender.SuggestedExclusions().Select(x => x.path))); break;
            case "threats": foreach (var t in Defender.Threats()) Console.WriteLine(t); break;
        }
        return 0;
    }
    case "wu":
    {
        switch (rest.FirstOrDefault())
        {
            case "off": Console.WriteLine("problemi: " + string.Join(", ", WindowsUpdate.TurnOff())); break;
            case "on": Console.WriteLine("problemi: " + string.Join(", ", WindowsUpdate.TurnOn())); break;
        }
        Console.WriteLine(WindowsUpdate.GetState() + " — " + WindowsUpdate.StateText(WindowsUpdate.GetState()));
        foreach (var s in WindowsUpdate.ServiceDetails()) Console.WriteLine($"  {s.Name,-14} start={s.Start}");
        Console.WriteLine("  attività definizioni Defender: " + WindowsUpdate.SignatureTaskPresent());
        return 0;
    }
    default:
    {
        // moduli: CleanerCli, StartupCli, UninstallCli
        var typeName = char.ToUpper(cmd[0]) + cmd[1..] + "Cli";
        var type = typeof(Program).Assembly.GetTypes().FirstOrDefault(t => t.Name == typeName);
        if (type is null) { Console.WriteLine("comando sconosciuto"); return 1; }
        return (int)type.GetMethod("Run")!.Invoke(null, [rest])!;
    }
}
