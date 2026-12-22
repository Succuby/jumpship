// JumpShip engine: scans the old PC, checks what fits the new one, pairs the two with a code,
// and moves apps (through winget), settings, logins and caches over the home network.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Management;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace JumpShip
{
    // ---------------------------------------------------------------- what travels between the PCs
    public class Item
    {
        public string Id { get; set; }
        public string Kind { get; set; }       // app, manual, settings, login, cache
        public string Name { get; set; }
        public string Publisher { get; set; }
        public string Version { get; set; }
        public string PackageId { get; set; }  // winget id
        public string Source { get; set; }     // winget or msstore
        public string Link { get; set; }
        public string Root { get; set; }       // R roaming, L local, U profile, D documents, W wifi export
        public string Rel { get; set; }
        public bool Single { get; set; }       // one file instead of a folder
        public long Size { get; set; }
        public string ForApp { get; set; }     // Id of the app these settings belong to
        public bool Chromium { get; set; }      // a Chrome-family profile: its cookie/password key is re-wrapped for the new PC
        public string Note { get; set; }
    }

    public class Manifest
    {
        public string Pc { get; set; }
        public string Hardware { get; set; }
        public bool NoWinget { get; set; }
        public List<Item> Items { get; set; }
        public Manifest() { Items = new List<Item>(); }
    }

    static class Util
    {
        public static string Json(object o) { return new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(o); }
        public static T Parse<T>(string s) { return new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<T>(s); }
        public static byte[] Utf(string s) { return Encoding.UTF8.GetBytes(s); }
        public static string Str(byte[] b) { return Encoding.UTF8.GetString(b); }
        public static string Norm(string s) { return Regex.Replace((s ?? "").ToLowerInvariant(), "[^a-z0-9]", ""); }

        public static string Size(long b)
        {
            if (b >= 1L << 30) return (b / (double)(1L << 30)).ToString("0.0") + " GB";
            if (b >= 1L << 20) return (b / (double)(1L << 20)).ToString("0") + " MB";
            return Math.Max(1, b / 1024) + " KB";
        }

        public static string RootPath(string root)
        {
            switch (root)
            {
                case "R": return Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                case "L": return Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                case "U": return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                case "D": return Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                case "W": return WifiDir;
            }
            throw new InvalidDataException("Unknown folder kind");
        }

        public static string DataDir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "JumpShip"); } }
        public static string WifiDir { get { return Path.Combine(DataDir, "wifi"); } }

        /// <summary>Joins a path that came from the other PC, and refuses anything that leaves the folder.</summary>
        public static string SafeJoin(string root, string rel)
        {
            if (string.IsNullOrEmpty(rel) || rel.IndexOf(':') >= 0 || Path.IsPathRooted(rel)) throw new InvalidDataException("Bad path");
            if (rel.Split('\\', '/').Any(p => p.Trim(' ', '.').Length == 0 || Regex.IsMatch(p, @"^[^.]{1,8}~\d"))) throw new InvalidDataException("Bad path");
            string full = Path.GetFullPath(Path.Combine(root, rel)), top = Path.GetFullPath(root).TrimEnd('\\') + "\\";
            if (!full.StartsWith(top, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Bad path");
            return full;
        }

        /// <summary>Runs a console program hidden and returns its exit code.</summary>
        public static int Run(string exe, string args, out string output, int timeoutMs)
        {
            var sb = new StringBuilder();
            var psi = new ProcessStartInfo(exe, args)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
            };
            using (var p = new Process { StartInfo = psi })
            {
                p.OutputDataReceived += (s, e) => { if (e.Data != null) lock (sb) sb.AppendLine(e.Data); };
                p.ErrorDataReceived += (s, e) => { };
                p.Start(); p.BeginOutputReadLine(); p.BeginErrorReadLine();
                if (!p.WaitForExit(timeoutMs)) { try { p.Kill(); } catch { } output = ""; return -1; }
                p.WaitForExit(5000);
                lock (sb) output = sb.ToString();
                return p.ExitCode;
            }
        }
    }

    // ---------------------------------------------------------------- winget
    static class Winget
    {
        const int AlreadyInstalled = unchecked((int)0x8A150061), NoUpgrade = unchecked((int)0x8A15002B), NoInstaller = unchecked((int)0x8A150010),
            NotFound = unchecked((int)0x8A150014), NoAdmin = unchecked((int)0x8A150056), RebootToFinish = unchecked((int)0x8A150109),
            NewerInstalled = unchecked((int)0x8A15010D), NotSupported = unchecked((int)0x8A150112);

        public static bool ProhibitsAdmin(int code) { return code == NoAdmin; }

        public static string Exe
        {
            get
            {
                string p = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\WindowsApps\winget.exe");
                return File.Exists(p) ? p : "winget.exe";
            }
        }

        public static bool Available()
        {
            try { string o; return Util.Run(Exe, "--version", out o, 30000) == 0; } catch { return false; }
        }

        public static bool ValidId(string id) { return id != null && id.Length < 200 && Regex.IsMatch(id, @"^[\p{L}\p{N}][\p{L}\p{N}.+_\-]*\z"); }

        /// <summary>Everything installed here that winget knows how to install elsewhere.</summary>
        public static List<Item> Installed()
        {
            var res = new List<Item>();
            Directory.CreateDirectory(Util.DataDir);
            string file = Path.Combine(Util.DataDir, "export-" + Guid.NewGuid().ToString("N") + ".json"), o;
            try
            {
                Util.Run(Exe, "export -o \"" + file + "\" --include-versions --accept-source-agreements --disable-interactivity", out o, 300000);
                if (!File.Exists(file)) return res;
                var root = Util.Parse<Dictionary<string, object>>(File.ReadAllText(file, Encoding.UTF8));
                object srcs;
                if (!root.TryGetValue("Sources", out srcs)) return res;
                foreach (Dictionary<string, object> s in (System.Collections.IEnumerable)srcs)
                {
                    string src = "winget"; object v;
                    var det = s.TryGetValue("SourceDetails", out v) ? v as Dictionary<string, object> : null;
                    if (det != null && det.TryGetValue("Name", out v)) src = v as string;
                    if (src != "winget" && src != "msstore") continue;     // private sources do not exist on the new PC
                    if (!s.TryGetValue("Packages", out v)) continue;
                    foreach (Dictionary<string, object> p in (System.Collections.IEnumerable)v)
                    {
                        object id, ver;
                        if (!p.TryGetValue("PackageIdentifier", out id) || !ValidId(id as string)) continue;
                        p.TryGetValue("Version", out ver);
                        if (res.Any(x => x.PackageId == (string)id)) continue;
                        res.Add(new Item { Id = "app|" + id, Kind = "app", PackageId = (string)id, Source = src, Version = ver as string, Name = (string)id });
                    }
                }
            }
            finally { try { File.Delete(file); } catch { } }

            // The export has ids only; the table from "winget list" has the readable names (long ones cut with an ellipsis).
            Util.Run(Exe, "list --accept-source-agreements --disable-interactivity", out o, 300000);
            var lines = o.Split('\n').Select(l => l.TrimEnd()).ToArray();
            foreach (var it in res)
                foreach (var line in lines)
                {
                    int at = line.IndexOf(" " + it.PackageId + " ", StringComparison.OrdinalIgnoreCase);
                    if (at < 0)
                    {
                        var m = Regex.Match(line, @" (\S{6,})\u2026 ");
                        if (m.Success && it.PackageId.StartsWith(m.Groups[1].Value, StringComparison.OrdinalIgnoreCase)) at = m.Index;
                    }
                    if (at <= 0) continue;
                    string name = line.Substring(0, at).Trim().TrimEnd('\u2026').Trim();
                    if (name.Length > 0) it.Name = name;
                    break;
                }
            return res;
        }

        public static int Install(string source, string id)
        {
            if (!ValidId(id) || (source != "winget" && source != "msstore")) return NotFound;
            string o;
            return Util.Run(Exe, "install --id \"" + id + "\" --exact --source " + source +
                " --silent --accept-package-agreements --accept-source-agreements --disable-interactivity", out o, 45 * 60 * 1000);
        }

        public static bool Ok(int c) { return c == 0 || c == AlreadyInstalled || c == NoUpgrade || c == RebootToFinish || c == NewerInstalled; }

        public static string Explain(int c)
        {
            if (c == 0) return "Aboard";
            if (c == AlreadyInstalled || c == NoUpgrade || c == NewerInstalled) return "Already aboard";
            if (c == RebootToFinish) return "Aboard, restart to finish";
            if (c == NoInstaller || c == NotSupported) return "Does not fit this PC";
            if (c == NotFound) return "No longer offered";
            if (c == -1) return "Took too long";
            return "Failed (0x" + c.ToString("X8") + ")";
        }
    }

    // ---------------------------------------------------------------- one admin prompt for the whole crew
    /// <summary>An elevated copy of this program that installs winget packages on request, so Windows asks once instead of once per app.</summary>
    class Deckhand : IDisposable
    {
        NamedPipeServerStream pipe; StreamReader rd; StreamWriter wr;

        public static Deckhand Start()
        {
            var d = new Deckhand(); string name = "JumpShip-" + Guid.NewGuid().ToString("N");
            try
            {
                d.pipe = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                var ar = d.pipe.BeginWaitForConnection(null, null);
                using (Process.Start(new ProcessStartInfo(System.Reflection.Assembly.GetExecutingAssembly().Location, "--deckhand " + name)
                    { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden })) { }
                if (!ar.AsyncWaitHandle.WaitOne(60000)) { d.Dispose(); return null; }
                d.pipe.EndWaitForConnection(ar);
                d.rd = new StreamReader(d.pipe); d.wr = new StreamWriter(d.pipe) { AutoFlush = true };
                // If another account's admin password was used, its apps would land in the wrong profile.
                if (d.rd.ReadLine() != WindowsIdentity.GetCurrent().User.Value) { d.Dispose(); return null; }
                return d;
            }
            catch { d.Dispose(); return null; }     // the prompt was declined
        }

        public int Install(string source, string id)
        {
            wr.WriteLine(source + "|" + id);
            string r = rd.ReadLine(); int code;
            if (r == null || !int.TryParse(r, out code)) throw new IOException("The installer helper stopped");
            return code;
        }

        public void Dispose() { try { if (pipe != null) pipe.Dispose(); } catch { } }

        /// <summary>The elevated side. It only ever installs winget packages by id.</summary>
        public static void Serve(string name)
        {
            if (!Regex.IsMatch(name, @"^JumpShip-[0-9a-f]{32}\z")) return;
            using (var p = new NamedPipeClientStream(".", name, PipeDirection.InOut))
            {
                p.Connect(30000);
                var r = new StreamReader(p); var w = new StreamWriter(p) { AutoFlush = true };
                w.WriteLine(WindowsIdentity.GetCurrent().User.Value);
                string line;
                while ((line = r.ReadLine()) != null)
                {
                    var a = line.Split('|'); int code;
                    try { code = a.Length == 2 ? Winget.Install(a[0], a[1]) : -2; } catch { code = -2; }
                    w.WriteLine(code);
                }
            }
        }
    }

    // ---------------------------------------------------------------- does it fit this PC?
    class Hardware
    {
        public readonly HashSet<string> Tags = new HashSet<string> { "always" };
        public string Summary = "";

        static IEnumerable<ManagementBaseObject> Query(string q)
        {
            try { using (var s = new ManagementObjectSearcher(q)) return s.Get().Cast<ManagementBaseObject>().ToList(); }
            catch { return new List<ManagementBaseObject>(); }
        }

        public static Hardware Detect()
        {
            var h = new Hardware(); var parts = new List<string>();
            foreach (var c in Query("SELECT Name,Manufacturer FROM Win32_Processor"))
            {
                string m = (c["Manufacturer"] as string) ?? "", v = m.Contains("Intel") ? "intel" : m.Contains("AMD") ? "amd" : null;
                if (v != null) { h.Tags.Add("cpu:" + v); h.Tags.Add("any:" + v); }
                parts.Add(((c["Name"] as string) ?? "").Trim());
            }
            foreach (var g in Query("SELECT Name,PNPDeviceID FROM Win32_VideoController"))
            {
                string id = ((g["PNPDeviceID"] as string) ?? "").ToUpperInvariant();
                string v = id.Contains("VEN_10DE") ? "nvidia" : id.Contains("VEN_1002") || id.Contains("VEN_1022") ? "amd" : id.Contains("VEN_8086") ? "intel" : null;
                if (v == null) continue;
                h.Tags.Add("gpu:" + v); h.Tags.Add("any:" + v); parts.Add(g["Name"] as string);
            }
            string oem = "";
            foreach (var c in Query("SELECT Manufacturer,Model FROM Win32_ComputerSystem")) oem += " " + c["Manufacturer"] + " " + c["Model"];
            foreach (var c in Query("SELECT Manufacturer FROM Win32_BaseBoard")) oem += " " + c["Manufacturer"];
            foreach (var r in Compat.Rules) if (r.Need.StartsWith("oem:") && r.Oem.IsMatch(oem)) h.Tags.Add(r.Need);
            foreach (var d in Query("SELECT DeviceID FROM Win32_PnPEntity WHERE DeviceID LIKE '%VID[_]%'"))
            {
                var m = Regex.Match((d["DeviceID"] as string) ?? "", "VID_([0-9A-F]{4})", RegexOptions.IgnoreCase);
                if (m.Success) h.Tags.Add("usb:" + m.Groups[1].Value.ToUpperInvariant());
            }
            h.Summary = string.Join(" \u00b7 ", parts.Where(x => !string.IsNullOrEmpty(x)).Distinct());
            return h;
        }
    }

    class Verdict { public bool Blocked; public bool Warn; public string Why; }

    static class Compat
    {
        public class Rule
        {
            public Regex Match, Oem; public string Need, Why; public bool Hard;
            public Rule(string re, string need, bool hard, string why, string oem = null)
            {
                Match = new Regex(re, RegexOptions.IgnoreCase); Need = need; Hard = hard; Why = why;
                Oem = new Regex(oem ?? "$^", RegexOptions.IgnoreCase);
            }
        }

        // First match wins. "Hard" rules can't be ticked; the others start unticked with a warning.
        public static readonly Rule[] Rules =
        {
            new Rule(@"geforce ?now", "always", false, ""),        // streams games, runs on any card
            new Rule(@"nvidia|geforce|\bcuda\b|physx|\bnsight\b", "gpu:nvidia", true, "Needs an NVIDIA graphics card"),
            new Rule(@"adrenalin|radeon|\bAMD Software\b|AMD Install Manager", "gpu:amd", true, "Needs an AMD graphics card"),
            new Rule(@"ryzen|AMD Chipset|\bAMD\b.*(processor|cpu|uprof)", "cpu:amd", true, "Needs an AMD processor"),
            new Rule(@"\bAMD\b|Advanced Micro Devices", "any:amd", true, "Needs AMD hardware"),
            new Rule(@"\bIntel\b.*(graphics|\barc\b)", "gpu:intel", true, "Needs Intel graphics"),
            new Rule(@"Extreme Tuning Utility|\bIntel\b.*(processor|chipset|management engine|turbo)", "cpu:intel", true, "Needs an Intel processor"),
            new Rule(@"\bIntel\b", "any:intel", true, "Needs Intel hardware"),
            new Rule(@"\bdell\b|alienware", "oem:dell", false, "Made for Dell PCs", "dell|alienware"),
            new Rule(@"\bHP\b|\bomen\b|Hewlett", "oem:hp", false, "Made for HP PCs", @"\bHP\b|hewlett"),
            new Rule(@"lenovo|\blegion\b", "oem:lenovo", false, "Made for Lenovo PCs", "lenovo"),
            new Rule(@"\bASUS|armoury crate|\bROG\b", "oem:asus", false, "Made for ASUS hardware", "asus"),
            new Rule(@"\bMSI (center|dragon)|dragon center", "oem:msi", false, "Made for MSI hardware", @"micro-star|\bmsi\b"),
            new Rule(@"\bacer\b|predatorsense|nitrosense", "oem:acer", false, "Made for Acer PCs", "acer"),
            new Rule(@"gigabyte|\baorus\b", "oem:gigabyte", false, "Made for Gigabyte hardware", "gigabyte"),
            new Rule(@"\basrock\b", "oem:asrock", false, "Made for ASRock boards", "asrock"),
            new Rule(@"\brazer\b", "usb:1532", false, "No Razer device plugged in"),
            new Rule(@"logitech|\blogi\b|\bghub\b", "usb:046D", false, "No Logitech device plugged in"),
            new Rule(@"corsair\b|\bicue\b", "usb:1B1C", false, "No Corsair device plugged in"),
            new Rule(@"steelseries", "usb:1038", false, "No SteelSeries device plugged in"),
            new Rule(@"elgato|stream deck", "usb:0FD9", false, "No Elgato device plugged in"),
            new Rule(@"\bwacom\b", "usb:056A", false, "No Wacom tablet plugged in"),
            new Rule(@"^(?!.*(odbc|ole db|jdbc|\bsql\b)).*\b(drivers?|chipset)\b", "never", true, "Driver for the old PC. Windows Update brings the right one")
        };

        public static Verdict Check(Item it, Hardware hw)
        {
            string text = it.Name + " | " + it.Publisher + " | " + (it.PackageId ?? "").Replace('.', ' ') + " | " + (it.Rel ?? "").Replace('\\', ' ');
            foreach (var r in Rules)
            {
                if (!r.Match.IsMatch(text)) continue;
                if (hw.Tags.Contains(r.Need)) return new Verdict();
                return new Verdict { Blocked = r.Hard, Warn = !r.Hard, Why = r.Why };
            }
            return new Verdict();
        }
    }

    // ---------------------------------------------------------------- reading folders
    static class Files
    {
        // The only things left behind: built for the old graphics card (and glitchy on another), or pure rubbish.
        // Everything else travels, caches included, so the new PC is a true copy and nothing needs setting up again.
        static readonly HashSet<string> SkipDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { "GPUCache", "ShaderCache", "GrShaderCache", "GraphiteDawnCache", "DawnCache", "DawnGraphiteCache", "DawnWebGPUCache", "DXCache", "GLCache", "D3DSCache",
              "Crashpad", "Crash Reports", "CrashDumps", "Crashes", "Temp", "tmp", "logs", "log" };
        // Lock files pin a database to the running app; copying one can corrupt the copy or block the app on the new PC.
        static readonly HashSet<string> SkipFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { "LOCK", "lockfile", "parent.lock", "SingletonLock", "SingletonCookie", "SingletonSocket" };
        static readonly HashSet<string> Programs = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".exe", ".dll", ".msi", ".sys", ".msix", ".crdownload" };

        /// <summary>Calls back with every file to copy (the file, and its path relative to the folder).</summary>
        public static void Walk(string dir, Action<FileInfo, string> found) { Walk(new DirectoryInfo(dir), "", found); }

        static void Walk(DirectoryInfo d, string rel, Action<FileInfo, string> found)
        {
            FileSystemInfo[] all;
            try { all = d.GetFileSystemInfos(); } catch { return; }
            foreach (var e in all)
            {
                if ((e.Attributes & FileAttributes.ReparsePoint) != 0) continue;    // links and cloud placeholders
                string r = rel.Length == 0 ? e.Name : rel + "\\" + e.Name;
                var sub = e as DirectoryInfo;
                if (sub != null) { if (!SkipDirs.Contains(e.Name)) Walk(sub, r, found); }
                else if (!SkipFiles.Contains(e.Name) && !e.Name.EndsWith(".lock", StringComparison.OrdinalIgnoreCase) && !Programs.Contains(e.Extension)) found((FileInfo)e, r);
            }
        }

        public static long Measure(string dir)
        {
            long n = 0; Walk(dir, (f, r) => { try { n += f.Length; } catch { } }); return n;
        }

        public static bool HasProgram(string dir)
        {
            try
            {
                if (Directory.EnumerateFiles(dir, "*.exe").Any()) return true;
                foreach (var s in Directory.EnumerateDirectories(dir)) { try { if (Directory.EnumerateFiles(s, "*.exe").Any()) return true; } catch { } }
            }
            catch { }
            return false;
        }
    }

    // ---------------------------------------------------------------- browser logins survive the move
    /// <summary>
    /// Chrome, Edge, Brave, Vivaldi and Opera lock each profile's cookies and saved passwords with a key that Windows
    /// seals to the old PC's account (DPAPI). Copying the files alone would leave them unreadable, so JumpShip unwraps
    /// that key on the old PC and re-wraps it with the new PC's own DPAPI. The cookies and passwords then open as if
    /// they had always lived there, and the user stays signed in.
    /// </summary>
    static class Chromium
    {
        static readonly byte[] Tag = Encoding.ASCII.GetBytes("DPAPI");
        static readonly Regex Rx = new Regex("\"encrypted_key\"\\s*:\\s*\"([^\"]+)\"");

        /// <summary>On the old PC: every profile key inside a folder, as rel-path -> base64 of the raw key.</summary>
        public static Dictionary<string, string> Keys(string folder)
        {
            var map = new Dictionary<string, string>();
            string root; try { root = Path.GetFullPath(folder).TrimEnd('\\'); } catch { return map; }
            string[] files;
            try { files = Directory.GetFiles(folder, "Local State", SearchOption.AllDirectories); } catch { return map; }
            foreach (var f in files)
                try
                {
                    var key = Unwrap(f); if (key == null) continue;
                    map[Path.GetFullPath(f).Substring(root.Length + 1)] = Convert.ToBase64String(key);
                }
                catch { }
            return map;
        }

        static byte[] Unwrap(string localState)
        {
            string raw; try { raw = File.ReadAllText(localState); } catch { return null; }
            var m = Rx.Match(raw); if (!m.Success) return null;
            byte[] blob; try { blob = Convert.FromBase64String(m.Groups[1].Value); } catch { return null; }
            if (blob.Length <= Tag.Length) return null;
            for (int i = 0; i < Tag.Length; i++) if (blob[i] != Tag[i]) return null;
            var dp = new byte[blob.Length - Tag.Length]; Buffer.BlockCopy(blob, Tag.Length, dp, 0, dp.Length);
            try { return ProtectedData.Unprotect(dp, null, DataProtectionScope.CurrentUser); } catch { return null; }
        }

        /// <summary>On the new PC: re-wrap the key with this account's DPAPI so the copied cookies and passwords open here.</summary>
        public static bool ReKey(string localState, byte[] key)
        {
            string raw; try { raw = File.ReadAllText(localState); } catch { return false; }
            if (!Rx.IsMatch(raw)) return false;
            byte[] wrapped;
            try { wrapped = ProtectedData.Protect(key, null, DataProtectionScope.CurrentUser); } catch { return false; }
            var full = new byte[Tag.Length + wrapped.Length];
            Buffer.BlockCopy(Tag, 0, full, 0, Tag.Length); Buffer.BlockCopy(wrapped, 0, full, Tag.Length, wrapped.Length);
            string b64 = Convert.ToBase64String(full);
            try { File.WriteAllText(localState, Rx.Replace(raw, m => "\"encrypted_key\":\"" + b64 + "\"", 1)); return true; } catch { return false; }
        }
    }

    // ---------------------------------------------------------------- the old PC's inventory
    static class Scanner
    {
        static readonly HashSet<string> SkipRoaming = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { "Microsoft", "Mozilla", "Thunderbird", "Opera Software", "JumpShip", "npm", "npm-cache", "Python", "Identities" };
        static readonly HashSet<string> SkipLocal = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { "Microsoft", "Packages", "Temp", "Programs", "Package Cache", "Google", "BraveSoftware", "Vivaldi", "Mozilla", "Thunderbird", "Opera Software",
              "JumpShip", "SquirrelTemp", "VirtualStore", "Publishers", "Comms", "ConnectedDevicesPlatform", "npm-cache", "pip" };

        public static Manifest Scan(Action<string> say)
        {
            var m = new Manifest { Pc = Environment.MachineName };
            say("Reading the hardware");
            m.Hardware = Hardware.Detect().Summary;

            say("Calling the roll: apps that can be installed for you");
            var apps = new List<Item>();
            if (Winget.Available()) apps = Winget.Installed(); else m.NoWinget = true;
            var browsers = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                { "Google", "Microsoft", "BraveSoftware", "Vivaldi", "Opera Software", "Mozilla", "Thunderbird" };

            say("Calling the roll: everything else");
            foreach (var r in Registered())
            {
                string n = Util.Norm(r.Name);
                var twin = apps.FirstOrDefault(a => a.Kind == "app" && SameName(n, Util.Norm(a.Name)));
                if (twin != null) { if (string.IsNullOrEmpty(twin.Publisher)) twin.Publisher = r.Publisher; continue; }
                if (apps.Any(a => a.Kind == "manual" && Util.Norm(a.Name) == n)) continue;
                apps.Add(r);
            }
            m.Items.AddRange(apps.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase));

            foreach (var root in new[] { "R", "L" })
            {
                string[] dirs;
                try { dirs = Directory.GetDirectories(Util.RootPath(root)); } catch { continue; }
                foreach (var dir in dirs)
                {
                    string name = Path.GetFileName(dir);
                    if (name.StartsWith(".") || (root == "R" ? SkipRoaming : SkipLocal).Contains(name)) continue;
                    try { if ((File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0) continue; } catch { continue; }
                    if (browsers.Contains(name)) continue;    // browsers are offered whole, as logins, further down
                    var app = Owner(name, apps);
                    if (root == "L" && (app == null || Files.HasProgram(dir))) continue;   // local folders often hold the program itself
                    say("Opening the sea chests: " + name);
                    string label = app != null && Util.Norm(app.Name) != Util.Norm(name) ? app.Name + " (" + name + ")" : name;
                    Add(m, "settings", root, name, label, app, false, null);
                }
            }

            say("Looking for browsers and keys");
            // Whole browser profiles: cookies, sessions, saved passwords, extensions, bookmarks, history. Re-keyed on arrival.
            Browser(m, "L", @"Google\Chrome\User Data", "Chrome", Owner("Chrome", apps));
            Browser(m, "L", @"Microsoft\Edge\User Data", "Edge", Owner("Edge", apps));
            Browser(m, "L", @"BraveSoftware\Brave-Browser\User Data", "Brave", Owner("Brave", apps));
            Browser(m, "L", @"Vivaldi\User Data", "Vivaldi", Owner("Vivaldi", apps));
            Browser(m, "R", @"Opera Software\Opera Stable", "Opera", Owner("Opera", apps));
            Browser(m, "R", @"Opera Software\Opera GX Stable", "Opera GX", Owner("Opera", apps));
            Add(m, "login", "R", @"Mozilla\Firefox", "Firefox (bookmarks, passwords, signed-in sites)", Owner("Firefox", apps), false, "Close Firefox on both PCs first");
            Add(m, "login", "R", "Thunderbird", "Thunderbird (accounts, passwords, mail)", Owner("Thunderbird", apps), false, "Close Thunderbird on both PCs first");
            Add(m, "login", "U", ".ssh", "SSH keys", null, false, "Private keys. Only for a PC you own");
            Add(m, "login", "U", ".aws", "AWS command line logins", null, false, null);
            Add(m, "login", "U", ".kube", "Kubernetes logins", null, false, null);
            Add(m, "login", "U", ".npmrc", "npm login", null, true, null);
            Add(m, "settings", "U", ".gitconfig", "Git settings", Owner("Git", apps), true, null);
            Add(m, "settings", "D", "My Games", "Game saves and settings (My Games)", null, false, null);
            Add(m, "settings", "U", "Saved Games", "Game saves (Saved Games)", null, false, null);
            return m;
        }

        static bool SameName(string a, string b)
        {
            return a == b || (b.Length >= 8 && a.StartsWith(b)) || (a.Length >= 8 && b.StartsWith(a));
        }

        static Item Owner(string folder, List<Item> apps)
        {
            string f = Util.Norm(folder);
            if (f.Length < 3) return null;
            var hit = apps.FirstOrDefault(a => Util.Norm(a.Name) == f)
                ?? apps.FirstOrDefault(a => a.PackageId != null && a.PackageId.Split('.').Skip(1).Any(p => Util.Norm(p) == f));
            if (hit != null || f.Length < 4) return hit;
            return apps.FirstOrDefault(a => Util.Norm(a.Name).StartsWith(f)) ?? apps.FirstOrDefault(a => Util.Norm(a.Name).Length >= 4 && f.StartsWith(Util.Norm(a.Name)));
        }

        static void Add(Manifest m, string kind, string root, string rel, string name, Item app, bool single, string note)
        {
            try
            {
                string p = Path.Combine(Util.RootPath(root), rel); long size;
                if (single) { if (!File.Exists(p)) return; size = new FileInfo(p).Length; }
                else { if (!Directory.Exists(p)) return; size = Files.Measure(p); }
                if (size == 0) return;
                m.Items.Add(new Item { Id = kind + "|" + root + "|" + rel, Kind = kind, Root = root, Rel = rel, Name = name, Single = single, Size = size,
                    ForApp = app == null ? null : app.Id, Publisher = app == null ? null : app.Publisher, Note = note });
            }
            catch { }
        }

        /// <summary>A whole browser profile, offered as a login and flagged so its cookie/password key is re-wrapped on the new PC.</summary>
        static void Browser(Manifest m, string root, string rel, string name, Item app)
        {
            int before = m.Items.Count;
            Add(m, "login", root, rel, name + " (logins, passwords, cookies, history)", app, false, "Close " + name + " on both PCs first");
            if (m.Items.Count > before) m.Items[m.Items.Count - 1].Chromium = true;
        }

        /// <summary>Programs in Windows' own uninstall list, for the ones winget can't install.</summary>
        public static IEnumerable<Item> Registered()
        {
            var res = new List<Item>(); const string path = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
            foreach (var src in new[] { Tuple.Create(RegistryHive.LocalMachine, RegistryView.Registry64), Tuple.Create(RegistryHive.LocalMachine, RegistryView.Registry32),
                Tuple.Create(RegistryHive.CurrentUser, RegistryView.Default) })
                try
                {
                    using (var b = RegistryKey.OpenBaseKey(src.Item1, src.Item2)) using (var k = b.OpenSubKey(path))
                    {
                        if (k == null) continue;
                        foreach (var sub in k.GetSubKeyNames())
                            try
                            {
                                using (var e = k.OpenSubKey(sub))
                                {
                                    string name = e.GetValue("DisplayName") as string;
                                    if (string.IsNullOrWhiteSpace(name) || Convert.ToInt32(e.GetValue("SystemComponent") ?? 0) == 1 || e.GetValue("ParentKeyName") != null) continue;
                                    if (Regex.IsMatch(name, @"redistributable|\bruntime\b|update for|hotfix|security update|\bSDK\b|language pack|^JumpShip$", RegexOptions.IgnoreCase)) continue;
                                    string link = e.GetValue("URLInfoAbout") as string; var steam = Regex.Match(sub, @"^Steam App (\d+)$");
                                    if (steam.Success) link = "steam://install/" + steam.Groups[1].Value;
                                    res.Add(new Item { Id = "manual|" + src.Item1 + src.Item2 + "|" + sub, Kind = "manual", Name = name.Trim(), Publisher = e.GetValue("Publisher") as string,
                                        Version = Convert.ToString(e.GetValue("DisplayVersion")), Link = link, Note = steam.Success ? "Steam game: Steam downloads it" : null });
                                }
                            }
                            catch { }
                    }
                }
                catch { }
            return res;
        }

        /// <summary>Exports saved Wi-Fi networks with their passwords. Windows asks for admin.</summary>
        public static Item ExportWifi()
        {
            ClearWifi(); Directory.CreateDirectory(Util.WifiDir);
            using (var p = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "netsh.exe"), "wlan export profile key=clear folder=\"" + Util.WifiDir + "\"")
                { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden })) if (p != null) p.WaitForExit(60000);
            int n = Directory.GetFiles(Util.WifiDir, "*.xml").Length;
            if (n == 0) return null;
            return new Item { Id = "login|W|wifi", Kind = "login", Root = "W", Rel = "wifi", Name = "Wi-Fi networks (" + n + ")", Size = n * 1024, Note = "Names and passwords" };
        }

        public static void ClearWifi() { try { if (Directory.Exists(Util.WifiDir)) Directory.Delete(Util.WifiDir, true); } catch { } }
    }

    // ---------------------------------------------------------------- encrypted connection
    class BadCodeException : Exception { public BadCodeException() : base("That code is not right. Check it on the old PC, it may have changed.") { } }

    /// <summary>
    /// ECDH P-256 with fresh keys each time, mixed with the pairing code, then AES-256 + HMAC-SHA256 on every message.
    /// Both sides prove they know the code before anything is shown.
    /// </summary>
    class Channel : IDisposable
    {
        public const int Port = 47811, Chunk = 256 * 1024; const int MaxFrame = 128 << 20, Rounds = 200000;
        readonly TcpClient tcp; readonly Stream net;
        byte[] encOut, macOut, encIn, macIn; ulong nOut, nIn;

        Channel(TcpClient c)
        {
            tcp = c; tcp.NoDelay = true; tcp.SendTimeout = 60000; tcp.ReceiveTimeout = 20000; net = tcp.GetStream();
        }

        public static Channel Connect(string host, string code)
        {
            var c = new TcpClient(AddressFamily.InterNetwork);
            try
            {
                var ar = c.BeginConnect(host, Port, null, null);
                if (!ar.AsyncWaitHandle.WaitOne(8000)) throw new IOException("The old PC did not answer. Are both PCs on the same Wi-Fi?");
                c.EndConnect(ar);
                var ch = new Channel(c); ch.Shake(false, code); return ch;
            }
            catch { c.Close(); throw; }
        }

        public static Channel Accept(TcpClient c, string code) { var ch = new Channel(c); ch.Shake(true, code); return ch; }

        void Shake(bool server, string code)
        {
            using (var dh = new ECDiffieHellmanCng(256))
            {
                byte[] mine = dh.PublicKey.ToByteArray(), theirs, salt = new byte[16];
                if (server)
                {
                    theirs = ReadRaw(1024);
                    using (var rng = new RNGCryptoServiceProvider()) rng.GetBytes(salt);
                    WriteRaw(mine); WriteRaw(salt);
                }
                else
                {
                    WriteRaw(mine); theirs = ReadRaw(1024); salt = ReadRaw(16);
                    if (salt.Length != 16) throw new IOException("The other PC is not speaking JumpShip");
                }

                byte[] secret, stretched;
                using (var key = CngKey.Import(theirs, CngKeyBlobFormat.EccPublicBlob)) secret = dh.DeriveKeyMaterial(key);
                using (var kdf = new Rfc2898DeriveBytes(Util.Utf(Clean(code)), salt, Rounds, HashAlgorithmName.SHA256)) stretched = kdf.GetBytes(32);
                byte[] cli = server ? theirs : mine, srv = server ? mine : theirs;
                byte[] master = Mac(stretched, secret, cli, srv, salt);
                Func<string, byte[]> k = label => Mac(master, Util.Utf("JumpShip1 " + label));

                byte[] proofC = k("client proof"), proofS = k("server proof");
                if (server)
                {
                    if (!Same(ReadRaw(64), proofC)) { WriteRaw(new byte[1]); throw new BadCodeException(); }
                    WriteRaw(proofS);
                }
                else { WriteRaw(proofC); if (!Same(ReadRaw(64), proofS)) throw new BadCodeException(); }
                encOut = k(server ? "s enc" : "c enc"); macOut = k(server ? "s mac" : "c mac");
                encIn = k(server ? "c enc" : "s enc"); macIn = k(server ? "c mac" : "s mac");
            }
            tcp.ReceiveTimeout = 120000;
        }

        public static string Clean(string code) { return Regex.Replace((code ?? "").ToUpperInvariant(), "[^A-Z0-9]", ""); }

        public static string NewCode()
        {
            const string abc = "ABCDEFGHJKMNPQRSTUVWXYZ23456789"; var sb = new StringBuilder(); var b = new byte[1];
            using (var rng = new RNGCryptoServiceProvider())
                while (sb.Length < 8) { rng.GetBytes(b); if (b[0] < 248) sb.Append(abc[b[0] % 31]); }
            return sb.ToString();
        }

        static byte[] Mac(byte[] key, params byte[][] parts)
        {
            using (var h = new HMACSHA256(key))
            {
                foreach (var p in parts) { h.TransformBlock(BitConverter.GetBytes(p.Length), 0, 4, null, 0); h.TransformBlock(p, 0, p.Length, null, 0); }
                h.TransformFinalBlock(new byte[0], 0, 0); return h.Hash;
            }
        }

        static bool Same(byte[] a, byte[] b)
        {
            if (a.Length != b.Length) return false;
            int d = 0; for (int i = 0; i < a.Length; i++) d |= a[i] ^ b[i]; return d == 0;
        }

        void WriteRaw(byte[] b) { net.Write(BitConverter.GetBytes(b.Length), 0, 4); net.Write(b, 0, b.Length); }
        byte[] ReadRaw(int max)
        {
            int n = BitConverter.ToInt32(ReadExact(4), 0);
            if (n < 1 || n > max) throw new IOException("The other PC is not speaking JumpShip");
            return ReadExact(n);
        }
        byte[] ReadExact(int n)
        {
            var b = new byte[n]; int at = 0;
            while (at < n) { int r = net.Read(b, at, n - at); if (r <= 0) throw new IOException("The other PC hung up"); at += r; }
            return b;
        }

        public void SendBytes(char type, byte[] data, int len)
        {
            var plain = new byte[len + 1]; plain[0] = (byte)type; Buffer.BlockCopy(data, 0, plain, 1, len);
            using (var aes = Aes.Create())
            {
                aes.Key = encOut; aes.GenerateIV(); byte[] iv = aes.IV, ct;
                using (var t = aes.CreateEncryptor()) ct = t.TransformFinalBlock(plain, 0, plain.Length);
                var all = new byte[16 + ct.Length]; Buffer.BlockCopy(iv, 0, all, 0, 16); Buffer.BlockCopy(ct, 0, all, 16, ct.Length);
                WriteRaw(all); WriteRaw(Mac(macOut, BitConverter.GetBytes(nOut++), all));
            }
        }
        public void Send(char type, object json) { var b = Util.Utf(Util.Json(json)); SendBytes(type, b, b.Length); }

        public byte[] Receive(out char type)
        {
            byte[] all = ReadRaw(MaxFrame), mac = ReadRaw(64);
            if (all.Length < 32 || !Same(mac, Mac(macIn, BitConverter.GetBytes(nIn++), all))) throw new IOException("Damaged message");
            using (var aes = Aes.Create())
            {
                var iv = new byte[16]; Buffer.BlockCopy(all, 0, iv, 0, 16);
                aes.Key = encIn; aes.IV = iv; byte[] p;
                using (var t = aes.CreateDecryptor()) p = t.TransformFinalBlock(all, 16, all.Length - 16);
                type = (char)p[0]; var d = new byte[p.Length - 1]; Buffer.BlockCopy(p, 1, d, 0, d.Length); return d;
            }
        }

        public void Dispose() { try { tcp.Close(); } catch { } }
    }

    public class FileHead { public string P { get; set; } public long N { get; set; } public long T { get; set; } }
    public class Request { public string Op { get; set; } public string Id { get; set; } public string Pc { get; set; } }
    public class Ship { public string Name { get; set; } public string Address { get; set; } }

    // ---------------------------------------------------------------- old PC: shows the code and hands things over
    class OldShip : IDisposable
    {
        const int MaxWrong = 5;
        public volatile string Code; public volatile bool ShareLogins = true;
        public event Action CodeChanged; public event Action<string> Log;
        readonly Manifest manifest; readonly object gate = new object(); int wrong, busy;
        TcpListener tcp; UdpClient udp; volatile bool stop;

        public OldShip(Manifest m) { manifest = m; Code = Channel.NewCode(); }

        public void Start()
        {
            tcp = new TcpListener(IPAddress.Any, Channel.Port); tcp.Start();
            try { udp = new UdpClient(Finder.Port); } catch { tcp.Stop(); throw; }
            Loop(() => { var c = tcp.AcceptTcpClient(); new Thread(() => Handle(c)) { IsBackground = true }.Start(); });
            Loop(() =>
            {
                var from = new IPEndPoint(IPAddress.Any, 0); var b = udp.Receive(ref from);
                if (Encoding.ASCII.GetString(b) != Finder.Ask) return;
                var r = Util.Utf(Util.Json(new Ship { Name = Environment.MachineName })); udp.Send(r, r.Length, from);
            });
        }

        void Loop(Action a)
        {
            new Thread(() => { while (!stop) try { a(); } catch { if (!stop) Thread.Sleep(200); } }) { IsBackground = true }.Start();
        }

        void Say(string s) { var l = Log; if (l != null) l(s); }

        public void Offer(Item extra) { lock (gate) { manifest.Items.RemoveAll(i => i.Id == extra.Id); manifest.Items.Add(extra); } }
        public void Withdraw(string id) { lock (gate) manifest.Items.RemoveAll(i => i.Id == id); }

        void Handle(TcpClient c)
        {
            if (Interlocked.Increment(ref busy) > 8) { Interlocked.Decrement(ref busy); c.Close(); return; }
            string who = "Another PC";
            try
            {
                using (var ch = Channel.Accept(c, Code))
                {
                    lock (gate) wrong = 0;
                    char t; var rq = Util.Parse<Request>(Util.Str(ch.Receive(out t)));
                    who = Regex.Replace(rq.Pc ?? "", @"[^\w\-. ]", ""); if (who.Length == 0) who = "The new PC";
                    if (rq.Op == "manifest")
                    {
                        Manifest m;
                        lock (gate) m = new Manifest { Pc = manifest.Pc, Hardware = manifest.Hardware, NoWinget = manifest.NoWinget,
                            Items = manifest.Items.Where(i => ShareLogins || i.Kind != "login").ToList() };
                        ch.Send('M', m); Say(who + " came alongside and is reading the list");
                    }
                    else if (rq.Op == "get")
                    {
                        Item it; lock (gate) it = manifest.Items.FirstOrDefault(i => i.Id == rq.Id && i.Root != null && (ShareLogins || i.Kind != "login"));
                        if (it == null) { ch.Send('X', "The old PC no longer offers this"); return; }
                        Say("Sending " + it.Name + " to " + who);
                        SendItem(ch, it);
                        Say("Sent " + it.Name + " to " + who);
                    }
                }
            }
            catch (BadCodeException)
            {
                bool changed = false;
                lock (gate) if (++wrong >= MaxWrong) { wrong = 0; Code = Channel.NewCode(); changed = true; }
                Say(changed ? "Too many wrong codes, so here is a new one" : "Someone typed a wrong code");
                if (changed) { var h = CodeChanged; if (h != null) h(); }
            }
            catch (Exception ex) { Say(who + ": " + ex.Message); }
            finally { Interlocked.Decrement(ref busy); try { c.Close(); } catch { } }
        }

        static void SendItem(Channel ch, Item it)
        {
            int skipped = 0;
            Action<FileInfo, string> one = (f, rel) =>
            {
                FileStream s; long left, time;
                try { s = new FileStream(f.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); }
                catch { skipped++; return; }
                using (s)
                {
                    try { left = s.Length; time = f.LastWriteTimeUtc.Ticks; } catch { skipped++; return; }
                    var buf = new byte[(int)Math.Min(Channel.Chunk, Math.Max(1, left))];
                    ch.Send('F', new FileHead { P = rel, N = left, T = time });
                    while (left > 0)
                    {
                        int n; try { n = s.Read(buf, 0, (int)Math.Min(buf.Length, left)); } catch { n = 0; }
                        if (n <= 0) { skipped++; ch.Send('A', "cut short"); return; }    // changed while reading
                        ch.SendBytes('D', buf, n); left -= n;
                    }
                }
            };
            if (it.Root == "W") foreach (var x in Directory.GetFiles(Util.WifiDir, "*.xml")) one(new FileInfo(x), Path.GetFileName(x));
            else
            {
                string p = Path.Combine(Util.RootPath(it.Root), it.Rel);
                if (it.Single) one(new FileInfo(p), Path.GetFileName(p));
                else
                {
                    Files.Walk(p, one);
                    if (it.Chromium) try { var keys = Chromium.Keys(p); if (keys.Count > 0) ch.Send('K', keys); } catch { }
                }
            }
            ch.Send('E', skipped);
        }

        public void Dispose() { stop = true; try { tcp.Stop(); } catch { } try { udp.Close(); } catch { } }
    }

    // ---------------------------------------------------------------- new PC: finds the old one and takes things aboard
    static class Finder
    {
        public const int Port = 47810; public const string Ask = "JUMPSHIP1?";

        public static List<Ship> Look(int ms)
        {
            var res = new List<Ship>();
            using (var u = new UdpClient(new IPEndPoint(IPAddress.Any, 0)))
            {
                u.EnableBroadcast = true; var ask = Encoding.ASCII.GetBytes(Ask);
                foreach (var a in Broadcasts()) try { u.Send(ask, ask.Length, new IPEndPoint(a, Port)); } catch { }
                var until = DateTime.UtcNow.AddMilliseconds(ms);
                while (DateTime.UtcNow < until)
                    try
                    {
                        if (u.Available == 0) { Thread.Sleep(40); continue; }
                        var from = new IPEndPoint(IPAddress.Any, 0); var s = Util.Parse<Ship>(Util.Str(u.Receive(ref from)));
                        s.Address = from.Address.ToString(); s.Name = Regex.Replace(s.Name ?? "", @"[^\w\-. ]", "");
                        if (s.Name.Length > 0 && s.Name.Length < 64 && s.Name != Environment.MachineName && !res.Any(x => x.Name == s.Name)) res.Add(s);
                    }
                    catch { }
            }
            return res;
        }

        static IEnumerable<IPAddress> Broadcasts()
        {
            var l = new List<IPAddress> { IPAddress.Broadcast };
            foreach (var n in NetworkInterface.GetAllNetworkInterfaces())
                try
                {
                    if (n.OperationalStatus != OperationalStatus.Up || n.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    foreach (var u in n.GetIPProperties().UnicastAddresses)
                    {
                        if (u.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                        byte[] a = u.Address.GetAddressBytes(), m = u.IPv4Mask.GetAddressBytes();
                        l.Add(new IPAddress(a.Select((x, i) => (byte)(x | (byte)~m[i])).ToArray()));
                    }
                }
                catch { }
            return l.Distinct();
        }

        public static string MyAddress()
        {
            try
            {
                foreach (var n in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (n.OperationalStatus != OperationalStatus.Up || n.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    var p = n.GetIPProperties(); if (!p.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any))) continue;
                    var u = p.UnicastAddresses.FirstOrDefault(x => x.Address.AddressFamily == AddressFamily.InterNetwork); if (u != null) return u.Address.ToString();
                }
            }
            catch { }
            return "unknown";
        }
    }

    class NewShip
    {
        public readonly string Host, Code, Backup;
        public NewShip(string host, string code)
        {
            Host = host; Code = code; Backup = Path.Combine(Util.DataDir, "Backup", DateTime.Now.ToString("yyyy-MM-dd HHmmss"));
        }

        public Manifest Fetch()
        {
            using (var ch = Channel.Connect(Host, Code))
            {
                ch.Send('Q', new Request { Op = "manifest", Pc = Environment.MachineName });
                char t; var m = Util.Parse<Manifest>(Util.Str(ch.Receive(out t))); if (m.Items == null) m.Items = new List<Item>(); return m;
            }
        }

        /// <summary>Where an item may land. The old PC's list is not trusted: Windows' own folders (Startup and so on) are off limits.</summary>
        static string Landing(Item it)
        {
            string root = Util.RootPath(it.Root).TrimEnd('\\'), dest = Util.SafeJoin(root, it.Rel), rel = dest.Substring(root.Length + 1); bool ok;
            if (it.Root == "U") ok = Regex.IsMatch(rel, @"^(\.ssh|\.aws|\.kube|\.npmrc|\.gitconfig|Saved Games)\z");
            else if (it.Root == "D") ok = rel == "My Games";
            else ok = !Regex.IsMatch(rel, @"^(Microsoft|Programs|Packages|JumpShip)(\\|\z)", RegexOptions.IgnoreCase)
                || (it.Root == "L" && Regex.IsMatch(rel, @"^Microsoft\\Edge\\User Data(\\|\z)", RegexOptions.IgnoreCase));
            if (!ok) throw new InvalidDataException("This folder is off limits");
            return dest;
        }

        /// <summary>Copies one item here. Files it replaces go to the backup folder first. Returns how many files were skipped.</summary>
        public int Bring(Item it, Action<long> progress, Func<bool> cancelled)
        {
            string home; bool wifi = it.Root == "W";
            if (wifi) { Scanner.ClearWifi(); home = Util.WifiDir; }
            else { string dest = Landing(it); home = it.Single ? Path.GetDirectoryName(dest) : dest; }
            int skipped = 0; long done = 0;
            try
            {
                using (var ch = Channel.Connect(Host, Code))
                {
                    ch.Send('Q', new Request { Op = "get", Id = it.Id, Pc = Environment.MachineName });
                    FileStream s = null; string part = null, final = null; FileHead head = null; long left = 0;
                    Dictionary<string, string> keys = null;
                    Action drop = () => { if (s != null) { s.Dispose(); s = null; } if (part != null) { try { File.Delete(part); } catch { } part = null; } };
                    Action finish = () =>
                    {
                        if (s == null) return;
                        s.Dispose(); s = null;
                        try
                        {
                            if (File.Exists(final) && !wifi)
                            {
                                string b = Path.Combine(Backup, it.Root, final.Substring(Util.RootPath(it.Root).TrimEnd('\\').Length + 1));
                                Directory.CreateDirectory(Path.GetDirectoryName(b)); File.Copy(final, b, true);
                                File.SetAttributes(final, FileAttributes.Normal); File.Delete(final);
                            }
                            File.Move(part, final); part = null;
                            try { File.SetLastWriteTimeUtc(final, new DateTime(head.T, DateTimeKind.Utc)); } catch { }
                        }
                        catch { skipped++; drop(); }     // in use: the app is probably open
                    };
                    try
                    {
                        while (true)
                        {
                            if (cancelled()) throw new OperationCanceledException();
                            char t; var d = ch.Receive(out t);
                            if (t == 'F')
                            {
                                drop(); head = Util.Parse<FileHead>(Util.Str(d)); left = head.N;
                                try
                                {
                                    if (it.Single && !string.Equals(head.P, Path.GetFileName(it.Rel), StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException();
                                    final = Util.SafeJoin(home, head.P); Directory.CreateDirectory(Path.GetDirectoryName(final));
                                    part = final + ".jumpship.tmp"; s = File.Create(part);
                                }
                                catch { s = null; part = null; skipped++; }
                                if (left == 0) finish();
                            }
                            else if (t == 'D')
                            {
                                if (s != null) try { s.Write(d, 0, d.Length); } catch (IOException ex) { throw new IOException("Could not write here: " + ex.Message); }
                                left -= d.Length; done += d.Length; progress(done);
                                if (left <= 0) finish();
                            }
                            else if (t == 'A') drop();
                            else if (t == 'K') keys = Util.Parse<Dictionary<string, string>>(Util.Str(d));
                            else if (t == 'E') { skipped += Util.Parse<int>(Util.Str(d)); break; }
                            else throw new IOException(Util.Str(d).Trim('"'));
                        }
                    }
                    finally { try { drop(); } catch { } }
                    // Re-wrap each browser profile's key with this PC's DPAPI, so the copied cookies and passwords open here.
                    if (keys != null && !wifi)
                        foreach (var kv in keys)
                            try { string ls = Util.SafeJoin(home, kv.Key); if (File.Exists(ls) && !Chromium.ReKey(ls, Convert.FromBase64String(kv.Value))) skipped++; }
                            catch { skipped++; }
                }
                if (wifi && Directory.Exists(Util.WifiDir))
                    foreach (var x in Directory.GetFiles(Util.WifiDir, "*.xml"))
                    {
                        string o; if (Util.Run(Path.Combine(Environment.SystemDirectory, "netsh.exe"), "wlan add profile filename=\"" + x + "\" user=current", out o, 30000) != 0) skipped++;
                    }
            }
            finally { if (wifi) Scanner.ClearWifi(); }
            return skipped;
        }
    }
}
