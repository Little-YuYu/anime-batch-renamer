using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace AnimeRenamer
{
    public class ContainerDetect
    {
        public static string FromFile(string path)
        {
            try
            {
                byte[] buf = new byte[512];
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    int n = fs.Read(buf, 0, buf.Length);
                    return FromBytes(buf, n);
                }
            }
            catch { return ""; }
        }

        public static string FromBytes(byte[] b, int n)
        {
            if (n < 12) return "";
            string head = Ascii(b, 0, Math.Min(n, 64));
            if (head.Length >= 8 && head.Substring(4, 4) == "ftyp")
            {
                string brand = Ascii(b, 8, 4).Trim();
                if (brand.StartsWith("qt")) return "mov";
                if (brand.StartsWith("3gp") || brand.StartsWith("3g2")) return "3gp";
                return "mp4";
            }
            if (b[0] == 0x1A && b[1] == 0x45 && b[2] == 0xDF && b[3] == 0xA3) return "mkv";
            if (head.StartsWith("RIFF") && Ascii(b, 8, 4) == "AVI ") return "avi";
            if (head.StartsWith("FLV")) return "flv";
            if (head.StartsWith("OggS")) return "ogv";
            if (head.StartsWith(".RMF")) return "rmvb";
            if (b[0] == 0x30 && b[1] == 0x26 && b[2] == 0xB2 && b[3] == 0x75) return "wmv";
            if (b[0] == 0x00 && b[1] == 0x00 && b[2] == 0x01 && (b[3] == 0xBA || b[3] == 0xB3)) return "mpg";
            return "";
        }

        static string Ascii(byte[] b, int off, int len)
        {
            if (off + len > b.Length) len = b.Length - off;
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < len; i++)
            {
                byte c = b[off + i];
                sb.Append(c >= 32 && c < 127 ? (char)c : ' ');
            }
            return sb.ToString();
        }
    }

    public static class RenameOps
    {
        /// <summary>先探针、再全部改成临时名、最后改成目标名；单条失败单独回滚。</summary>
        public static List<string[]> Apply(List<string[]> pairs, out int fail, out List<string> errors)
        {
            List<string[]> done = new List<string[]>();
            errors = new List<string>();
            fail = 0;
            if (pairs == null || pairs.Count == 0) return done;

            string dir = Path.GetDirectoryName(pairs[0][0]);
            if (string.IsNullOrEmpty(dir)) dir = ".";
            string probe = Path.Combine(dir, "__rn_probe_" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".tmp");
            try
            {
                File.WriteAllText(probe, "probe");
                File.Delete(probe);
            }
            catch (Exception ex)
            {
                for (int i = 0; i < pairs.Count; i++)
                    errors.Add(Path.GetFileName(pairs[i][0]) + "  →  " + Describe(ex));
                fail = pairs.Count;
                return done;
            }

            List<string[]> staged = new List<string[]>();
            int seq = 0;
            for (int i = 0; i < pairs.Count; i++)
            {
                string[] pair = pairs[i];
                string tmp = Path.Combine(dir, "__rn_tmp_" + (seq++).ToString() + "_" +
                    Guid.NewGuid().ToString("N").Substring(0, 8) + Path.GetExtension(pair[0]));
                try
                {
                    File.Move(pair[0], tmp);
                    staged.Add(new string[] { tmp, pair[1], pair[0] });
                }
                catch (Exception ex)
                {
                    fail++;
                    errors.Add(Path.GetFileName(pair[0]) + "  →  " + Describe(ex));
                }
            }

            for (int i = 0; i < staged.Count; i++)
            {
                string[] st = staged[i];
                try
                {
                    File.Move(st[0], st[1]);
                    done.Add(new string[] { st[2], st[1] });
                }
                catch (Exception ex)
                {
                    try { File.Move(st[0], st[2]); } catch { }
                    fail++;
                    errors.Add(Path.GetFileName(st[2]) + "  →  " + Describe(ex));
                }
            }
            return done;
        }

        public static string Describe(Exception ex)
        {
            if (ex == null) return "未知原因";
            string msg = (ex.Message ?? "").Trim();
            string low = msg.ToLowerInvariant();
            if (low.Contains("being used by another process") || msg.Contains("正由另一进程使用") || msg.Contains("另一个程序"))
                return "文件正被其他程序占用（下载软件做种、播放器打开等），请先关闭它们再试";
            if (low.Contains("access to the path") || msg.Contains("对路径") || msg.Contains("拒绝访问") || low.Contains("access is denied"))
                return "没有写入权限（拒绝访问）。可能是文件夹只读、被沙箱限制，或需要管理员权限";
            if (low.Contains("could not find a part") || msg.Contains("未能找到路径中的某个部分"))
                return "路径不存在，或目标盘符不可用";
            if (low.Contains("could not find file") || msg.Contains("找不到文件"))
                return "文件不存在（可能已被移动或改名）";
            if (low.Contains("too long") || msg.Contains("路径过长"))
                return "路径过长，建议先把文件夹层级缩短一点";
            if (low.Contains("already exists") || msg.Contains("已存在"))
                return "目标文件已存在（重名），请先处理同名文件";
            return msg.Length > 0 ? msg : "未知原因";
        }

        public static int Undo(List<string[]> done)
        {
            int ok = 0;
            for (int i = 0; i < done.Count; i++)
            {
                try { File.Move(done[i][1], done[i][0]); ok++; }
                catch { }
            }
            return ok;
        }
    }

    public static class ShellFile
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct SHFILEOPSTRUCT
        {
            public IntPtr hwnd;
            public uint wFunc;
            public string pFrom;
            public string pTo;
            public ushort fFlags;
            public int fAnyOperationsAborted;
            public IntPtr hNameMappings;
            public string lpszProgressTitle;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern int SHFileOperation(ref SHFILEOPSTRUCT lpFileOp);

        const uint FO_DELETE = 0x0003;
        const ushort FOF_ALLOWUNDO = 0x0040;
        const ushort FOF_NOCONFIRMATION = 0x0010;
        const ushort FOF_SILENT = 0x0004;
        const ushort FOF_NOERRORUI = 0x0400;

        /// <summary>删到回收站。网络路径回收站不支持，直接返回 false，由调用方决定别的处理方式。</summary>
        public static bool MoveToRecycleBin(string path, out string error)
        {
            error = "";
            if (path.StartsWith("\\\\") || path.StartsWith("//"))
            {
                error = "网络路径不支持回收站，已跳过";
                return false;
            }
            SHFILEOPSTRUCT op = new SHFILEOPSTRUCT();
            op.wFunc = FO_DELETE;
            op.pFrom = path + "\0\0";
            op.fFlags = (ushort)(FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT | FOF_NOERRORUI);
            int rc = SHFileOperation(ref op);
            if (rc != 0) { error = "回收站操作失败（代码 " + rc + "）"; return false; }
            return true;
        }
    }

    /// <summary>离线库：把查询成功过的片子存到本地，之后同一部片子不再联网。</summary>
    public class OfflineEntry
    {
        public string Id = "";
        public string Name = "";
        public string Source = "";
        public string Seasons = "";      // 1:24,2:24
        public string Time = "";
        public string Type = "tv";                       // tv / movie
        public int Year;                                 // 电影才有
        public string Extra = "";                        // 季名/分部起点等附加缓存
        public List<string> Keys = new List<string>();   // 用过的查询词，下次同一词也能命中
    }

    public static class OfflineDb
    {
        static readonly Dictionary<string, OfflineEntry> map =
            new Dictionary<string, OfflineEntry>(StringComparer.OrdinalIgnoreCase);
        static readonly object gate = new object();
        static string loadedPath = "";

        public static int lastSkipped = 0;   // 上次载入跳过的坏行数

        public static int Count
        {
            get
            {
                lock (gate)
                {
                    HashSet<string> names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (KeyValuePair<string, OfflineEntry> kv in map) names.Add(kv.Value.Name);
                    return names.Count;
                }
            }
        }

        /// <summary>清空内存里的离线库（配合删除磁盘文件用）。</summary>
        public static void Clear()
        {
            lock (gate) { map.Clear(); }
        }

        static string Norm(string title)
        {
            if (title == null) return "";
            return title.Trim().ToLowerInvariant();
        }

        /// <summary>查询键：剧集 t|词，电影 m|年份|词（年份 0 表示不限）。</summary>
        static string KeyOf(string type, int year, string text)
        {
            string n = Norm(text);
            if (n.Length == 0) return "";
            if (type == "movie") return "m|" + year.ToString() + "|" + n;
            string legacy = n;
            return "t|" + legacy;
        }

        public static void Load(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            lock (gate)
            {
                loadedPath = path;
                map.Clear();
                try
                {
                    if (!File.Exists(path)) return;
                    string[] lines = File.ReadAllLines(path, Encoding.UTF8);
                    lastSkipped = 0;
                    for (int i = 0; i < lines.Length; i++)
                    {
                        try
                        {
                        string line = lines[i];
                        if (line.Length == 0 || line[0] == '#') continue;
                        string[] p = line.Split('\t');
                        if (p.Length < 3) continue;
                        OfflineEntry e = new OfflineEntry();
                        bool typeFirst = (p[0].Trim().ToLowerInvariant() == "tv" || p[0].Trim().ToLowerInvariant() == "movie");
                        if (typeFirst)
                        {
                            e.Type = p[0].Trim().ToLowerInvariant();
                            e.Name = p.Length > 1 ? p[1] : "";
                            e.Id = p.Length > 2 ? p[2] : "";
                            e.Source = p.Length > 3 ? p[3] : "";
                            e.Seasons = p.Length > 4 ? p[4] : "";
                            e.Time = p.Length > 5 ? p[5] : "";
                            e.Extra = p.Length > 7 ? p[7] : "";
                        }
                        else
                        {
                            e.Name = p[0];
                            e.Id = p[1];
                            e.Source = p[2];
                            e.Seasons = p.Length > 3 ? p[3] : "";
                            e.Time = p.Length > 4 ? p[4] : "";
                            e.Type = (p.Length > 6 && p[6].Trim().Length > 0) ? p[6].Trim().ToLowerInvariant() : "tv";
                        }
                        if (e.Type == "movie") int.TryParse(e.Seasons, out e.Year);
                        string nk = KeyOf(e.Type, e.Year, e.Name);
                        if (nk.Length > 0) map[nk] = e;
                        map[Norm(e.Name)] = e;   // 老键：不带类型，兜底用
                        int keyIdx = typeFirst ? 6 : 5;
                        if (p.Length > keyIdx && p[keyIdx].Length > 0)
                        {
                            string[] keys = p[keyIdx].Split('|');
                            for (int k = 0; k < keys.Length; k++)
                            {
                                string kk = keys[k].Trim();
                                if (kk.Length == 0) continue;
                                e.Keys.Add(kk);
                                string kk2 = KeyOf(e.Type, e.Year, kk);
                                if (kk2.Length > 0) map[kk2] = e;
                            }
                        }
                        }
                        catch (Exception) { lastSkipped++; }   // 单行坏了不影响整库
                    }
                }
                catch { }
            }
        }

        /// <summary>按查询词或片名取（只要剧集）。返回 null 表示没有。</summary>
        public static OfflineEntry Find(string query)
        {
            lock (gate)
            {
                string k = Norm(query);
                if (k.Length == 0) return null;
                OfflineEntry e;
                if (map.TryGetValue("t|" + k, out e)) return e;
                if (map.TryGetValue(k, out e) && e.Type == "tv") return e;
                foreach (KeyValuePair<string, OfflineEntry> kv in map)
                    if (kv.Value.Type == "tv" && string.Equals(kv.Value.Name, query, StringComparison.OrdinalIgnoreCase)) return kv.Value;
                return null;
            }
        }

        /// <summary>按片名 + 年份取电影。年份为 0 时取最近的一部。</summary>
        public static OfflineEntry FindMovie(string title, int year)
        {
            lock (gate)
            {
                string k = Norm(title);
                if (k.Length == 0) return null;
                OfflineEntry e;
                if (year > 0)
                {
                    if (map.TryGetValue("m|" + year + "|" + k, out e) && e.Type == "movie") return e;
                }
                // 走到这里说明精确键没命中：只找片名完全一致、年份也一致的
                // （以前会跨年份回退，查 1997 的 Titanic 会拿到 1953 版）
                OfflineEntry found = null;
                bool ambiguous = false;
                foreach (KeyValuePair<string, OfflineEntry> kv in map)
                {
                    OfflineEntry c = kv.Value;
                    if (c.Type != "movie") continue;
                    bool match = string.Equals(c.Name, title, StringComparison.OrdinalIgnoreCase);
                    if (!match)
                    {
                        for (int i = 0; i < c.Keys.Count; i++)
                            if (string.Equals(c.Keys[i], title, StringComparison.OrdinalIgnoreCase)) { match = true; break; }
                    }
                    if (!match) continue;
                    if (year > 0)
                    {
                        // 只允许 ±1 年的容差（上映年/文件写年的差别），绝不跨年代回退
                        if (c.Year <= 0 || Math.Abs(c.Year - year) > 1) continue;
                        if (found == null) found = c;
                        else if (found.Year != c.Year) ambiguous = true;
                        continue;
                    }
                    if (found == null) found = c;
                    else if (found.Year != c.Year) ambiguous = true;   // 同名异年：交给联网/人工确认
                }
                return ambiguous ? null : found;
            }
        }

        public static void Put(string query, string id, string name, string source, string seasons)
        {
            if (string.IsNullOrEmpty(query) || string.IsNullOrEmpty(name)) return;
            lock (gate)
            {
                DropOld(query, "tv");
                OfflineEntry e = new OfflineEntry();
                e.Type = "tv";
                e.Id = id ?? "";
                e.Name = name;
                e.Source = source ?? "";
                e.Seasons = seasons ?? "";
                e.Time = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
                e.Keys.Add(query);
                map[KeyOf("tv", 0, query)] = e;
                map[KeyOf("tv", 0, name)] = e;
            }
        }

        /// <summary>重新入库前，把同一个查询词/片名的旧条目摘掉，避免新旧名字并存。</summary>
        static void DropOld(string query, string type) { DropOld(query, type, -1); }

        /// <summary>year &gt;= 0 时只删该年份的条目（同名异年各留一条）。</summary>
        static void DropOld(string query, string type, int year)
        {
            string q = Norm(query);
            if (q.Length == 0) return;
            List<string> dead = new List<string>();
            foreach (KeyValuePair<string, OfflineEntry> kv in map)
            {
                OfflineEntry e = kv.Value;
                if (e.Type != type) continue;
                if (year >= 0 && e.Type == "movie" && e.Year != year) continue;
                bool hit = Norm(e.Name) == q;
                if (!hit)
                {
                    for (int i = 0; i < e.Keys.Count; i++)
                        if (Norm(e.Keys[i]) == q) { hit = true; break; }
                }
                if (hit) dead.Add(kv.Key);
            }
            for (int i = 0; i < dead.Count; i++) map.Remove(dead[i]);
        }
        /// <summary>电影入库：键带年份，避免同名翻拍串味。</summary>
        /// <summary>按 id 更新条目（名字/来源/季集）。</summary>
        public static void PutById(string id, string name, string source, string seasons)
        {
            if (string.IsNullOrEmpty(id)) return;
            lock (gate)
            {
                foreach (KeyValuePair<string, OfflineEntry> kv in map)
                {
                    if (!string.Equals(kv.Value.Id, id, StringComparison.Ordinal)) continue;
                    if (!string.IsNullOrEmpty(name)) kv.Value.Name = name;
                    if (!string.IsNullOrEmpty(source)) kv.Value.Source = source;
                    if (!string.IsNullOrEmpty(seasons)) kv.Value.Seasons = seasons;
                }
            }
        }
        /// <summary>把季名/分部起点这类附加数据存回同一条离线记录，下次不用再联网补。</summary>
        public static void PutExtra(string id, string extra)
        {
            if (string.IsNullOrEmpty(id)) return;
            lock (gate)
            {
                foreach (KeyValuePair<string, OfflineEntry> kv in map)
                {
                    if (!string.Equals(kv.Value.Id, id, StringComparison.Ordinal)) continue;
                    kv.Value.Extra = extra ?? "";
                }
            }
        }
        public static void PutMovie(string query, int year, string id, string name, string source)
        {
            if (string.IsNullOrEmpty(query) || string.IsNullOrEmpty(name)) return;
            lock (gate)
            {
                DropOld(query, "movie", year);
                OfflineEntry e = new OfflineEntry();
                e.Type = "movie";
                e.Year = year;
                e.Id = id ?? "";
                e.Name = name;
                e.Source = source ?? "";
                e.Time = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
                e.Keys.Add(query);
                string k1 = KeyOf("movie", year, query);
                string k2 = KeyOf("movie", year, name);
                if (k1.Length > 0) map[k1] = e;
                if (k2.Length > 0) map[k2] = e;
            }
        }

        public static void Save()
        {
            lock (gate)
            {
                if (string.IsNullOrEmpty(loadedPath)) return;
                try
                {
                    StringBuilder sb = new StringBuilder();
                    sb.AppendLine("# TMDB 离线库 —— 查询成功过的片子都记在这里，之后同一部片子不再联网");
                    sb.AppendLine("# 格式：类型(tv/movie) <TAB> 片名 <TAB> id <TAB> 来源 <TAB> 季:集（电影写年份） <TAB> 时间 <TAB> 可用查询词(用|分隔)");
                    HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (KeyValuePair<string, OfflineEntry> kv in map)
                    {
                        OfflineEntry e = kv.Value;
                        string sig = e.Type + "|" + e.Name + "|" + (e.Type == "movie" ? e.Year.ToString() : "");
                        if (!seen.Add(sig)) continue;
                        sb.Append(e.Type).Append('\t')
                          .Append(e.Name).Append('\t')
                          .Append(e.Id).Append('\t')
                          .Append(e.Source).Append('\t')
                          .Append(e.Type == "movie" ? e.Year.ToString() : e.Seasons).Append('\t')
                          .Append(e.Time).Append('\t')
                          .Append(string.Join("|", e.Keys.ToArray())).Append('\t')
                          .Append(e.Extra ?? "").AppendLine();
                    }
                    try { if (File.Exists(loadedPath)) File.Copy(loadedPath, loadedPath + ".bak", true); } catch (Exception) { }
                    File.WriteAllText(loadedPath, sb.ToString(), new UTF8Encoding(false));
                }
                catch { }
            }
        }

        public static int Import(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return 0;
            int added = 0;
            lock (gate)
            {
                try
                {
                    string[] lines = File.ReadAllLines(path, Encoding.UTF8);
                    lastSkipped = 0;
                    for (int i = 0; i < lines.Length; i++)
                    {
                        try
                        {
                        string line = lines[i];
                        if (line.Length == 0 || line[0] == '#') continue;
                        string[] p = line.Split('\t');
                        if (p.Length < 3) continue;
                        OfflineEntry e = new OfflineEntry();
                        bool typeFirst2 = (p[0].Trim().ToLowerInvariant() == "tv" || p[0].Trim().ToLowerInvariant() == "movie");
                        int keyIdx2;
                        if (typeFirst2)
                        {
                            e.Type = p[0].Trim().ToLowerInvariant();
                            e.Name = p.Length > 1 ? p[1] : "";
                            e.Id = p.Length > 2 ? p[2] : "";
                            e.Source = p.Length > 3 ? p[3] : "";
                            e.Seasons = p.Length > 4 ? p[4] : "";
                            e.Time = p.Length > 5 ? p[5] : "";
                            e.Extra = p.Length > 7 ? p[7] : "";
                            keyIdx2 = 6;
                        }
                        else
                        {
                            e.Name = p[0]; e.Id = p[1]; e.Source = p[2];
                            e.Seasons = p.Length > 3 ? p[3] : "";
                            e.Time = p.Length > 4 ? p[4] : "";
                            e.Type = (p.Length > 6 && p[6].Trim().Length > 0) ? p[6].Trim().ToLowerInvariant() : "tv";
                            keyIdx2 = 5;
                        }
                        if (e.Type == "movie") int.TryParse(e.Seasons, out e.Year);
                        string nk = KeyOf(e.Type, e.Year, e.Name);
                        if (nk.Length > 0 && !map.ContainsKey(nk)) added++;
                        if (nk.Length > 0) map[nk] = e;
                        map[Norm(e.Name)] = e;
                        if (p.Length > keyIdx2 && p[keyIdx2].Length > 0)
                        {
                            string[] keys = p[keyIdx2].Split('|');
                            for (int q = 0; q < keys.Length; q++)
                            {
                                string kk = keys[q].Trim();
                                if (kk.Length == 0) continue;
                                e.Keys.Add(kk);
                                string kk2 = KeyOf(e.Type, e.Year, kk);
                                if (kk2.Length > 0) map[kk2] = e;
                            }
                        }
                        }
                        catch (Exception) { lastSkipped++; }   // 单行坏了不影响整库
                    }
                }
                catch { }
            }
            Save();
            return added;
        }

        public static bool Export(string path)
        {
            try
            {
                Save();
                if (!string.IsNullOrEmpty(loadedPath) && File.Exists(loadedPath)) { File.Copy(loadedPath, path, true); return true; }
            }
            catch { }
            return false;
        }
    }
    /// <summary>找视频旁边需要跟着改名的字幕文件（同目录、主名相同或是"主名+后缀"）。</summary>
    public static class Sidecars
    {
        public static List<string[]> Pairs(string videoFull, string newVideoName)
        {
            List<string[]> res = new List<string[]>();
            try
            {
                if (string.IsNullOrEmpty(videoFull) || string.IsNullOrEmpty(newVideoName)) return res;
                string dir = Path.GetDirectoryName(videoFull);
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return res;

                string oldStem = Path.GetFileNameWithoutExtension(videoFull);
                string newStem = Path.GetFileNameWithoutExtension(newVideoName);
                if (oldStem.Length == 0 || newStem.Length == 0) return res;

                string[] files = Directory.GetFiles(dir);
                for (int i = 0; i < files.Length; i++)
                {
                    string f = files[i];
                    string ext = Path.GetExtension(f);
                    if (!IsSubtitleExt(ext)) continue;

                    string base0 = Path.GetFileNameWithoutExtension(f);
                    if (base0.Length < oldStem.Length) continue;
                    if (string.Compare(base0, 0, oldStem, 0, oldStem.Length, StringComparison.OrdinalIgnoreCase) != 0) continue;

                    string suffix = base0.Substring(oldStem.Length);   // "" 或 ".chs" / "_cht" 之类
                    if (suffix.Length > 0)
                    {
                        char c = suffix[0];
                        if (c != '.' && c != '_' && c != '-' && c != ' ') continue;   // 避免把 010 当成 01 的字幕
                    }

                    string newName = newStem + suffix + ext;
                    if (string.Equals(newName, Path.GetFileName(f), StringComparison.OrdinalIgnoreCase)) continue;
                    string target = Path.Combine(dir, newName);
                    if (File.Exists(target)) continue;      // 目标已存在，宁可不改，避免覆盖

                    res.Add(new string[] { f, target });
                }
            }
            catch { }
            return res;
        }

        static bool IsSubtitleExt(string ext)
        {
            if (string.IsNullOrEmpty(ext)) return false;
            string[] subs = NamingEngine.SubExt;
            for (int i = 0; i < subs.Length; i++)
                if (string.Equals(subs[i], ext, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
    }

    /// <summary>带大小上限的日志写入：超过上限就把旧文件改名成 *.old.txt，重新开始。</summary>
    public static class LogFile
    {
        public static void AppendCapped(string path, string text, long limitBytes)
        {
            if (string.IsNullOrEmpty(path)) return;
            try
            {
                if (limitBytes > 0 && File.Exists(path))
                {
                    long len = new FileInfo(path).Length;
                    if (len + text.Length > limitBytes)
                    {
                        string old = Path.Combine(Path.GetDirectoryName(path),
                            Path.GetFileNameWithoutExtension(path) + ".old" + Path.GetExtension(path));
                        try { if (File.Exists(old)) File.Delete(old); } catch { }
                        try { File.Move(path, old); } catch { }
                    }
                }
                File.AppendAllText(path, text, new UTF8Encoding(false));
            }
            catch { }
        }
    }

    public class Settings
    {
        public int Version = 2;
        public string Folder = "";
        public string Template = "{title}.{se}{tags}.{group}";
        public int Season = 0;
        public int EpWidth = 2;
        public bool Reorder;
        public bool DropContainer = true;
        public bool UseFolder;
        public bool Simplified = true;
        public bool SubDirs = true;
        public bool TmdbSeason = true;
        public bool TmdbTitle = true;
        public bool TmdbAuto = true;
        public bool SeasonByName;
        public string TmdbKey = "";
        public string TmdbApi = "";        // 自定义 API 基址（逗号分隔），空=用内置两个
        public string WinSize = "";
        public string WinPos = "";

        public static Settings Load(string path)
        {
            Settings s = new Settings();
            if (!File.Exists(path)) return s;
            try
            {
                string[] lines = File.ReadAllLines(path, Encoding.UTF8);
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i];
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = line.Substring(0, eq).Trim().ToLowerInvariant();
                    string v = line.Substring(eq + 1).Trim();
                    switch (k)
                    {
                        case "settingsversion": s.Version = Num(v, 2); break;
                        case "folder": s.Folder = v; break;
                        case "template": s.Template = v.Length > 0 ? v : s.Template; break;
                        case "season": s.Season = Clamp(Num(v, 0), 0, 99); break;
                        case "epwidth": s.EpWidth = Clamp(Num(v, 2), 1, 4); break;
                        case "reorder": s.Reorder = Num(v, 0) != 0; break;
                        case "dropcontainer": s.DropContainer = Num(v, 1) != 0; break;
                        case "usefolder": s.UseFolder = Num(v, 0) != 0; break;
                        case "simp": s.Simplified = Num(v, 1) != 0; break;
                        case "subdirs": s.SubDirs = Num(v, 1) != 0; break;
                        case "tmdbseason": s.TmdbSeason = Num(v, 1) != 0; break;
                        case "tmdbttitle": s.TmdbTitle = Num(v, 1) != 0; break;
                        case "tmdbauto": s.TmdbAuto = Num(v, 1) != 0; break;
                        case "seasonbyname": s.SeasonByName = Num(v, 0) != 0; break;
                        case "tmdbkey": s.TmdbKey = v; break;
                        case "tmdbapi": s.TmdbApi = v; break;
                        case "winsize": s.WinSize = v; break;
                        case "winpos": s.WinPos = v; break;
                    }
                }
            }
            catch { }
            return s;
        }

        static int Num(string v, int def)
        {
            int n;
            return int.TryParse(v, out n) ? n : def;
        }

        /// <summary>ini 可能被手改坏，读进来一律夹到合法区间。</summary>
        static int Clamp(int v, int lo, int hi)
        {
            if (v < lo) return lo;
            if (v > hi) return hi;
            return v;
        }

        public void Save(string path)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("settingsversion=" + Version);
            sb.AppendLine("folder=" + Folder);
            sb.AppendLine("template=" + Template);
            sb.AppendLine("season=" + Season);
            sb.AppendLine("epwidth=" + EpWidth);
            sb.AppendLine("reorder=" + (Reorder ? 1 : 0));
            sb.AppendLine("dropcontainer=" + (DropContainer ? 1 : 0));
            sb.AppendLine("usefolder=" + (UseFolder ? 1 : 0));
            sb.AppendLine("simp=" + (Simplified ? 1 : 0));
            sb.AppendLine("subdirs=" + (SubDirs ? 1 : 0));
            sb.AppendLine("tmdbseason=" + (TmdbSeason ? 1 : 0));
            sb.AppendLine("tmdbttitle=" + (TmdbTitle ? 1 : 0));
            sb.AppendLine("tmdbauto=" + (TmdbAuto ? 1 : 0));
            sb.AppendLine("seasonbyname=" + (SeasonByName ? 1 : 0));
            sb.AppendLine("tmdbkey=" + TmdbKey);
            sb.AppendLine("tmdbapi=" + TmdbApi);
            sb.AppendLine("winsize=" + WinSize);
            sb.AppendLine("winpos=" + WinPos);
            try { File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false)); } catch { }
        }
    }

    public class HistoryBatch
    {
        public string Time = "";
        public string Folder = "";
        public bool Undone;
        public List<string[]> Files = new List<string[]>();   // {old, new}
    }

    public static class History
    {
        const string Head = "# 重命名历史 —— 「撤销上次」和「重命名历史」就是靠这个文件，删掉也不影响使用";

        public static List<HistoryBatch> Load(string path)
        {
            List<HistoryBatch> list = new List<HistoryBatch>();
            if (!File.Exists(path)) return list;
            try
            {
                string[] lines = File.ReadAllLines(path, Encoding.UTF8);
                HistoryBatch cur = null;
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i];
                    if (line.Trim().Length == 0) continue;
                    if (line.StartsWith("#")) continue;
                    if (line.IndexOf(" | ", StringComparison.Ordinal) >= 0 && line.IndexOf(" > ", StringComparison.Ordinal) < 0)
                    {
                        string[] p = line.Split(new string[] { " | " }, 3, StringSplitOptions.None);
                        if (p.Length < 3) continue;
                        cur = new HistoryBatch();
                        cur.Time = p[0].Trim();
                        cur.Undone = p[1].Trim() == "已回退";
                        cur.Folder = p[2].Trim();
                        list.Add(cur);
                        continue;
                    }
                    if (cur == null) continue;
                    string[] q = line.Split(new string[] { " | " }, 4, StringSplitOptions.None);
                    if (q.Length < 4) continue;
                    if (q[2].Trim() != ">") continue;
                    cur.Files.Add(new string[] { q[1].Trim(), q[3].Trim() });
                }
            }
            catch { }
            return list;
        }

        public static void Append(string path, List<string[]> done, string folder)
        {
            if (done == null || done.Count == 0) return;
            StringBuilder sb = new StringBuilder();
            if (!File.Exists(path))
            {
                sb.AppendLine(Head);
                sb.AppendLine("# 每批开头一行：时间 | 状态 | 目录");
                sb.AppendLine("# 每个文件一行：序号 | 原文件名 | > | 新文件名");
            }
            sb.AppendLine();
            sb.AppendLine(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " | 未回退 | " + folder);
            for (int i = 0; i < done.Count; i++)
            {
                sb.Append((i + 1).ToString()).Append(" | ")
                  .Append(done[i][0]).Append(" | > | ")
                  .AppendLine(done[i][1]);
            }
            try { File.AppendAllText(path, sb.ToString(), new UTF8Encoding(false)); } catch { }
        }

        /// <summary>历史里可能只记了文件名（老格式），用批次目录补成完整路径。</summary>
        public static string FullPath(string folder, string p)
        {
            if (string.IsNullOrEmpty(p)) return p;
            try
            {
                if (Path.IsPathRooted(p)) return p;
                if (!string.IsNullOrEmpty(folder)) return Path.Combine(folder, p);
            }
            catch { }
            return p;
        }

        public static void MarkUndone(string path, HistoryBatch batch)
        {
            try
            {
                if (!File.Exists(path)) return;
                string text = File.ReadAllText(path, Encoding.UTF8);
                string from = batch.Time + " | 未回退 | " + batch.Folder;
                string to = batch.Time + " | 已回退 | " + batch.Folder;
                int idx = text.IndexOf(from, StringComparison.Ordinal);
                if (idx >= 0)
                {
                    text = text.Remove(idx, from.Length).Insert(idx, to);
                    File.WriteAllText(path, text, new UTF8Encoding(false));
                }
            }
            catch { }
        }
    }

    public static class TitleMap
    {
        public static Dictionary<string, string> Load(string path)
        {
            Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.Ordinal);
            if (!File.Exists(path)) return map;
            try
            {
                string[] lines = File.ReadAllLines(path, Encoding.UTF8);
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i].Trim();
                    if (line.Length == 0 || line.StartsWith("#") || line.StartsWith(";")) continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = line.Substring(0, eq).Trim();
                    string v = line.Substring(eq + 1).Trim();
                    if (k.Length > 0 && v.Length > 0) map[k] = v;
                }
            }
            catch { }
            return map;
        }

        public static void Save(string path, Dictionary<string, string> map)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("# 片名对照表：左边 = 文件名里解析出来的原标题，右边 = 想用的中文名");
            sb.AppendLine("# 这张表优先于 TMDB，专治 TMDB 没有中文译名的片子");
            sb.AppendLine();
            foreach (KeyValuePair<string, string> kv in map)
                sb.AppendLine(kv.Key + " = " + kv.Value);
            try { File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false)); } catch { }
        }
    }
}
