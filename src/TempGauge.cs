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

    internal sealed class Verdict
    {
        public Mood Mood; public string Title, Why, Todo; public bool Urgent; public string UrgentKey;
    }

    internal static class Brain
    {
        private static string Gb(long b) { return (b / 1073741824.0).ToString("0.0", CultureInfo.GetCultureInfo("fr-CA")) + " Go"; }
        private static string Cap(string s) { return string.IsNullOrEmpty(s) ? s : char.ToUpper(s[0]) + s.Substring(1); }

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
                    Title = "Ton disque (SSD) s'use",
                    Why = sick ? "Windows signale que ton disque n'est plus en bonne santé."
                        : wear ? "Ton disque a atteint " + Math.Round(m.SsdWear.Value) + " % de sa durée de vie prévue."
                        : "Ton disque n'a presque plus de réserve pour remplacer ses zones usées.",
                    Todo = "Copie tes fichiers importants maintenant (clé USB, disque externe ou OneDrive). Ensuite, prévois de changer le disque."
                };
            if (m.SsdTemp.HasValue && m.SsdTemp.Value >= c.SsdAlertC)
                return new Verdict
                {
                    Mood = Mood.Alerte, Urgent = true, UrgentKey = "ssdchaud",
                    Title = "Ton disque est brûlant",
                    Why = "Le SSD est à " + Math.Round(m.SsdTemp.Value) + " °C. Trop chaud, il peut perdre des données.",
                    Todo = "Enregistre ton travail, ferme les gros programmes et laisse l'ordi refroidir sur une table."
                };
            // 2. processeur trop chaud longtemps
            if (m.CpuHotSince != DateTime.MaxValue && (DateTime.UtcNow - m.CpuHotSince).TotalSeconds >= 30)
                return new Verdict
                {
                    Mood = Mood.Alerte, Urgent = true, UrgentKey = "cpuchaud",
                    Title = "Beaucoup trop chaud !",
                    Why = "Le processeur reste à " + t + " °C." + (top != null && top.Cpu > 15 ? " C'est surtout " + top.Name + " qui le fait forcer." : ""),
                    Todo = "Enregistre ton travail" + (top != null && top.Cpu > 15 ? " et ferme " + top.Name : "") +
                           ". Pose l'ordi sur une table, aérations dégagées."
                };
            // 3. chaud
            if (t >= c.RedMin || (m.SsdTemp.HasValue && m.SsdTemp.Value >= c.SsdHotC))
                return new Verdict
                {
                    Mood = Mood.Chaud, Title = "J'ai chaud !",
                    Why = (t >= c.RedMin ? "Le processeur est à " + t + " °C." : "Le disque est à " + Math.Round(m.SsdTemp.Value) + " °C.") +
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
                    Why = "La mémoire est pleine à " + m.RamPct + " %." + (big != null ? " " + Cap(big.Name) + " en prend le plus (" + Gb(big.Mem) + ")." : ""),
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
                    Why = who == null ? "Le processeur travaille beaucoup" + (t > 0 ? " (" + t + " °C)." : ".")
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
                return new Verdict { Mood = Mood.Dodo, Title = "Je fais dodo", Why = "Tu n'as rien touché depuis " + (int)m.IdleMin + " minutes.", Todo = "Rien à faire. Bouge la souris pour me réveiller." };
            return new Verdict
            {
                Mood = Mood.Ok, Title = "Tout va bien",
                Why = "Ton ordi est calme" + (t > 0 ? " (" + t + " °C)" : "") + " et ton disque est en forme.",
                Todo = "Rien à faire !"
            };
        }

        public static string Details(Mesures m)
        {
            var sb = new StringBuilder();
            var fr = CultureInfo.GetCultureInfo("fr-CA");
            sb.AppendLine("Processeur : " + (m.CpuTemp.HasValue ? Math.Round(m.CpuTemp.Value) + " °C" : "capteur indisponible") +
                          (m.CpuLoadAvg.HasValue ? ", occupé à " + Math.Round(m.CpuLoadAvg.Value) + " %" : ""));
            sb.AppendLine("Mémoire : " + m.RamPct + " % utilisée sur " + Math.Round(m.RamTotalGb) + " Go");
            sb.Append("Disque (" + m.SsdName + ") : ");
            sb.Append(m.SsdTemp.HasValue ? Math.Round(m.SsdTemp.Value) + " °C" : "temp. inconnue");
            if (m.SsdWear.HasValue) sb.Append(", usure " + Math.Round(m.SsdWear.Value) + " %");
            if (m.SsdSpare.HasValue) sb.Append(", réserve " + Math.Round(m.SsdSpare.Value) + " %");
            sb.AppendLine();
            sb.AppendLine("Santé du disque selon Windows : " + (m.SsdHealth == "Healthy" ? "bonne" : m.SsdHealth == "Warning" ? "AVERTISSEMENT" : m.SsdHealth == "Unhealthy" ? "EN PANNE" : "inconnue"));
            sb.AppendLine();
            sb.AppendLine("Ce qui fait le plus travailler le processeur :");
            foreach (var a in m.Apps.OrderByDescending(x => x.Cpu).Take(3))
                sb.AppendLine("  • " + Cap(a.Name) + " : " + a.Cpu.ToString("0", fr) + " %");
            sb.AppendLine("Ce qui prend le plus de mémoire :");
            foreach (var a in m.Apps.OrderByDescending(x => x.Mem).Take(3))
                sb.AppendLine("  • " + Cap(a.Name) + " : " + Gb(a.Mem));
            return sb.ToString().TrimEnd();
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

    // ------------------------------------------------------------------ bulle au clic
    internal sealed class Bubble : Form
    {
        private readonly PictureBox _pic;
        private readonly Label _title, _why, _todo, _details;
        private readonly LinkLabel _more;
        private readonly Button _ok;

        public Bubble()
        {
            AutoScaleMode = AutoScaleMode.Dpi; AutoScaleDimensions = new SizeF(96f, 96f);
            FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true; StartPosition = FormStartPosition.Manual;
            BackColor = Color.FromArgb(250, 250, 250); Font = new Font("Segoe UI", 10f);
            Width = 400; Padding = new Padding(14);
            _pic = new PictureBox { Left = 12, Top = 12, Width = 112, Height = 112, SizeMode = PictureBoxSizeMode.Zoom };
            _title = new Label { Left = 132, Top = 16, Width = 256, Height = 30, Font = new Font("Segoe UI Semibold", 14f), ForeColor = Color.FromArgb(25, 25, 25) };
            _why = new Label { Left = 132, Top = 48, Width = 256, AutoSize = false, ForeColor = Color.FromArgb(60, 60, 60) };
            _todo = new Label { Left = 132, Width = 256, AutoSize = false, Font = new Font("Segoe UI Semibold", 10f), ForeColor = Color.FromArgb(0, 95, 184) };
            _more = new LinkLabel { Left = 132, Width = 120, Height = 22, Text = "Détails ▾", LinkColor = Color.FromArgb(90, 90, 90) };
            _details = new Label { Left = 16, Width = 372, AutoSize = false, Visible = false, ForeColor = Color.FromArgb(70, 70, 70), Font = new Font("Segoe UI", 9f) };
            _ok = new Button { Width = 80, Height = 30, Text = "OK", FlatStyle = FlatStyle.System };
            _ok.Click += delegate { Hide(); };
            _more.LinkClicked += delegate { _details.Visible = !_details.Visible; _more.Text = _details.Visible ? "Détails ▴" : "Détails ▾"; Relayout(); };
            Controls.AddRange(new Control[] { _pic, _title, _why, _todo, _more, _details, _ok });
            // juste apres un clic dans la barre des taches, Windows lui rend le focus : on ignore ce premier retour.
            Deactivate += delegate { if (unchecked(Environment.TickCount - ShownAt) > 600) Hide(); };
            KeyPreview = true; KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) Hide(); };
        }

        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr h);
        public int ShownAt;
        public void Pop() { ShownAt = Environment.TickCount; Show(); Place(); SetForegroundWindow(Handle); Activate(); }
        public void SetFrame(Image img) { _pic.Image = img; }

        public void SetText(Verdict v, string details)
        {
            _title.Text = v.Title; _why.Text = v.Why; _todo.Text = "→ " + v.Todo; _details.Text = details;
            Relayout();
        }

        private int TextH(Label l, int w)
        {
            return TextRenderer.MeasureText(l.Text, l.Font, new Size(w, 2000), TextFormatFlags.WordBreak).Height + 4;
        }
        private void Relayout()
        {
            float k = DeviceDpi / 96f; int w = (int)(256 * k);
            _why.Height = TextH(_why, w); _todo.Top = _why.Bottom + (int)(6 * k); _todo.Height = TextH(_todo, w);
            int y = Math.Max(_todo.Bottom, _pic.Bottom) + (int)(8 * k);
            _more.Top = y; y = _more.Bottom + (int)(4 * k);
            if (_details.Visible) { _details.Top = y; _details.Height = TextH(_details, _details.Width); y = _details.Bottom + (int)(6 * k); }
            _ok.Left = ClientSize.Width - _ok.Width - (int)(14 * k); _ok.Top = _more.Top - (int)(4 * k);
            Height = y + (int)(10 * k);
            Place();
        }

        public void Place()
        {
            var wa = Screen.PrimaryScreen.WorkingArea;
            Left = wa.Right - Width - 12; Top = wa.Bottom - Height - 12;
            using (var gp = new GraphicsPath())
            {
                int r = (int)(16 * DeviceDpi / 96f);
                gp.AddArc(0, 0, r, r, 180, 90); gp.AddArc(Width - r, 0, r, r, 270, 90);
                gp.AddArc(Width - r, Height - r, r, r, 0, 90); gp.AddArc(0, Height - r, r, r, 90, 90); gp.CloseFigure();
                Region = new Region(gp);
            }
        }
        protected override bool ShowWithoutActivation { get { return false; } }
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
            if (_bubble.Visible) _bubble.SetText(_v, Brain.Details(_mon));

            if (_v.Urgent && !_forced.HasValue)
            {
                DateTime last;
                if (!_notified.TryGetValue(_v.UrgentKey, out last) || (DateTime.UtcNow - last).TotalHours >= 6)
                {
                    _notified[_v.UrgentKey] = DateTime.UtcNow;
                    _tray.ShowBalloonTip(15000, _v.Title, _v.Why + "\n" + _v.Todo, ToolTipIcon.Warning);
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
                _bubble.SetText(v, Brain.Details(_mon));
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
                case Mood.Effort: d.Title = "Je travaille fort"; d.Why = "Chrome utilise beaucoup le processeur (78 °C)."; d.Todo = "Trop d'onglets ou une vidéo lourde : ferme ceux que tu n'utilises plus."; break;
                case Mood.Charge: d.Title = "Trop d'onglets ouverts"; d.Why = "La mémoire est pleine à 91 %. Chrome en prend le plus (5,0 Go)."; d.Todo = "Ferme les onglets de Chrome que tu n'utilises plus."; break;
                case Mood.Chaud: d.Title = "J'ai chaud !"; d.Why = "Le processeur est à 92 °C. Ton projet de programmation me fait travailler fort."; d.Todo = "Pose l'ordi sur une table (pas sur le lit ni un coussin) pour que l'air passe."; break;
                case Mood.Alerte: d.Title = "Ton disque (SSD) s'use"; d.Why = "Ton disque a atteint 92 % de sa durée de vie prévue."; d.Todo = "Copie tes fichiers importants maintenant (clé USB, disque externe ou OneDrive). Ensuite, prévois de changer le disque."; break;
                case Mood.Dodo: d.Title = "Je fais dodo"; d.Why = "Tu n'as rien touché depuis 12 minutes."; d.Todo = "Rien à faire. Bouge la souris pour me réveiller."; break;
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
            _bubble.SetText(_v, Brain.Details(_mon));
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
