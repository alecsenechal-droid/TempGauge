// TempGauge - mascotte (avatar Memoji anime) dans la zone de notification Windows.
// Elle dit en mots simples si l'ordi va bien, force, chauffe, manque de memoire, ou si le SSD s'use.
// Capteurs via LibreHardwareMonitorLib (pilote PawnIO) + sante du disque selon Windows. C# 5 / .NET Framework 4.8.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using LibreHardwareMonitor.Hardware;

namespace TempGauge
{
    internal sealed class Settings
    {
        public int GreenMax = 70;        // CPU <= : calme
        public int RedMin = 90;          // CPU >= : chaud
        public int CpuAlertC = 95;       // CPU >= pendant 30 s : alerte
        public int CpuBusyPct = 70;      // charge CPU moyenne >= : effort
        public int RamHighPct = 85;      // memoire utilisee >= : trop de choses ouvertes
        public int SsdHotC = 65;         // SSD >= : chaud
        public int SsdAlertC = 70;       // SSD >= : alerte
        public int SsdWearAlertPct = 90; // usure SSD >= : alerte
        public int IdleMinutes = 10;     // sans clavier/souris : dodo
        public int IntervalMs = 2000;
        public int SsdIntervalMs = 10000;

        public static Settings Load(string path)
        {
            var s = new Settings();
            if (!File.Exists(path)) return s;
            foreach (var raw in File.ReadAllLines(path))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line[0] == ';' || line[0] == '#' || line[0] == '[') continue;
                int eq = line.IndexOf('=');
                if (eq < 0) continue;
                string key = line.Substring(0, eq).Trim().ToLowerInvariant();
                string val = line.Substring(eq + 1);
                int sc = val.IndexOf(';'); if (sc >= 0) val = val.Substring(0, sc);
                int v;
                if (!int.TryParse(val.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out v)) continue;
                switch (key)
                {
                    case "greenmax": s.GreenMax = v; break;
                    case "redmin": s.RedMin = v; break;
                    case "cpualertc": s.CpuAlertC = v; break;
                    case "cpubusypct": s.CpuBusyPct = v; break;
                    case "ramhighpct": s.RamHighPct = v; break;
                    case "ssdhotc": s.SsdHotC = v; break;
                    case "ssdalertc": s.SsdAlertC = v; break;
                    case "ssdwearalertpct": s.SsdWearAlertPct = v; break;
                    case "idleminutes": s.IdleMinutes = Math.Max(1, v); break;
                    case "intervalms": s.IntervalMs = Math.Max(500, v); break;
                    case "ssdintervalms": s.SsdIntervalMs = Math.Max(1000, v); break;
                }
            }
            return s;
        }
    }

    // ------------------------------------------------------------------ noms simples des programmes
    internal static class Names
    {
        public static readonly HashSet<string> Browsers = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { "chrome", "msedge", "firefox", "brave", "opera", "opera_gx", "vivaldi", "arc" };

        private static readonly Dictionary<string, string> Known = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "chrome", "Chrome" }, { "msedge", "Edge" }, { "firefox", "Firefox" }, { "brave", "Brave" },
            { "opera", "Opera" }, { "opera_gx", "Opera GX" }, { "vivaldi", "Vivaldi" }, { "arc", "Arc" },
            { "node", "ton projet de programmation" }, { "python", "un script Python" }, { "pythonw", "un script Python" },
            { "java", "un programme Java (ex. Minecraft)" }, { "javaw", "un programme Java (ex. Minecraft)" },
            { "code", "VS Code" }, { "claude", "Claude" }, { "blender", "Blender" }, { "obs64", "OBS (enregistrement)" },
            { "discord", "Discord" }, { "spotify", "Spotify" }, { "steam", "Steam" }, { "steamwebhelper", "Steam" },
            { "teams", "Teams" }, { "ms-teams", "Teams" }, { "outlook", "Outlook" }, { "winword", "Word" }, { "excel", "Excel" },
            { "explorer", "l'Explorateur de fichiers" }, { "msmpeng", "l'antivirus de Windows (il fait un scan)" },
            { "searchindexer", "la recherche Windows (elle range tes fichiers)" },
            { "searchprotocolhost", "la recherche Windows (elle range tes fichiers)" },
            { "tiworker", "les mises à jour Windows" }, { "trustedinstaller", "les mises à jour Windows" },
            { "wuauclt", "les mises à jour Windows" }, { "musnotification", "les mises à jour Windows" },
            { "onedrive", "OneDrive (synchronisation)" }, { "dwm", "l'affichage de Windows" },
            { "audiodg", "le son de Windows" }, { "vmmem", "une machine virtuelle" }, { "vmmemwsl", "Linux (WSL)" },
        };
        private static readonly Dictionary<string, string> Cache = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public static string Friendly(Process p)
        {
            string n = p.ProcessName; string f;
            if (Known.TryGetValue(n, out f)) return f;
            if (Cache.TryGetValue(n, out f)) return f;
            f = n;
            try
            {
                string d = p.MainModule.FileVersionInfo.FileDescription;
                if (!string.IsNullOrWhiteSpace(d) && d.Length <= 40) f = d.Trim();
            }
            catch { }
            Cache[n] = f;
            return f;
        }
    }

    internal sealed class AppUse { public string Name; public string Key; public double Cpu; public long Mem; }

    // ------------------------------------------------------------------ mesures
    internal sealed class Mesures
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct MEMSTATUS { public uint dwLength, dwMemoryLoad; public ulong total, avail, tpf, apf, tv, av, ave; }
        [DllImport("kernel32.dll")] private static extern bool GlobalMemoryStatusEx(ref MEMSTATUS m);
        [StructLayout(LayoutKind.Sequential)] private struct LASTINPUT { public uint cbSize, dwTime; }
        [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LASTINPUT l);

        private readonly Settings _cfg;
        private readonly Computer _pc;
        private IHardware _cpu, _ssd;
        private ISensor _cpuTemp, _cpuLoad, _ssdTemp, _ssdUsed, _ssdSpare, _ssdSpareMin;
        private DateTime _nextSsd = DateTime.MinValue, _nextHealth = DateTime.MinValue, _nextProc = DateTime.MinValue;
        private readonly Dictionary<int, TimeSpan> _lastCpuTime = new Dictionary<int, TimeSpan>();
        private DateTime _lastProcSample = DateTime.MinValue;
        private readonly Queue<float> _loadHist = new Queue<float>();

        public float? CpuTemp, CpuLoad, CpuLoadAvg, SsdTemp, SsdWear, SsdSpare, SsdSpareMin;
        public string SsdName = "SSD", SsdHealth = null; // null = inconnu, "Healthy" / "Warning" / "Unhealthy"
        public int RamPct; public double RamTotalGb;
        public double IdleMin;
        public List<AppUse> Apps = new List<AppUse>();
        public DateTime CpuHotSince = DateTime.MaxValue;

        public Mesures(Settings cfg)
        {
            _cfg = cfg;
            _pc = new Computer { IsCpuEnabled = true, IsStorageEnabled = true };
            try { _pc.Open(); } catch { }
            foreach (var hw in _pc.Hardware)
            {
                if (hw.HardwareType == HardwareType.Cpu && _cpu == null) _cpu = hw;
                if (hw.HardwareType == HardwareType.Storage && _ssd == null) _ssd = hw;
            }
            if (_cpu != null) { _cpu.Update(); PickCpu(); }
            if (_ssd != null) { SsdName = _ssd.Name; _ssd.Update(); PickSsd(); }
        }

        private static ISensor Find(IHardware hw, SensorType t, params string[] names)
        {
            foreach (var n in names)
                foreach (var s in hw.Sensors)
                    if (s.SensorType == t && (n == null || s.Name.Equals(n, StringComparison.OrdinalIgnoreCase))) return s;
            return null;
        }
        private void PickCpu()
        {
            _cpuTemp = Find(_cpu, SensorType.Temperature, "CPU Package", "Core Max", null);
            _cpuLoad = Find(_cpu, SensorType.Load, "CPU Total");
        }
        private void PickSsd()
        {
            _ssdTemp = Find(_ssd, SensorType.Temperature, "Temperature", null);
            _ssdUsed = Find(_ssd, SensorType.Level, "Percentage Used");
            _ssdSpare = Find(_ssd, SensorType.Level, "Available Spare");
            _ssdSpareMin = Find(_ssd, SensorType.Level, "Available Spare Threshold");
        }

        public void Update()
        {
            var now = DateTime.UtcNow;
            try
            {
                if (_cpu != null)
                {
                    _cpu.Update();
                    if (_cpuTemp == null || _cpuLoad == null) PickCpu();
                    CpuTemp = _cpuTemp != null ? _cpuTemp.Value : null;
                    if (CpuTemp.HasValue && CpuTemp.Value <= 0) CpuTemp = null;
                    CpuLoad = _cpuLoad != null ? _cpuLoad.Value : null;
                }
                if (_ssd != null && now >= _nextSsd)
                {
                    _nextSsd = now.AddMilliseconds(_cfg.SsdIntervalMs);
                    _ssd.Update();
                    if (_ssdTemp == null) PickSsd();
                    SsdTemp = V(_ssdTemp); SsdWear = V(_ssdUsed); SsdSpare = V(_ssdSpare); SsdSpareMin = V(_ssdSpareMin);
                }
            }
            catch { }
            if (CpuLoad.HasValue)
            {
                _loadHist.Enqueue(CpuLoad.Value); while (_loadHist.Count > 5) _loadHist.Dequeue();
                CpuLoadAvg = _loadHist.Average();
            }
            if (CpuTemp.HasValue && CpuTemp.Value >= _cfg.CpuAlertC) { if (CpuHotSince == DateTime.MaxValue) CpuHotSince = now; }
            else CpuHotSince = DateTime.MaxValue;

            var ms = new MEMSTATUS { dwLength = (uint)Marshal.SizeOf(typeof(MEMSTATUS)) };
            if (GlobalMemoryStatusEx(ref ms)) { RamPct = (int)ms.dwMemoryLoad; RamTotalGb = ms.total / 1073741824.0; }
            var li = new LASTINPUT { cbSize = (uint)Marshal.SizeOf(typeof(LASTINPUT)) };
            if (GetLastInputInfo(ref li)) IdleMin = unchecked((uint)Environment.TickCount - li.dwTime) / 60000.0;

            if (now >= _nextProc) { _nextProc = now.AddSeconds(4); SampleProcesses(now); }
            if (now >= _nextHealth) { _nextHealth = now.AddMinutes(10); ReadDiskHealth(); }
        }
        private static float? V(ISensor s) { return s != null ? s.Value : null; }

        private void SampleProcesses(DateTime now)
        {
            double secs = (now - _lastProcSample).TotalSeconds;
            bool valid = _lastProcSample != DateTime.MinValue && secs > 0.5;
            _lastProcSample = now;
            var groups = new Dictionary<string, AppUse>();
            var seen = new HashSet<int>();
            int me = Process.GetCurrentProcess().Id;
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    if (p.Id == 0 || p.Id == 4 || p.Id == me) continue;
                    seen.Add(p.Id);
                    TimeSpan t; double cpu = 0;
                    try
                    {
                        t = p.TotalProcessorTime;
                        TimeSpan old;
                        if (valid && _lastCpuTime.TryGetValue(p.Id, out old))
                            cpu = (t - old).TotalSeconds / secs / Environment.ProcessorCount * 100.0;
                        _lastCpuTime[p.Id] = t;
                    }
                    catch { }
                    string key = p.ProcessName;
                    AppUse a;
                    if (!groups.TryGetValue(key, out a)) { a = new AppUse { Key = key, Name = Names.Friendly(p) }; groups[key] = a; }
                    a.Cpu += Math.Max(0, cpu);
                    a.Mem += p.WorkingSet64;
                }
                catch { }
                finally { p.Dispose(); }
            }
            foreach (var pid in _lastCpuTime.Keys.Where(k => !seen.Contains(k)).ToList()) _lastCpuTime.Remove(pid);
            // regrouper par nom simple (ex. Steam + steamwebhelper)
            Apps = groups.Values.GroupBy(a => a.Name).Select(g => new AppUse
            {
                Name = g.Key, Key = g.First().Key, Cpu = g.Sum(x => x.Cpu), Mem = g.Sum(x => x.Mem)
            }).ToList();
        }

        private void ReadDiskHealth()
        {
            try
            {
                using (var q = new ManagementObjectSearcher(@"root\Microsoft\Windows\Storage",
                    "SELECT FriendlyName, HealthStatus, BusType FROM MSFT_PhysicalDisk"))
                {
                    string worst = null; int worstLvl = -1;
                    foreach (ManagementObject d in q.Get())
                    {
                        int hs = Convert.ToInt32(d["HealthStatus"]); // 0 sain, 1 avertissement, 2 en panne
                        int bus = Convert.ToInt32(d["BusType"]);     // 7 = USB : on ignore les disques externes
                        if (bus == 7) continue;
                        if (hs > worstLvl) { worstLvl = hs; worst = hs == 0 ? "Healthy" : hs == 1 ? "Warning" : hs == 2 ? "Unhealthy" : null; }
                    }
                    SsdHealth = worst;
                }
            }
            catch { SsdHealth = null; }
        }

        public AppUse TopCpu() { return Apps.OrderByDescending(a => a.Cpu).FirstOrDefault(); }
        public AppUse TopMem() { return Apps.OrderByDescending(a => a.Mem).FirstOrDefault(); }
        public void Close() { try { _pc.Close(); } catch { } }

        public static void Dump(string path)
        {
            var c = new Computer { IsCpuEnabled = true, IsStorageEnabled = true };
            c.Open();
            using (var w = new StreamWriter(path))
                foreach (var hw in c.Hardware)
                {
                    hw.Update();
                    w.WriteLine(hw.HardwareType + " | " + hw.Name);
                    foreach (var s in hw.Sensors) w.WriteLine("   " + s.SensorType + " | " + s.Name + " = " + s.Value);
                }
            c.Close();
        }
    }

    // ------------------------------------------------------------------ ce que la mascotte dit
    internal enum Mood { Ok, Effort, Charge, Chaud, Alerte, Dodo }

    // Chaque humeur se dit en 4 temps : Etat (le titre) -> C'est quoi -> Cause -> Solution.
    internal sealed class Verdict
    {
        public Mood Mood; public string Title, What, Cause, Todo; public bool Urgent; public string UrgentKey;
    }

    // une ligne du panneau Details : un titre de section, ou un libelle avec sa valeur
    internal sealed class DetailRow
    {
        public bool Head; public string Label, Value;
        public static DetailRow H(string t) { return new DetailRow { Head = true, Label = t }; }
        public static DetailRow R(string l, string v) { return new DetailRow { Label = l, Value = v }; }
    }

    internal static class Brain
    {
        private static string Gb(long b) { return (b / 1073741824.0).ToString("0.0", CultureInfo.GetCultureInfo("fr-CA")) + " Go"; }
        private static string Cap(string s) { return string.IsNullOrEmpty(s) ? s : char.ToUpper(s[0]) + s.Substring(1); }

        private const string WhatCpu = "Le processeur, c'est le cerveau de ton ordi. ";
        private const string WhatSsd = "Le disque (SSD), c'est l'endroit où ton ordi range tes fichiers. ";

        public static Verdict Decide(Mesures m, Settings c)
        {
            var top = m.TopCpu(); var big = m.TopMem();
            bool topBrowser = top != null && Names.Browsers.Contains(top.Key);
            bool bigBrowser = big != null && Names.Browsers.Contains(big.Key);
            int t = m.CpuTemp.HasValue ? (int)Math.Round(m.CpuTemp.Value) : -1;

            // 1. SSD : usure, reserve, sante selon Windows, temperature
            bool wear = m.SsdWear.HasValue && m.SsdWear.Value >= c.SsdWearAlertPct;
            bool spare = m.SsdSpare.HasValue && m.SsdSpareMin.HasValue && m.SsdSpareMin.Value > 0 && m.SsdSpare.Value <= m.SsdSpareMin.Value;
            bool sick = m.SsdHealth == "Warning" || m.SsdHealth == "Unhealthy";
            if (wear || spare || sick)
                return new Verdict
                {
                    Mood = Mood.Alerte, Urgent = true, UrgentKey = "ssd",
                    Title = "Ton disque s'use",
                    What = WhatSsd + "Comme un pneu, il s'use avec le temps, et là il approche de la fin.",
                    Cause = sick ? "Windows dit que ton disque n'est plus en bonne santé."
                        : wear ? "Il a déjà servi à " + Math.Round(m.SsdWear.Value) + " % de sa durée de vie prévue."
                        : "Ses zones de secours, qui remplacent les zones usées, sont presque toutes utilisées.",
                    Todo = "Copie tes fichiers importants maintenant (clé USB, disque externe ou OneDrive). Ensuite, prévois de changer le disque."
                };
            if (m.SsdTemp.HasValue && m.SsdTemp.Value >= c.SsdAlertC)
                return new Verdict
                {
                    Mood = Mood.Alerte, Urgent = true, UrgentKey = "ssdchaud",
                    Title = "Ton disque est brûlant",
                    What = WhatSsd + "Trop chaud, il peut perdre des fichiers.",
                    Cause = "Il est à " + Math.Round(m.SsdTemp.Value) + " °C.",
                    Todo = "Enregistre ton travail, ferme les gros programmes et laisse l'ordi refroidir sur une table."
                };
            // 2. processeur trop chaud longtemps
            if (m.CpuHotSince != DateTime.MaxValue && (DateTime.UtcNow - m.CpuHotSince).TotalSeconds >= 30)
                return new Verdict
                {
                    Mood = Mood.Alerte, Urgent = true, UrgentKey = "cpuchaud",
                    Title = "Beaucoup trop chaud !",
                    What = WhatCpu + "Là, il chauffe trop depuis un bon moment.",
                    Cause = "Il reste à " + t + " °C." + (top != null && top.Cpu > 15 ? " C'est surtout " + top.Name + " qui le fait forcer." : ""),
                    Todo = "Enregistre ton travail" + (top != null && top.Cpu > 15 ? " et ferme " + top.Name : "") +
                           ". Pose l'ordi sur une table, aérations dégagées."
                };
            // 3. chaud
            if (t >= c.RedMin || (m.SsdTemp.HasValue && m.SsdTemp.Value >= c.SsdHotC))
                return new Verdict
                {
                    Mood = Mood.Chaud, Title = "J'ai chaud !",
                    What = t >= c.RedMin ? WhatCpu + "Là, il chauffe." : WhatSsd + "Là, il chauffe.",
                    Cause = (t >= c.RedMin ? "Le processeur est à " + t + " °C." : "Le disque est à " + Math.Round(m.SsdTemp.Value) + " °C.") +
                            (top != null && top.Cpu > 15 ? " " + Cap(top.Name) + " me fait travailler fort." : ""),
                    Todo = "Pose l'ordi sur une table (pas sur le lit ni un coussin) pour que l'air passe." +
                           (topBrowser ? " Ferme les onglets lourds (vidéos, jeux)." : top != null && top.Cpu > 15 ? " Ferme " + top.Name + " si tu n'en as pas besoin." : "")
                };
            // 4. memoire pleine
            if (m.RamPct >= c.RamHighPct)
                return new Verdict
                {
                    Mood = Mood.Charge,
                    Title = bigBrowser ? "Trop d'onglets ouverts" : "Trop de choses ouvertes",
                    What = "La mémoire, c'est la place de travail de ton ordi : tout ce qui est ouvert s'y trouve. Là, elle est presque pleine.",
                    Cause = "Elle est pleine à " + m.RamPct + " %." + (big != null ? " " + Cap(big.Name) + " en prend le plus (" + Gb(big.Mem) + ")." : ""),
                    Todo = bigBrowser ? "Ferme les onglets de " + big.Name + " que tu n'utilises plus." :
                           big != null ? "Ferme " + big.Name + " ou d'autres programmes dont tu n'as plus besoin." :
                           "Ferme les programmes dont tu n'as plus besoin."
                };
            // 5. effort
            bool busy = m.CpuLoadAvg.HasValue && m.CpuLoadAvg.Value >= c.CpuBusyPct;
            if (busy || t > c.GreenMax)
            {
                string who = top != null && top.Cpu > 10 ? top.Name : null;
                return new Verdict
                {
                    Mood = Mood.Effort, Title = "Je travaille fort",
                    What = WhatCpu + "Là, il a beaucoup de travail à faire.",
                    Cause = who == null ? "Plusieurs petits travaux roulent en même temps" + (t > 0 ? " (" + t + " °C)." : ".")
                        : top.Key.Equals("node", StringComparison.OrdinalIgnoreCase) ? "Ton projet de programmation tourne à fond."
                        : Cap(who) + " utilise beaucoup le processeur" + (t > 0 ? " (" + t + " °C)." : "."),
                    Todo = who == null ? "C'est normal pendant un gros travail. Si ça dure, ferme ce que tu n'utilises pas."
                        : topBrowser ? "Trop d'onglets ou une vidéo lourde : ferme ceux que tu n'utilises plus."
                        : top.Key.Equals("node", StringComparison.OrdinalIgnoreCase) ? "Arrête-le quand tu as fini (Ctrl+C dans sa fenêtre de commande)."
                        : who.StartsWith("les mises à jour") || who.StartsWith("l'antivirus") || who.StartsWith("la recherche")
                            ? "C'est Windows qui fait son ménage : laisse-le finir, ça va passer."
                        : "Si tu ne t'en sers pas, ferme " + who + "."
                };
            }
            // 6. dodo
            if (m.IdleMin >= c.IdleMinutes && (!m.CpuLoadAvg.HasValue || m.CpuLoadAvg.Value < 20))
                return new Verdict
                {
                    Mood = Mood.Dodo, Title = "Je fais dodo",
                    What = "Ton ordi se repose : il n'y a rien à faire pour lui.",
                    Cause = "Tu n'as rien touché depuis " + (int)m.IdleMin + " minutes.",
                    Todo = "Rien à faire. Bouge la souris pour me réveiller."
                };
            return new Verdict
            {
                Mood = Mood.Ok, Title = "Tout va bien",
                What = "Ton ordi est calme" + (t > 0 ? " (" + t + " °C)" : "") + " et ton disque est en forme.",
                Cause = "Rien ne le fait forcer en ce moment.",
                Todo = "Rien à faire !"
            };
        }

        // panneau Details : des mots de tous les jours, le terme technique entre parentheses
        public static List<DetailRow> Details(Mesures m)
        {
            var r = new List<DetailRow>();
            var fr = CultureInfo.GetCultureInfo("fr-CA");
            r.Add(DetailRow.H("Ton ordi en ce moment"));
            r.Add(DetailRow.R("Le cerveau (processeur)", m.CpuTemp.HasValue ? Math.Round(m.CpuTemp.Value) + " °C" : "température inconnue")); if (m.CpuLoadAvg.HasValue) r.Add(DetailRow.R("Effort du cerveau", Math.Round(m.CpuLoadAvg.Value) + " %"));
            r.Add(DetailRow.R("La place de travail (mémoire)", m.RamPct + " % utilisée sur " + Math.Round(m.RamTotalGb) + " Go"));
            r.Add(DetailRow.R("Le disque (" + m.SsdName + ")", m.SsdTemp.HasValue ? Math.Round(m.SsdTemp.Value) + " °C" : "température inconnue"));
            if (m.SsdWear.HasValue) r.Add(DetailRow.R("Usure du disque", Math.Round(m.SsdWear.Value) + " %"));
            if (m.SsdSpare.HasValue) r.Add(DetailRow.R("Zones de secours restantes", Math.Round(m.SsdSpare.Value) + " %"));
            r.Add(DetailRow.R("Santé du disque (selon Windows)",
                m.SsdHealth == "Healthy" ? "bonne" : m.SsdHealth == "Warning" ? "avertissement" : m.SsdHealth == "Unhealthy" ? "en panne" : "inconnue"));
            r.Add(DetailRow.H("Ce qui fait le plus forcer le cerveau"));
            foreach (var a in m.Apps.OrderByDescending(x => x.Cpu).Take(3))
                r.Add(DetailRow.R(Cap(a.Name), a.Cpu.ToString("0", fr) + " %"));
            r.Add(DetailRow.H("Ce qui prend le plus de place de travail"));
            foreach (var a in m.Apps.OrderByDescending(x => x.Mem).Take(3))
                r.Add(DetailRow.R(Cap(a.Name), Gb(a.Mem)));
            return r;
        }
    }

    // ------------------------------------------------------------------ images de la mascotte
    internal sealed class Frames : IDisposable
    {
        [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr h);
        public readonly Dictionary<Mood, List<Bitmap>> Big = new Dictionary<Mood, List<Bitmap>>();
        public readonly Dictionary<Mood, List<IntPtr>> Icons = new Dictionary<Mood, List<IntPtr>>();
        public readonly Dictionary<Mood, List<Icon>> IconObjs = new Dictionary<Mood, List<Icon>>();

        public Frames(string dir, int iconSize, int bigSize)
        {
            foreach (Mood m in Enum.GetValues(typeof(Mood)))
            {
                string name = m.ToString().ToLowerInvariant();
                var big = new List<Bitmap>(); var ic = new List<IntPtr>(); var io = new List<Icon>();
                for (int i = 0; i < 48; i++)
                {
                    string f = Path.Combine(dir, name + "_" + i + ".png");
                    if (!File.Exists(f)) break;
                    using (var src = new Bitmap(f))
                    {
                        big.Add(Scale(src, bigSize));
                        // icone : cadrage serre sur le visage (mascotteicone), sinon la grande image
                        string fi = Path.Combine(Path.Combine(dir, "icone"), name + "_" + i + ".png");
                        using (var isrc = File.Exists(fi) ? new Bitmap(fi) : null)
                        using (var small = Scale(isrc ?? src, iconSize))
                        {
                            IntPtr h = small.GetHicon(); ic.Add(h); io.Add(Icon.FromHandle(h));
                        }
                    }
                }
                if (big.Count == 0) { var b = new Bitmap(iconSize, iconSize); big.Add(b); IntPtr h = b.GetHicon(); ic.Add(h); io.Add(Icon.FromHandle(h)); }
                Big[m] = big; Icons[m] = ic; IconObjs[m] = io;
            }
        }
        private static Bitmap Scale(Bitmap src, int s)
        {
            var b = new Bitmap(s, s);
            using (var g = Graphics.FromImage(b))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.CompositingQuality = CompositingQuality.HighQuality; g.Clear(Color.Transparent);
                g.DrawImage(src, 0, 0, s, s);
            }
            return b;
        }
        public void Dispose()
        {
            foreach (var l in IconObjs.Values) foreach (var i in l) i.Dispose();
            foreach (var l in Icons.Values) foreach (var h in l) DestroyIcon(h);
            foreach (var l in Big.Values) foreach (var b in l) b.Dispose();
        }
    }

    // ------------------------------------------------------------------ bouton d'accent (style Fluent / Windows 11)
    // Toujours dans la couleur d'accent choisie par l'utilisateur dans Windows : jamais recolore selon l'humeur.
    internal sealed class AccentButton : Control
    {
        public Color Fill = Color.FromArgb(0, 95, 184), OnFill = Color.White, Surface = Color.White, FocusRing = Color.Black;
        public bool HighContrast;
        private bool _hover, _down;

        public AccentButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Selectable | ControlStyles.StandardClick, true);
            TabStop = true; Font = _own;
        }
        private readonly Font _own = new Font("Segoe UI", 10.5f);
        protected override void Dispose(bool disposing) { base.Dispose(disposing); if (disposing) _own.Dispose(); }
        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; _down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { _down = true; Focus(); Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { _down = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override bool IsInputKey(Keys k) { return k == Keys.Enter || k == Keys.Space || base.IsInputKey(k); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space) { e.Handled = true; OnClick(EventArgs.Empty); }
            base.OnKeyDown(e);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Surface);
            // etats Fluent : survol = 90 % d'opacite, appui = 80 %
            bool act = _hover || _down;
            Color c = HighContrast ? (act ? SystemColors.Highlight : SystemColors.ButtonFace) : _down ? Bubble.Blend(Surface, Fill, 204) : _hover ? Bubble.Blend(Surface, Fill, 230) : Fill;
            Color tc = HighContrast ? (act ? SystemColors.HighlightText : SystemColors.ControlText) : OnFill;
            float k = DeviceDpi / 96f;
            using (var p = Bubble.RoundRect(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), 4f * k)) using (var br = new SolidBrush(c)) g.FillPath(br, p);
            if (HighContrast)
                using (var p = Bubble.RoundRect(new RectangleF(1f, 1f, Width - 3f, Height - 3f), 4f * k)) using (var pen = new Pen(SystemColors.ControlText, 2f)) g.DrawPath(pen, p);
            if (Focused && ShowFocusCues)
            {
                using (var p = Bubble.RoundRect(new RectangleF(1f, 1f, Width - 3f, Height - 3f), 4f * k)) using (var pen = new Pen(FocusRing, 2f)) g.DrawPath(pen, p);
                using (var p = Bubble.RoundRect(new RectangleF(3f, 3f, Width - 7f, Height - 7f), 2f * k)) using (var pen = new Pen(Surface, 1f)) g.DrawPath(pen, p);
            }
            TextRenderer.DrawText(g, Text, Font, new Rectangle(0, 0, Width, Height), tc,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        }
    }

    // ------------------------------------------------------------------ panneau Details : titres de section + lignes "libelle ........ valeur"
    internal sealed class DetailsView : Control
    {
        public Color Fill, Stroke, Surface, Text1, Text2;
        private List<DetailRow> _rows = new List<DetailRow>();
        private string _key = "";
        private readonly Font _f = new Font("Segoe UI", 9f), _fh = new Font("Segoe UI Semibold", 10.5f);

        public DetailsView() { SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true); TabStop = false; }
        protected override void Dispose(bool disposing) { base.Dispose(disposing); if (disposing) { _f.Dispose(); _fh.Dispose(); } }
        private int U(float v) { return (int)Math.Round(v * DeviceDpi / 96f); }

        public bool SetRows(List<DetailRow> rows)
        {
            string key = string.Join("\n", rows.Select(r => (r.Head ? "#" : "") + r.Label + "|" + r.Value));
            if (key == _key) return false;
            _key = key; _rows = rows; Invalidate(); return true;
        }
        public int ContentHeight()
        {
            int h = U(12);
            for (int i = 0; i < _rows.Count; i++) h += (_rows[i].Head && i > 0 ? U(10) : 0) + U(22);
            return h + U(8);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(Surface);
            using (var p = Bubble.RoundRect(new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f), 4f * DeviceDpi / 96f))
            {
                using (var br = new SolidBrush(Fill)) g.FillPath(br, p);
                using (var pen = new Pen(Stroke, 1f)) g.DrawPath(pen, p);
            }
            int pad = U(12), y = U(12), rh = U(22);
            for (int i = 0; i < _rows.Count; i++)
            {
                var r = _rows[i];
                if (r.Head)
                {
                    if (i > 0) y += U(10);
                    TextRenderer.DrawText(g, r.Label, _fh, new Rectangle(pad, y, Width - 2 * pad, rh), Text1, TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
                }
                else
                {
                    int vw = TextRenderer.MeasureText(g, r.Value ?? "", _f, new Size(Width, rh), TextFormatFlags.SingleLine | TextFormatFlags.NoPadding).Width;
                    TextRenderer.DrawText(g, r.Value ?? "", _f, new Rectangle(Width - pad - vw, y, vw, rh), Text1, TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
                    TextRenderer.DrawText(g, r.Label, _f, new Rectangle(pad, y, Math.Max(0, Width - 2 * pad - vw - U(12)), rh), Text2, TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
                }
                y += rh;
            }
        }
    }

    // ------------------------------------------------------------------ bulle au clic
    // Une seule structure pour toutes les humeurs (Fluent / Windows 11) :
    //   Etat (titre) -> C'est quoi -> Cause -> Solution, puis Details . OK
    // Fond neutre clair ou sombre selon Windows, coins de 8 px, une barre de couleur pleine hauteur par etat.
    internal sealed class Bubble : Form
    {
        [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int val, int size);
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr h);

        private static readonly bool Win11 = Environment.OSVersion.Version.Build >= 22000;
        private readonly Label _stateCap, _title, _whatCap, _what, _causeCap, _cause, _todoCap, _todo;
        private readonly LinkLabel _more;
        private readonly AccentButton _ok;
        private readonly DetailsView _view;
        private readonly System.Windows.Forms.Timer _anim = new System.Windows.Forms.Timer { Interval = 15 };
        private Image _img;
        private Rectangle _imgRect;
        private int _ruleY;
        private Color _bg, _border, _bar;
        private float _borderW = 1f;
        private readonly List<Font> _fonts = new List<Font>();
        private int _themeKey = -1;
        private Size _regionFor;
        private bool _open;
        private float _reveal, _from, _to;
        private int _t0, _dur;
        public int ShownAt;

        public Bubble()
        {
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true; StartPosition = FormStartPosition.Manual;
            DoubleBuffered = true; Font = Fnt("Segoe UI", 10.5f);
            // echelle typographique de Windows 11 : Subtitle 20 px semi-gras, Body 14 px, Body Strong 14 px, Caption 12 px (normal : jamais de semi-gras sous 14 px)
            _stateCap = MakeLabel(Fnt("Segoe UI", 9f)); _title = MakeLabel(Fnt("Segoe UI Semibold", 15f));
            _whatCap = MakeLabel(Fnt("Segoe UI", 9f)); _what = MakeLabel(Fnt("Segoe UI", 10.5f));
            _causeCap = MakeLabel(Fnt("Segoe UI", 9f)); _cause = MakeLabel(Fnt("Segoe UI", 10.5f));
            _todoCap = MakeLabel(Fnt("Segoe UI", 9f)); _todo = MakeLabel(Fnt("Segoe UI Semibold", 10.5f));
            _stateCap.Text = "État"; _whatCap.Text = "C'est quoi"; _causeCap.Text = "Cause"; _todoCap.Text = "Solution";
            _more = new LinkLabel { Text = "Détails ▾", AutoSize = false, LinkBehavior = LinkBehavior.NeverUnderline, UseCompatibleTextRendering = false, TextAlign = ContentAlignment.MiddleLeft, Font = Fnt("Segoe UI", 10.5f) };
            _ok = new AccentButton { Text = "OK" };
            _view = new DetailsView { Visible = false };
            _ok.Click += delegate { Hide(); };
            _more.LinkClicked += delegate { ToggleDetails(); };
            _anim.Tick += delegate { AnimStep(); };
            Controls.AddRange(new Control[] { _stateCap, _title, _whatCap, _what, _causeCap, _cause, _todoCap, _todo, _more, _view, _ok });
            // juste apres un clic dans la barre des taches, Windows lui rend le focus : on ignore ce premier retour.
            Deactivate += delegate { if (unchecked(Environment.TickCount - ShownAt) > 600) Hide(); };
            KeyPreview = true; KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) Hide(); };
            Microsoft.Win32.SystemEvents.UserPreferenceChanged += OnUserPrefs;
            ApplyTheme(Mood.Ok);
        }

        private Font Fnt(string family, float pt) { var f = new Font(family, pt); _fonts.Add(f); return f; }

        private static Label MakeLabel(Font f)
        {
            return new Label { AutoSize = false, Font = f, UseMnemonic = false, UseCompatibleTextRendering = false };
        }

        protected override CreateParams CreateParams
        {
            get { var cp = base.CreateParams; if (Win11) cp.ClassStyle |= 0x00020000; /* ombre portee */ return cp; }
        }
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (Win11) { int round = 2; DwmSetWindowAttribute(Handle, 33, ref round, 4); }   // coins arrondis de Windows 11 (8 px)
        }
        protected override void OnVisibleChanged(EventArgs e)
        {
            if (!Visible) { _anim.Stop(); _reveal = _to; }   // pas d'animation sur une fenetre cachee
            base.OnVisibleChanged(e);
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing) { _anim.Dispose(); Microsoft.Win32.SystemEvents.UserPreferenceChanged -= OnUserPrefs; }
            base.Dispose(disposing);
            if (disposing) foreach (var f in _fonts) f.Dispose();
        }
        protected override bool ShowWithoutActivation { get { return false; } }

        public void Pop() { ShownAt = Environment.TickCount; Show(); Place(); SetForegroundWindow(Handle); Activate(); }
        public void SetFrame(Image img) { _img = img; if (!_imgRect.IsEmpty) Invalidate(_imgRect); }

        // shown = humeur de la mascotte (apres anti-clignotement) : la barre de couleur doit lui correspondre
        public void SetText(Verdict v, List<DetailRow> details, Mood shown)
        {
            ApplyTheme(shown);
            _title.Text = v.Title; _what.Text = v.What; _cause.Text = v.Cause; _todo.Text = v.Todo;
            _view.SetRows(details);
            Relayout();
        }

        // ---- Details : deplie / replie en glissant (220 ms, ralentissement en fin de course), sauf si Windows coupe les animations
        private void ToggleDetails()
        {
            _open = !_open; _more.Text = _open ? "Détails ▴" : "Détails ▾";
            _from = _reveal; _to = _open ? 1f : 0f;
            _dur = (int)(220 * Math.Abs(_to - _from));
            if (!System.Windows.Forms.SystemInformation.UIEffectsEnabled || _dur <= 0) { _anim.Stop(); _reveal = _to; Relayout(); return; }
            _t0 = Environment.TickCount; _anim.Start();
        }
        private void AnimStep()
        {
            float p = Math.Min(1f, unchecked(Environment.TickCount - _t0) / (float)_dur);
            _reveal = _from + (_to - _from) * (1f - (float)Math.Pow(1f - p, 3));
            if (p >= 1f) { _reveal = _to; _anim.Stop(); }
            Relayout();
        }

        // ---- couleurs : theme clair ou sombre de Windows, couleur d'accent de l'utilisateur
        private bool? _dark;
        private void OnUserPrefs(object s, Microsoft.Win32.UserPreferenceChangedEventArgs e) { _dark = null; _themeKey = -1; }
        private bool IsDark()
        {
            if (_dark.HasValue) return _dark.Value;
            _dark = ReadDark(); return _dark.Value;
        }
        private static bool ReadDark()
        {
            try
            {
                using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                    return k != null && Convert.ToInt32(k.GetValue("AppsUseLightTheme", 1)) == 0;
            }
            catch { return false; }
        }
        // palette d'accent de Windows : 0 Light3, 1 Light2, 2 Light1, 3 base, 4 Dark1, 5 Dark2, 6 Dark3 (R, V, B, A)
        private static Color AccentShade(int index, Color fallback)
        {
            try
            {
                using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Accent"))
                {
                    var pal = k == null ? null : k.GetValue("AccentPalette") as byte[];
                    if (pal != null && pal.Length >= (index + 1) * 4) return Color.FromArgb(pal[index * 4], pal[index * 4 + 1], pal[index * 4 + 2]);
                }
            }
            catch { }
            return fallback;
        }
        // une teinte par etat (valeurs de la palette Fluent, claires en theme sombre pour garder le contraste)
        private static Color BarColor(Mood m, bool dark)
        {
            switch (m)
            {
                case Mood.Ok: return dark ? Color.FromArgb(108, 203, 95) : Color.FromArgb(15, 123, 15);         // vert
                case Mood.Effort: return dark ? Color.FromArgb(96, 205, 255) : Color.FromArgb(0, 95, 184);      // bleu
                case Mood.Charge: return dark ? Color.FromArgb(77, 208, 225) : Color.FromArgb(0, 120, 130);     // sarcelle
                case Mood.Chaud: return dark ? Color.FromArgb(247, 99, 12) : Color.FromArgb(202, 80, 16);       // orange
                case Mood.Alerte: return dark ? Color.FromArgb(255, 153, 164) : Color.FromArgb(196, 43, 28);    // rouge
                default: return dark ? Color.FromArgb(183, 160, 232) : Color.FromArgb(115, 75, 168);            // dodo : violet
            }
        }
        public static Color Blend(Color bg, Color fg, int a)
        {
            return Color.FromArgb(bg.R + (fg.R - bg.R) * a / 255, bg.G + (fg.G - bg.G) * a / 255, bg.B + (fg.B - bg.B) * a / 255);
        }
        private void ApplyTheme(Mood m)
        {
            bool hc = System.Windows.Forms.SystemInformation.HighContrast;
            bool dark = !hc && IsDark(); int key = ((int)m << 2) | (dark ? 1 : 0) | (hc ? 2 : 0);
            if (key == _themeKey) return;
            _themeKey = key;
            if (hc) { ApplyHighContrast(); return; }
            _borderW = 1f; _ok.HighContrast = false;
            Color text, sub, accent;
            if (dark)
            {
                _bg = Color.FromArgb(44, 44, 44); _border = Color.FromArgb(70, 70, 70);
                text = Color.FromArgb(255, 255, 255); sub = Color.FromArgb(206, 206, 206);
                _view.Fill = Color.FromArgb(55, 55, 55); _view.Stroke = Color.FromArgb(66, 66, 66);
                accent = AccentShade(1, Color.FromArgb(96, 205, 255));          // Light2 en theme sombre
                _ok.OnFill = Color.Black; _ok.FocusRing = Color.White;
            }
            else
            {
                _bg = Color.FromArgb(249, 249, 249); _border = Color.FromArgb(229, 229, 229);
                text = Color.FromArgb(27, 27, 27); sub = Color.FromArgb(96, 96, 96);
                _view.Fill = Color.FromArgb(255, 255, 255); _view.Stroke = Color.FromArgb(232, 232, 232);
                accent = AccentShade(4, Color.FromArgb(0, 95, 184));            // Dark1 en theme clair
                _ok.OnFill = Color.White; _ok.FocusRing = Color.Black;
            }
            _bar = BarColor(m, dark);
            BackColor = _bg;
            foreach (var l in new[] { _stateCap, _title, _whatCap, _what, _causeCap, _cause, _todoCap, _todo }) l.BackColor = _bg;
            foreach (var l in new[] { _stateCap, _whatCap, _causeCap, _todoCap }) l.ForeColor = sub;
            foreach (var l in new[] { _title, _what, _cause, _todo }) l.ForeColor = text;
            _view.Surface = _bg; _view.Text1 = text; _view.Text2 = sub;
            _more.BackColor = _bg; _more.LinkColor = accent; _more.ActiveLinkColor = accent; _more.VisitedLinkColor = accent;
            _ok.Surface = _bg; _ok.Fill = accent;
            Invalidate(true);
        }

        // theme a contraste eleve : uniquement les couleurs systeme (jamais de gris pour le texte secondaire), bordure de 2 px
        private void ApplyHighContrast()
        {
            Color win = SystemColors.Window, txt = SystemColors.WindowText;
            _bg = win; _border = txt; _borderW = 2f; _bar = txt; BackColor = win;
            foreach (var l in new[] { _stateCap, _title, _whatCap, _what, _causeCap, _cause, _todoCap, _todo }) { l.BackColor = win; l.ForeColor = txt; }
            _view.Surface = win; _view.Fill = win; _view.Stroke = txt; _view.Text1 = txt; _view.Text2 = txt;
            _more.BackColor = win; _more.LinkColor = SystemColors.HotTrack; _more.ActiveLinkColor = SystemColors.HotTrack; _more.VisitedLinkColor = SystemColors.HotTrack;
            _ok.Surface = win; _ok.HighContrast = true; _ok.FocusRing = txt;
            Invalidate(true);
        }

        // ---- mise en page (grille de 4 px ; tout en unites de 96 dpi, multipliees par le DPI)
        private int TextH(Label l, int w)
        {
            return TextRenderer.MeasureText(l.Text, l.Font, new Size(w, 4000), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height + 4;
        }
        private int U(float v) { return (int)Math.Round(v * DeviceDpi / 96f); }

        // un bloc : petit libelle a gauche, texte a droite
        private int Block(Label cap, Label txt, int y, int L, int cw, int bx, int bw)
        {
            txt.SetBounds(bx, y, bw, TextH(txt, bw));
            cap.SetBounds(L, y + U(3), cw, U(18));
            return txt.Bottom + U(12);
        }

        private void Relayout()
        {
            int W = U(420), L = U(16), R = U(16);
            // en-tete : mascotte, puis "Etat" et le titre
            _imgRect = new Rectangle(L, U(16), U(96), U(96));
            int tx = _imgRect.Right + U(16), tw = W - tx - R;
            int th = TextH(_title, tw), capH = U(18), blockH = capH + th;
            int ty = _imgRect.Top + Math.Max(0, (_imgRect.Height - blockH) / 2);
            _stateCap.SetBounds(tx, ty, tw, capH); _title.SetBounds(tx, ty + capH, tw, th);
            int y = Math.Max(_imgRect.Bottom, _title.Bottom) + U(12);
            _ruleY = y; y += U(13);
            // C'est quoi, Cause, Solution
            int cw = U(80), bx = L + cw + U(8), bw = W - bx - R;
            y = Block(_whatCap, _what, y, L, cw, bx, bw);
            y = Block(_causeCap, _cause, y, L, cw, bx, bw);
            y = Block(_todoCap, _todo, y, L, cw, bx, bw);
            // pied : Details a gauche, OK a droite
            int bh = U(32);
            _ok.SetBounds(W - R - U(88), y, U(88), bh);
            _more.SetBounds(L, y, U(110), bh);
            y += bh;
            if (_reveal > 0.001f)
            {
                int full = _view.ContentHeight();
                _view.SetBounds(L, y + (int)Math.Round(U(12) * _reveal), W - L - R, (int)Math.Round(full * _reveal));
                _view.Visible = true; y = _view.Bottom;
            }
            else _view.Visible = false;
            PlaceSized(W, y + U(16));
            Invalidate();
        }

        public void Place() { PlaceSized(Width, Height); }

        // taille et position d'un seul coup : la carte reste ancree en bas a droite sans sauter
        private void PlaceSized(int w, int h)
        {
            var wa = Screen.PrimaryScreen.WorkingArea;
            SetBounds(wa.Right - w - 12, wa.Bottom - h - 12, w, h);
            if (Win11 || _regionFor == Size) return;
            _regionFor = Size;   // Windows 10 : on decoupe nous-memes les coins de 8 px
            using (var gp = RoundRect(new RectangleF(0, 0, Width, Height), Radius))
                Region = new Region(gp);
        }
        private float Radius { get { return 8f * DeviceDpi / 96f; } }   // OverlayCornerRadius

        public static GraphicsPath RoundRect(RectangleF r, float rad)
        {
            var p = new GraphicsPath(); float d = Math.Max(1f, rad * 2f);
            p.AddArc(r.Left, r.Top, d, d, 180, 90); p.AddArc(r.Right - d, r.Top, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure(); return p;
        }

        // ---- dessin : barre de couleur sur toute la hauteur, mascotte, filet, bordure fine
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            using (var form = RoundRect(new RectangleF(0, 0, Width, Height), Radius))
            {
                g.SetClip(form);
                using (var br = new SolidBrush(_bar)) g.FillRectangle(br, 0, 0, U(3), Height);
                g.ResetClip();
            }
            if (_img != null) g.DrawImage(_img, _imgRect);
            using (var pen = new Pen(_border, 1f)) g.DrawLine(pen, U(16), _ruleY, Width - U(16), _ruleY);
            using (var p = RoundRect(new RectangleF(_borderW / 2f, _borderW / 2f, Width - _borderW - 0.5f, Height - _borderW - 0.5f), Radius))
            using (var pen = new Pen(_border, _borderW)) g.DrawPath(pen, p);
        }
    }

    // ------------------------------------------------------------------ application de zone de notification
    internal sealed class TrayApp : ApplicationContext
    {
        private readonly Settings _cfg;
        private readonly Mesures _mon;
        private readonly Frames _frames;
        private readonly NotifyIcon _tray;
        private readonly Bubble _bubble;
        private readonly System.Windows.Forms.Timer _tick, _anim;
        private readonly Mood? _forced;
        private Verdict _v;
        private Mood _shown = Mood.Ok, _candidate = Mood.Ok;
        private int _candCount, _frame;
        private string _lastTip;
        private readonly Dictionary<string, DateTime> _notified = new Dictionary<string, DateTime>();

        public TrayApp(Settings cfg, Mood? forced, bool showBubble)
        {
            _cfg = cfg; _forced = forced;
            _mon = new Mesures(cfg);
            int iconSize = Math.Max(16, System.Windows.Forms.SystemInformation.SmallIconSize.Width);
            _frames = new Frames(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "mascotte"), iconSize, 160);
            _bubble = new Bubble();

            var menu = new ContextMenuStrip();
            menu.Items.Add("Comment ça va ?", null, delegate { ShowBubble(); });
            menu.Items.Add("Ouvrir le dossier TempGauge", null, delegate
            {
                Process.Start("explorer.exe", "\"" + AppDomain.CurrentDomain.BaseDirectory + "\"");
            });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Quitter", null, delegate { ExitThread(); });

            _tray = new NotifyIcon { ContextMenuStrip = menu, Visible = true, Text = "TempGauge", Icon = _frames.IconObjs[Mood.Ok][0] };
            _tray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) { if (_bubble.Visible) _bubble.Hide(); else ShowBubble(); } };
            _tray.BalloonTipClicked += delegate { ShowBubble(); };

            _tick = new System.Windows.Forms.Timer { Interval = cfg.IntervalMs };
            _tick.Tick += delegate { Tick(); };
            _anim = new System.Windows.Forms.Timer { Interval = 60 };
            _anim.Tick += delegate { Animate(); };
            Tick(); _shown = _v.Mood;
            _tick.Start(); _anim.Start();
            if (showBubble) ShowBubble();
        }

        private void Tick()
        {
            _mon.Update();
            _v = Brain.Decide(_mon, _cfg);
            if (_forced.HasValue && _v.Mood != _forced.Value) _v = Demo(_forced.Value);
            // anti-clignotement : un nouvel etat doit tenir 3 mesures (sauf alerte, immediate)
            if (_v.Mood == _shown) _candCount = 0;
            else if (_v.Mood == Mood.Alerte || _v.Mood == _candidate && ++_candCount >= 3) { _shown = _v.Mood; _candCount = 0; _frame = 0; }
            else if (_v.Mood != _candidate) { _candidate = _v.Mood; _candCount = 1; }
            _anim.Interval = (_shown == Mood.Ok || _shown == Mood.Dodo) ? 100 : 60;   // 24 images : environ 2,4 s par cycle au calme, 1,4 s sinon

            string tip = _v.Title + (_mon.CpuTemp.HasValue ? " · " + Math.Round(_mon.CpuTemp.Value) + " °C" : "");
            if (tip.Length > 63) tip = tip.Substring(0, 63);
            if (tip != _lastTip) { _tray.Text = tip; _lastTip = tip; }
            if (_bubble.Visible) _bubble.SetText(_v, Brain.Details(_mon), _shown);

            if (_v.Urgent && !_forced.HasValue)
            {
                DateTime last;
                if (!_notified.TryGetValue(_v.UrgentKey, out last) || (DateTime.UtcNow - last).TotalHours >= 6)
                {
                    _notified[_v.UrgentKey] = DateTime.UtcNow;
                    _tray.ShowBalloonTip(15000, _v.Title, _v.Cause + "\n" + _v.Todo, ToolTipIcon.Warning);
                }
            }
        }

        // Mode verification : enregistre la bulle de chaque etat (texte de demonstration) en PNG.
        public void Capture(string dir)
        {
            Directory.CreateDirectory(dir); _anim.Stop(); _tick.Stop();
            foreach (Mood m in Enum.GetValues(typeof(Mood)))
            {
                var v = m == Mood.Ok ? Brain.Decide(_mon, _cfg) : Demo(m);
                if (m == Mood.Ok) v.Mood = Mood.Ok;
                _bubble.SetText(v, Brain.Details(_mon), m);
                _bubble.SetFrame(_frames.Big[m][1 % _frames.Big[m].Count]);
                _frames.Big[m][1 % _frames.Big[m].Count].Save(Path.Combine(dir, "image_" + m.ToString().ToLowerInvariant() + ".png"));
                _bubble.Show(); _bubble.Place(); Application.DoEvents();
                using (var b = new Bitmap(_bubble.Width, _bubble.Height))
                {
                    _bubble.DrawToBitmap(b, new Rectangle(0, 0, b.Width, b.Height));
                    b.Save(Path.Combine(dir, "bulle_" + m.ToString().ToLowerInvariant() + ".png"));
                }
                using (var ic = new Bitmap(64, 64))
                using (var g = Graphics.FromImage(ic))
                {
                    g.Clear(Color.FromArgb(32, 32, 32));
                    g.DrawIcon(_frames.IconObjs[m][1 % _frames.IconObjs[m].Count], 0, 0);
                    ic.Save(Path.Combine(dir, "icone_" + m.ToString().ToLowerInvariant() + ".png"));
                }
            }
            _bubble.Hide();
        }

        private Verdict Demo(Mood m)
        {
            var d = Brain.Decide(_mon, _cfg); d.Mood = m;
            switch (m)
            {
                case Mood.Effort: d.Title = "Je travaille fort"; d.What = "Le processeur, c'est le cerveau de ton ordi. Là, il a beaucoup de travail à faire."; d.Cause = "Chrome utilise beaucoup le processeur (78 °C)."; d.Todo = "Trop d'onglets ou une vidéo lourde : ferme ceux que tu n'utilises plus."; break;
                case Mood.Charge: d.Title = "Trop d'onglets ouverts"; d.What = "La mémoire, c'est la place de travail de ton ordi : tout ce qui est ouvert s'y trouve. Là, elle est presque pleine."; d.Cause = "Elle est pleine à 91 %. Chrome en prend le plus (5,0 Go)."; d.Todo = "Ferme les onglets de Chrome que tu n'utilises plus."; break;
                case Mood.Chaud: d.Title = "J'ai chaud !"; d.What = "Le processeur, c'est le cerveau de ton ordi. Là, il chauffe."; d.Cause = "Le processeur est à 92 °C. Ton projet de programmation me fait travailler fort."; d.Todo = "Pose l'ordi sur une table (pas sur le lit ni un coussin) pour que l'air passe."; break;
                case Mood.Alerte: d.Title = "Ton disque s'use"; d.What = "Le disque (SSD), c'est l'endroit où ton ordi range tes fichiers. Comme un pneu, il s'use avec le temps, et là il approche de la fin."; d.Cause = "Il a déjà servi à 92 % de sa durée de vie prévue."; d.Todo = "Copie tes fichiers importants maintenant (clé USB, disque externe ou OneDrive). Ensuite, prévois de changer le disque."; break;
                case Mood.Dodo: d.Title = "Je fais dodo"; d.What = "Ton ordi se repose : il n'y a rien à faire pour lui."; d.Cause = "Tu n'as rien touché depuis 12 minutes."; d.Todo = "Rien à faire. Bouge la souris pour me réveiller."; break;
            }
            return d;
        }

        private void Animate()
        {
            var icons = _frames.IconObjs[_shown];
            _frame = (_frame + 1) % icons.Count;
            _tray.Icon = icons[_frame];
            if (_bubble.Visible)
            {
                var big = _frames.Big[_shown];
                _bubble.SetFrame(big[_frame % big.Count]);
            }
        }

        private void ShowBubble()
        {
            _bubble.SetText(_v, Brain.Details(_mon), _shown);
            _bubble.SetFrame(_frames.Big[_shown][0]);
            _bubble.Pop();
        }

        protected override void ExitThreadCore()
        {
            _tick.Stop(); _anim.Stop();
            _tray.Visible = false; _tray.Dispose();
            _bubble.Dispose(); _frames.Dispose(); _mon.Close();
            base.ExitThreadCore();
        }
    }

    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            string dir = AppDomain.CurrentDomain.BaseDirectory;
            if (args.Length > 0 && args[0] == "--dump")
            {
                Mesures.Dump(args.Length > 1 ? args[1] : Path.Combine(Path.GetTempPath(), "TempGauge-dump.txt"));
                return;
            }
            if (args.Length > 1 && args[0] == "--capture")
            {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                var app = new TrayApp(Settings.Load(Path.Combine(dir, "TempGauge.ini")), Mood.Ok, false);
                Thread.Sleep(4500); Application.DoEvents();
                app.Capture(args[1]);
                app.ExitThread();
                return;
            }
            Mood? forced = null; bool show = false;
            for (int i = 0; i < args.Length; i++)
            {
                Mood m;
                if (args[i] == "--etat" && i + 1 < args.Length && Enum.TryParse(args[i + 1], true, out m)) forced = m;
                if (args[i] == "--bulle") show = true;
            }
            bool created;
            using (var mutex = new Mutex(true, forced.HasValue ? "Local\\TempGauge.Demo" : "Local\\TempGauge.SingleInstance", out created))
            {
                if (!created) return;
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new TrayApp(Settings.Load(Path.Combine(dir, "TempGauge.ini")), forced, show));
            }
        }
    }
}
