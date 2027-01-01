using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace AnimeRenamer
{
    /// <summary>电影（search/movie）结果。</summary>
    public class TmdbMovie
    {
        public string Id = "";
        public string Name = "";
        public string OriginalName = "";
        public int Year;
    }
    public class TmdbShow
    {
        public string Id = "";
        public string Name = "";
        public string OriginalName = "";
        public List<SeasonInfo> Seasons = new List<SeasonInfo>();
        public List<int> PartStarts = new List<int>();
        public bool PartStartsTried;
        public bool EpisodeStartsTried;
        public List<int> EpisodeStarts = new List<int>();
        public bool SeasonNamesTried;
        public string NameSource = "";
        public string NameProbe = "";
        public Dictionary<string, string> SeasonNamesByLang = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public bool HasSeason(int number)
        {
            for (int i = 0; i < Seasons.Count; i++)
                if (Seasons[i].Number == number) return true;
            return false;
        }

        public int EpisodesOf(int number)
        {
            for (int i = 0; i < Seasons.Count; i++)
                if (Seasons[i].Number == number) return Seasons[i].Episodes;
            return 0;
        }

        /// <summary>从文件名里按"季名"认季：命中该剧某季的名字就返回那一季，认不出返回 -1。</summary>
        public int SeasonByName(string text)
        {
            if (string.IsNullOrEmpty(text) || SeasonNamesByLang.Count == 0) return -1;
            string hay = TmdbService.NormNameForCompare(text);
            if (hay.Length < 2) return -1;

            // 文件名里可能同时出现总名和季名（"小书痴… 领主的养女"），
            // 取"出现位置最靠后"的那个——季标题通常在总名之后。
            string self = TmdbService.NormNameForCompare(Name);
            string orig = TmdbService.NormNameForCompare(OriginalName);
            int best = -1, bestPos = -1, bestLen = 0;
            foreach (KeyValuePair<string, string> kv in SeasonNamesByLang)
            {
                string raw = kv.Value;
                if (string.IsNullOrEmpty(raw)) continue;
                string needle = TmdbService.NormNameForCompare(raw);
                if (needle.Length < 2) continue;
                // 季名其实就是剧名/原名（如 S1="NEW GAME!"、S2="NEW GAME!!"）→ 认不出季，跳过
                if (needle == self || needle == orig) continue;
                int num;
                if (!int.TryParse(kv.Key, out num) || num < 1) continue;
                int pos = hay.LastIndexOf(needle, StringComparison.Ordinal);
                // 只在标题开头出现（多是剧名本身）不算季名
                if (pos <= 0) continue;
                if (pos > bestPos || (pos == bestPos && needle.Length > bestLen))
                {
                    best = num;
                    bestPos = pos;
                    bestLen = needle.Length;
                }
            }
            return best;
        }

        public string SeasonNameOf(int number)
        {
            for (int i = 0; i < Seasons.Count; i++)
                if (Seasons[i].Number == number) return Seasons[i].Name;
            return "";
        }
    }

    /// <summary>TMDB 查询：搜索 → 详情 → 译名表 → 别名表；串行节流 + 6 秒超时 + 3 次重试。</summary>
    public class TmdbService
    {
        public static int CourGapDays = 70;
        public static bool PreferSimplified = true;
        public static bool NeedSeasonNames = false;   // 勾了"按季名定季"才需要译名表
        public static bool IgnoreOffline = false;     // 勾了"强制联网刷新"就跳过离线库
        public static int OfflineHits = 0;            // 本次分析命中离线库次数
        public static int MemHits = 0;                // 本次分析命中内存缓存次数
        public static int MovieNetErrors = 0;         // 电影：请求异常次数
        public static int MovieNoCandidate = 0;       // 电影：没有合格候选
        public static int MovieAmbiguous = 0;         // 电影：多个候选分不出
        public static int NetQueries = 0;             // 本次分析联网次数
        // 两个官方域名：api.tmdb.org 走 CloudFront（国内多数情况可达），官方域名作备选
        public static readonly string[] DefaultHosts = {
            "https://api.tmdb.org/3/",
            "https://api.themoviedb.org/3/"
        };
        static List<string> hosts = new List<string>(DefaultHosts);
        static int hostIdx = 0;
        static readonly object hostLock = new object();

        /// <summary>设置 API 基址（逗号分隔，按顺序尝试）。传空则用默认两个。</summary>
        public static void SetHosts(string csv)
        {
            lock (hostLock)
            {
                hosts = new List<string>();
                if (!string.IsNullOrEmpty(csv))
                {
                    string[] parts = csv.Split(new char[] { ',', ';', '|', ' ' }, StringSplitOptions.RemoveEmptyEntries);
                    for (int i = 0; i < parts.Length; i++)
                    {
                        string h = parts[i].Trim();
                        if (h.Length == 0) continue;
                        if (!h.StartsWith("http", StringComparison.OrdinalIgnoreCase)) continue;
                        hosts.Add(h);
                    }
                }
                if (hosts.Count == 0) hosts = new List<string>(DefaultHosts);
                hostIdx = 0;
            }
        }

        /// <summary>当前正在用的基址（排查网络问题时显示）。</summary>
        public static string CurrentHost
        {
            get { lock (hostLock) { return hosts.Count > 0 ? hosts[hostIdx % hosts.Count] : ""; } }
        }
        const int TimeoutMs = 6000;
        const int MinGapMs = 60;

        static readonly object Gate = new object();
        static DateTime LastRequest = DateTime.MinValue;
        public static int ConsecutiveFailures = 0;

        string key = "";
        readonly Dictionary<string, TmdbShow> cache = new Dictionary<string, TmdbShow>(StringComparer.OrdinalIgnoreCase);
        readonly object cacheLock = new object();   // 会被多路线程并发读写，必须加锁
        public string LastError = "";
        public int RequestCount = 0;

        public TmdbService() { }

        public TmdbService(string apiKey) { Key = apiKey; }

        public string Key
        {
            get { return key; }
            set
            {
                string v = (value ?? "").Trim();
                if (v != key)
                {
                    key = v;
                    lock (cacheLock) { cache.Clear(); }
                }
            }
        }

        public bool Ready { get { return key.Length == 32 || key.Length == 36; } }

        public void ClearCache() { lock (cacheLock) { cache.Clear(); } }

        // ------------------------------------------------------------ 查片

        /// <summary>按片名（可带年份）查电影；返回 TMDB 中文名与年份，查不到返回 null。</summary>
        public TmdbMovie LookupMovie(string title, int yearHint)
        {
            if (string.IsNullOrEmpty(title)) return null;
            string q = CleanQuery(title);
            if (q.Length == 0) return null;
            // 先看离线库（带年份）：命中就不再联网
            int probeYear = yearHint;
            if (IgnoreOffline == false)
            {
                OfflineEntry oe = OfflineDb.FindMovie(q, probeYear);
                if (oe != null && !string.IsNullOrEmpty(oe.Name))
                {
                    System.Threading.Interlocked.Increment(ref OfflineHits);
                    TmdbMovie hit = new TmdbMovie();
                    hit.Id = oe.Id;
                    hit.Name = oe.Name;
                    hit.OriginalName = oe.Name;
                    hit.Year = oe.Year > 0 ? oe.Year : probeYear;
                    return hit;
                }
            }
            string qn = ChineseConverter.ToSimplified(NormForCompare(q));
            TmdbMovie best = null;
            double bestScore = -1;
            bool bestNameMatched = false;
            double secondScore = -1;
            string secondId = "";
            bool hadNetError = false;
            foreach (string lang in new string[] { "zh-CN", "zh-TW" })
            {
                string path = "search/movie?api_key=" + key + "&language=" + lang + "&query=" + Uri.EscapeDataString(q);
                if (yearHint > 0 && !Regex.IsMatch(q, @"\d{4}")) path += "&year=" + yearHint;
                string json;
                try { json = WebGetPath(path); } catch (Exception) { hadNetError = true; continue; }
                if (string.IsNullOrEmpty(json)) continue;
                foreach (Match obj in Regex.Matches(json, "\\{[^{}]*\\}"))
                {
                    string o = obj.Value;
                    string id = JsonFirstInt(o, "id", true);
                    string nm = JsonFirstString(o, "title", true);
                    string on = JsonFirstString(o, "original_title", true);
                    string rd = JsonFirstString(o, "release_date", true);
                    if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(nm)) continue;
                    int y = 0;
                    if (rd.Length >= 4) int.TryParse(rd.Substring(0, 4), out y);
                    int votes = 0;
                    string vt = JsonFirstInt(o, "vote_count", true);
                    if (!string.IsNullOrEmpty(vt)) int.TryParse(vt, out votes);

                    string n1 = ChineseConverter.ToSimplified(NormForCompare(nm));
                    string n2 = ChineseConverter.ToSimplified(NormForCompare(on));
                    double titleScore = 0;
                    if (n1 == qn) titleScore += 130;
                    else if (n1.StartsWith(qn) || qn.StartsWith(n1)) titleScore += 55;
                    else if (n1.Contains(qn) || qn.Contains(n1)) titleScore += 25;
                    double origScore = 0;
                    if (n2.Length > 0 && n2 == qn) origScore += 90;
                    else if (n2.Length > 0 && (n2.StartsWith(qn) || qn.StartsWith(n2))) origScore += 40;
                    double score = Math.Max(titleScore, origScore);
                    score += Math.Min(70, Math.Log10(votes + 1) * 16);
                    if (votes == 0) score -= 80;
                    else if (votes < 10) score -= 55;
                    if (yearHint > 0)
                    {
                        if (y == yearHint) score += 45;
                        else if (Math.Abs(y - yearHint) <= 2) score += 10;
                        else if (Math.Abs(y - yearHint) <= 4) score -= 15;
                        else score -= 45;
                    }
                    if (Regex.IsMatch(nm, @"(?i)^(the )?(making of|behind the|documentary|backstage)")) score -= 60;
                    if (nm.Length > q.Length * 3 && nm.Length > 25) score -= 25;

                    bool nameMatched = n1 == qn || n2 == qn
                        || (n1.Length > 0 && (n1.StartsWith(qn) || qn.StartsWith(n1) || n1.Contains(qn) || qn.Contains(n1)))
                        || (n2.Length > 2 && (n2.StartsWith(qn) || qn.StartsWith(n2)));
                    if (score > bestScore)
                    {
                        secondScore = bestScore;
                        secondId = best != null ? best.Id : "";
                        bestScore = score;
                        best = new TmdbMovie();
                        best.Id = id;
                        best.Name = nm;
                        best.OriginalName = on;
                        best.Year = y;
                        bestNameMatched = nameMatched;
                    }
                    else if (score > secondScore && best != null && id != best.Id)
                    {
                        secondScore = score;
                        secondId = id;
                    }
                }
                if (bestScore >= 150) break;
            }
            if (hadNetError) System.Threading.Interlocked.Increment(ref MovieNetErrors);
            if (best == null || bestScore < 40)
            {
                System.Threading.Interlocked.Increment(ref MovieNoCandidate);
                return null;
            }
            // 片名对不上、年份也对不上 → 只是票数凑出来的，不算识别
            if (!bestNameMatched && !(yearHint > 0 && best.Year == yearHint))
            {
                System.Threading.Interlocked.Increment(ref MovieNoCandidate);
                return null;
            }
            // 前两名分数很近且不是同一部 → 留待人工确认
            if (secondScore > 0 && bestScore - secondScore < 6 && secondId.Length > 0 && secondId != best.Id)
            {
                System.Threading.Interlocked.Increment(ref MovieAmbiguous);
                return null;
            }
            // 拿到的还是英文/日文 → 查一次译名表，尽量给中文
            if (!IsChineseTitle(best.Name) && !string.IsNullOrEmpty(best.Id))
            {
                try
                {
                    string tr = WebGetPath("movie/" + best.Id + "/translations?api_key=" + key);
                    string zh = PickFromTranslationsGeneric(tr);
                    if (zh.Length > 0) { best.Name = zh; }
                }
                catch (Exception) { }
            }
            try { OfflineDb.PutMovie(q, best.Year > 0 ? best.Year : yearHint, best.Id, best.Name, "搜索结果"); } catch (Exception) { }
            return best;
        }
        public TmdbShow Lookup(string title)
        {
            return Lookup(title, 0);
        }

        public TmdbShow Lookup(string title, int yearHint)
        {
            if (string.IsNullOrEmpty(title)) return null;
            TmdbShow hit;
            lock (cacheLock) { if (cache.TryGetValue(title, out hit)) { System.Threading.Interlocked.Increment(ref MemHits); return hit; } }

            // ① 先查离线库：这里命中就完全不联网（强制刷新时跳过）
            OfflineEntry oe = IgnoreOffline ? null : OfflineDb.Find(title);
            if (oe == null && !IgnoreOffline) oe = OfflineDb.Find(CleanQuery(title));
            if (oe != null && !string.IsNullOrEmpty(oe.Name))
            {
                TmdbShow off = ShowFromOffline(oe);
                if (off != null)
                {
                    System.Threading.Interlocked.Increment(ref OfflineHits);
                    lock (cacheLock) { cache[title] = off; }
                    return off;
                }
            }

            // 标题末尾的年份（Charlotte.2015 / overlord.2018）→ 当年份提示，别把年份带进查询词
            int tvYearHint = yearHint;
            {
                Match ym = Regex.Match(title, @"[\s\.\-_]*[\(（]?((?:19|20)\d{2})[\)）]?\s*$");
                if (ym.Success)
                {
                    int.TryParse(ym.Groups[1].Value, out tvYearHint);
                    title = title.Substring(0, ym.Index).Trim();
                }
            }
            string query = CleanQuery(title);
            // 文件名用点分隔的（Strike.The.Blood）→ 搜索词换成空格，否则 TMDB 搜不到
            if (query.IndexOf('.') >= 0 && Regex.Matches(query, @"\.").Count >= 2)
                query = Regex.Replace(query, @"\.+", " ").Trim();
            string json = "";
            List<string> jsons = new List<string>();
            try
            {
                string lang = PreferSimplified ? "zh-CN" : "zh-TW";
                string path2 = "search/tv?api_key=" + key + "&query=" + Uri.EscapeDataString(query) + "&language=" + lang;
                // 先只发 1 个请求（带年份更准），够了就不再补请求——这是速度关键
                if (tvYearHint > 0)
                {
                    string withYear = "";
                    try { withYear = WebGetPath(path2 + "&first_air_date_year=" + tvYearHint); } catch (Exception) { }
                    if (!string.IsNullOrEmpty(withYear)) jsons.Add(withYear);
                }
                bool needMore = jsons.Count == 0;
                if (!needMore)
                {
                    string nm0;
                    string id0 = PickBestIds(jsons.ToArray(), query, out nm0, tvYearHint);
                    needMore = string.IsNullOrEmpty(id0) || !IsChineseTitle(nm0);
                }
                if (needMore)
                {
                    // 不带年份那份：有的番加了年份过滤反而搜不到
                    try
                    {
                        string jsonNoYear = WebGetPath(path2);
                        if (!string.IsNullOrEmpty(jsonNoYear)) jsons.Add(jsonNoYear);
                    }
                    catch (Exception) { }
                }
                // 名字还是不中文，且查询是拉丁文：补 en-US（中文库可能把 Strike the Blood 索引成别的）
                {
                    string nm1;
                    string id1 = PickBestIds(jsons.ToArray(), query, out nm1, tvYearHint);
                    if ((string.IsNullOrEmpty(id1) || !IsChineseTitle(nm1)) && !Regex.IsMatch(query, @"[\u4e00-\u9fff]"))
                    {
                        try
                        {
                            string enPath = "search/tv?api_key=" + key + "&query=" + Uri.EscapeDataString(query) + "&language=en-US";
                            string jsonEn = WebGetPath(enPath);
                            if (!string.IsNullOrEmpty(jsonEn)) jsons.Add(jsonEn);
                        }
                        catch (Exception) { }
                    }
                }
                json = jsons.Count > 0 ? jsons[0] : "";
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                throw;
            }

            string bestName;
            string id = PickBestIds(jsons.ToArray(), query, out bestName, tvYearHint);

            // 整串搜不到时，试罗马字写法的变体（wo→o、uu→u、去掉末尾标点），再不行才截短
            if (string.IsNullOrEmpty(id))
            {
                foreach (string variant in QueryVariants(query))
                {
                    if (variant == query) continue;
                    // 中文查询两种语言都试：zh-CN 库查不到的，zh-TW 库里往往正好是原片名
                    string[] langs = Regex.IsMatch(variant, @"[\u4e00-\u9fff]")
                        ? new string[] { PreferSimplified ? "zh-CN" : "zh-TW", PreferSimplified ? "zh-TW" : "zh-CN" }
                        : new string[] { PreferSimplified ? "zh-CN" : "zh-TW" };
                    foreach (string lang2 in langs)
                    {
                        string j2;
                        try { j2 = WebGetPath("search/tv?api_key=" + key + "&query=" + Uri.EscapeDataString(variant) + "&language=" + lang2); }
                        catch { continue; }
                        string nm2;
                        string id2 = PickBestId(j2, variant, out nm2, tvYearHint);
                        if (string.IsNullOrEmpty(id2)) continue;
                        if (!string.Equals(variant, nm2, StringComparison.Ordinal))
                        {
                            // 命中的名字就是"查询词+后缀"（辉夜大小姐想让我告白 初吻 → …初吻不会结束）也算对
                            string nv = NormForCompare(variant);
                            string nn = NormForCompare(nm2);
                            bool prefixHit = nv.Length >= 6 && nn.Length >= nv.Length && nn.StartsWith(nv, StringComparison.Ordinal);
                            if (!prefixHit && !TitleConfirmed(variant, id2)) continue;
                        }
                        id = id2; bestName = nm2;
                        break;
                    }
                    if (!string.IsNullOrEmpty(id)) break;
                }
            }
            if (string.IsNullOrEmpty(id)) { lock (cacheLock) { cache[title] = null; } return null; }

            // 中文库里常常没有日系番（"overlord" 只搜出一堆同名洋剧）→ 再补一份 en-US 搜索结果一起挑
            if (!IsChineseTitle(bestName) || string.IsNullOrEmpty(bestName))
            {
                try
                {
                    string enJson = WebGetPath("search/tv?api_key=" + key + "&query=" + Uri.EscapeDataString(query) + "&language=en-US");
                    if (!string.IsNullOrEmpty(enJson))
                    {
                        string nmEn;
                        string idEn = PickBestIds(new string[] { json, enJson }, query, out nmEn, tvYearHint);
                        if (!string.IsNullOrEmpty(idEn)) { id = idEn; bestName = nmEn; }
                    }
                }
                catch (Exception) { }
            }

            TmdbShow show = LoadShow(id, bestName);
            if (show != null)
            {
                lock (cacheLock) { cache[title] = show; }
                try
                {
                    OfflineDb.Put(title, show.Id, show.Name, show.NameSource, SeasonsToString(show));
                    OfflineDb.Put(query, show.Id, show.Name, show.NameSource, SeasonsToString(show));
                }
                catch { }
            }
            return show;
        }

        /// <summary>整串查不到时依次尝试的写法（越靠前越安全）。</summary>
        static List<string> QueryVariants(string q)
        {
            List<string> list = new List<string>();
            list.Add(q);
            // 多个译名拼在一起的（药师少女的独语.药屋少女的呢喃）逐段再试，避免整串搜不到
            if (q.IndexOf('.') > 0)
            {
                foreach (string seg in q.Split('.'))
                {
                    string segTrim = seg.Trim();
                    if (segTrim.Length >= 2 && !list.Contains(segTrim)) list.Add(segTrim);
                    if (ChineseConverter.HasTraditional(segTrim))
                    {
                        string segSimp = ChineseConverter.ToSimplified(segTrim);
                        if (!string.IsNullOrEmpty(segSimp) && !list.Contains(segSimp)) list.Add(segSimp);
                    }
                }
            }
            // 繁体标题也拿简体试一次（TMDB 中文条目多是简体）
            if (ChineseConverter.HasTraditional(q))
            {
                string simp = ChineseConverter.ToSimplified(q);
                if (!string.IsNullOrEmpty(simp) && simp != q) list.Add(simp);
            }
            string a = Regex.Replace(q, @"(?i)\bwo\b", "o");            // Shibou Yuugi de Meshi wo Kuu → … o Kuu
            if (a != q) list.Add(a);
            // 注意：不要做 uu→u。日文「遊戯」可写 Yuugi 也可写 Yugi，但 TMDB 是两部不同的番
            //   Yuugi → 不思议游戏（ふしぎ遊戯）
            //   Yugi  → 游戏王（遊☆戯☆王）
            // 换错比查不到更糟，所以只保留 wo→o 这一条安全变体
            string b = a;
            string c = Regex.Replace(b, @"[\.\,，。]+$", "").Trim();
            if (c != b && c.Length > 0) list.Add(c);
            // 中文长标题：拿开头一段 + 结尾几个字再试
            //   輝夜姬想讓人告白 / 永不結束的初吻 → 「輝夜姬想讓人告白 初吻」这种才搜得到
            {
                string[] cw = c.Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                if (cw.Length >= 2 && Regex.IsMatch(c, @"[\u4e00-\u9fff]"))
                {
                    string head = cw[0];
                    string tail = cw[cw.Length - 1];
                    if (Regex.IsMatch(head, @"[\u4e00-\u9fff]") && tail.Length >= 3)
                    {
                        for (int k = 2; k <= Math.Min(4, tail.Length - 1); k++)
                        {
                            string cand = head + " " + tail.Substring(tail.Length - k);
                            if (!list.Contains(cand)) list.Add(cand);
                            if (ChineseConverter.HasTraditional(cand))
                            {
                                string simpC = ChineseConverter.ToSimplified(cand);
                                if (!string.IsNullOrEmpty(simpC) && !list.Contains(simpC)) list.Add(simpC);
                            }
                        }
                    }
                }
            }
            // 长罗马字标题：逐词从尾巴删，直到剩 3 个词（新网球王子 U-17 World Cup 这种能搜到）
            {
                string[] ws = c.Split(' ');
                if (ws.Length > 3)
                {
                    for (int n = ws.Length - 1; n >= 3; n--)
                    {
                        string cut = string.Join(" ", ws, 0, n);
                        if (!list.Contains(cut)) list.Add(cut);
                    }
                }
            }
            // 去掉结尾年份：Yuru Camp 2018 → Yuru Camp
            string noYear = Regex.Replace(c, @"\s+(19|20)\d{2}$", "");
            if (noYear != c && noYear.Length > 0 && !list.Contains(noYear)) list.Add(noYear);

            // 再去掉最后的 1~2 个词（保守：先短一个词）
            string[] words = c.Split(' ');
            for (int drop = 1; drop <= 2 && words.Length - drop >= 2; drop++)
            {
                StringBuilder sb2 = new StringBuilder();
                for (int i = 0; i < words.Length - drop; i++) { if (i > 0) sb2.Append(' '); sb2.Append(words[i]); }
                list.Add(sb2.ToString());
            }
            return list;
        }

        /// <summary>核验：该条目的别名/译名里能对上新标题（忽略 wo/o、大小写、标点）。</summary>
        bool TitleConfirmed(string originalTitle, string id)
        {
            string want = NormForCompare(originalTitle);
            if (want.Length < 4) return false;
            string alts;
            try { alts = WebGetPath("tv/" + id + "/alternative_titles?api_key=" + key); }
            catch { return false; }
            string normAlts = NormForCompare(Regex.Replace(alts, "\"", " "));
            if (normAlts.IndexOf(want, StringComparison.Ordinal) >= 0) return true;
            // 退一步：要求前 3 个词都在别名里
            string[] w = want.Split(' ');
            int hitWords = 0;
            for (int i = 0; i < w.Length && i < 3; i++)
                if (w[i].Length > 2 && normAlts.IndexOf(w[i], StringComparison.Ordinal) >= 0) hitWords++;
            return hitWords >= Math.Min(3, w.Length);
        }

        /// <summary>比较用：小写、去标点、wo→o、uu→u、压缩空格。</summary>
        static string NormForCompare(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            string t = s.ToLowerInvariant();
            t = Regex.Replace(t, @"(?i)\bwo\b", "o");
            t = Regex.Replace(t, @"uu", "u");
            t = Regex.Replace(t, @"[^a-z0-9\u3040-\u30ff\u4e00-\u9fff]+", " ");
            t = Regex.Replace(t, @"\s+", " ").Trim();
            return t;
        }

        public TmdbShow LookupById(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            TmdbShow hit;
            lock (cacheLock) { if (cache.TryGetValue("id:" + id, out hit)) return hit; }
            TmdbShow show = LoadShow(id, "");
            if (show != null) { lock (cacheLock) { cache["id:" + id] = show; } }
            return show;
        }

        TmdbShow LoadShow(string id, string searchName)
        {
            string json = WebGetPath("tv/" + id + "?api_key=" + key);
            TmdbShow show = new TmdbShow();
            show.Id = id;
            show.Name = JsonTopString(json, "name");
            show.OriginalName = JsonTopString(json, "original_name");
            show.Seasons = ParseSeasons(json);
            if (show.Seasons.Count == 0) return show;

            // 搜索接口已经按语言返回了名字：是中文就直接用，省掉一次网络请求（原来每部要多花 300ms~2s）
            bool searchIsCjk = IsChineseTitle(searchName);
            bool needTrans = NeedSeasonNames || !searchIsCjk;

            string tr = "";
            if (needTrans)
            {
                try { tr = WebGetPath("tv/" + id + "/translations?api_key=" + key); }
                catch { }
            }

            string zh = "";
            if (tr.Length > 0)
            {
                zh = PickFromTranslations(tr);
                if (zh.Length > 0) show.NameSource = "译名表";
            }

            if (zh.Length == 0 && !searchIsCjk)
            {
                try
                {
                    string alt = WebGetPath("tv/" + id + "/alternative_titles?api_key=" + key);
                    zh = PickFromAlternative(alt);
                    if (zh.Length > 0) show.NameSource = "别名表";
                }
                catch { }
            }

            if (zh.Length == 0 && searchIsCjk)
            {
                zh = searchName;                 // 搜索结果本身就是中文名
                if (show.NameSource.Length == 0) show.NameSource = "搜索结果";
            }

            if (zh.Length > 0) show.Name = zh;
            else if (show.NameSource.Length == 0) show.NameSource = "原名";
            // 季名（用于按季名定季）：复用上面那份译名表，不再重复请求
            if (tr.Length > 0)
            {
                try { ParseSeasonNames(tr, show); } catch { }
            }

            return show;
        }

        // ------------------------------------------------------------ 解析

        public static List<SeasonInfo> ParseSeasons(string json)
        {
            List<SeasonInfo> list = new List<SeasonInfo>();
            MatchCollection objs = Regex.Matches(json, @"\{[^{}]*\}");
            for (int i = 0; i < objs.Count; i++)
            {
                string o = objs[i].Value;
                string num = JsonFirstInt(o, "season_number", true);
                string cnt = JsonFirstInt(o, "episode_count", true);
                if (num == null || cnt == null) continue;
                int n, e;
                if (!int.TryParse(num, out n)) continue;
                if (!int.TryParse(cnt, out e)) continue;
                SeasonInfo si = new SeasonInfo(n, e);
                si.Name = JsonFirstString(o, "name", true);
                string ad = JsonFirstString(o, "air_date", true);
                if (!string.IsNullOrEmpty(ad))
                {
                    DateTime d;
                    if (DateTime.TryParseExact(ad, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d)) si.AirDate = d;
                }
                // 0 季（特别篇）也算，但不用它定正片季号
                list.Add(si);
            }
            list.Sort(delegate (SeasonInfo a, SeasonInfo b) { return a.Number.CompareTo(b.Number); });
            return list;
        }

        static void ParseSeasonNames(string json, TmdbShow show)
        {
            // translations 里每个对象带 name + iso_639_1，粗略映射：同名季按序号对齐不做，只存一份
            MatchCollection objs = Regex.Matches(json, @"\{[^{}]*\}");
            for (int i = 0; i < objs.Count; i++)
            {
                string o = objs[i].Value;
                string lang = JsonFirstString(o, "iso_639_1", true);
                string name = JsonFirstString(o, "name", true);
                if (string.IsNullOrEmpty(lang) || string.IsNullOrEmpty(name)) continue;
                if (!show.SeasonNamesByLang.ContainsKey(lang)) show.SeasonNamesByLang[lang] = name;
            }
        }

        public List<int> GetPartStarts(TmdbShow show)
        {
            if (show == null) return new List<int>();
            if (show.PartStartsTried) return show.PartStarts;
            show.PartStartsTried = true;

            List<SeasonInfo> real = new List<SeasonInfo>();
            for (int i = 0; i < show.Seasons.Count; i++)
                if (show.Seasons[i].Number > 0) real.Add(show.Seasons[i]);
            if (real.Count <= 1) { show.PartStarts.Add(1); return show.PartStarts; }

            List<int> starts = new List<int>();
            int acc = 1;
            starts.Add(1);
            for (int i = 1; i < real.Count; i++)
            {
                bool newPart;
                if (real[i].AirDate.HasValue && real[i - 1].AirDate.HasValue)
                {
                    double days = (real[i].AirDate.Value - real[i - 1].AirDate.Value).TotalDays;
                    newPart = days > CourGapDays;
                }
                else
                {
                    newPart = true;      // 没有日期信息（例如离线库）：按各季独立计，别把起点都算成 1
                }
                if (!newPart && real[i].Number != real[i - 1].Number + 1) newPart = true;
                acc += real[i - 1].Episodes;
                starts.Add(newPart ? acc : starts[starts.Count - 1]);
            }
            show.PartStarts = starts;
            return starts;
        }

        /// <summary>
        /// 只有一季、但实际分成好几部分的剧（例如 37 集里 25 集是上半部结局、26 集起是后半部）：
        /// 按每集播出日期的大间隔切分，返回每一部分的起始集号。
        /// 文件里写"第 2 季 第 7 集"时，用它折成 26+7-1=32 集。
        /// </summary>
        public List<int> GetEpisodePartStarts(TmdbShow show)
        {
            if (show == null) return new List<int>();
            if (show.EpisodeStartsTried) return show.EpisodeStarts;
            show.EpisodeStartsTried = true;

            SeasonInfo only = null;
            int realCount = 0;
            for (int i = 0; i < show.Seasons.Count; i++)
                if (show.Seasons[i].Number > 0 && show.Seasons[i].Episodes > 0) { realCount++; only = show.Seasons[i]; }
            if (realCount != 1) return show.EpisodeStarts;

            string json;
            try { json = WebGetPath("tv/" + show.Id + "/season/" + only.Number + "?api_key=" + key + "&language=zh-CN"); }
            catch { return show.EpisodeStarts; }
            if (string.IsNullOrEmpty(json)) return show.EpisodeStarts;

            // 逐集信息里同时有 air_date 和 episode_number，但每集对象还嵌着 crew/guest_stars，
            // 直接按对象切会切碎，所以分别按顺序取两个数组再配对
            // 只取 "episodes" 之后的集信息（前面的 air_date 是这一季本身的首播日，会造成错位）
            int epIdx = json.IndexOf("\"episodes\"");
            string epJson = epIdx > 0 ? json.Substring(epIdx) : json;
            var nums = Regex.Matches(epJson, "\"episode_number\"\\s*:\\s*(\\d+)");
            var dates = Regex.Matches(epJson, "\"air_date\"\\s*:\\s*\"([^\"]*)\"");
            var eps = new List<int>();
            var dts = new List<DateTime?>();
            int pairCount = Math.Min(nums.Count, dates.Count);
            for (int pi = 0; pi < pairCount; pi++)
            {
                int num;
                if (!int.TryParse(nums[pi].Groups[1].Value, out num)) continue;
                DateTime d;
                DateTime? dd = null;
                if (DateTime.TryParseExact(dates[pi].Groups[1].Value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d)) dd = d;
                eps.Add(num); dts.Add(dd);
            }            if (eps.Count < 2) return show.EpisodeStarts;

            var starts = new List<int>();
            starts.Add(eps[0]);
            for (int i = 1; i < eps.Count; i++)
            {
                bool newPart = false;
                if (dts[i].HasValue && dts[i - 1].HasValue)
                {
                    double days = (dts[i].Value - dts[i - 1].Value).TotalDays;
                    if (days > CourGapDays) newPart = true;
                }
                if (newPart) starts.Add(eps[i]);
            }
            show.EpisodeStarts = starts;
            return starts;
        }

        /// <summary>把文件名里的集号映射到 TMDB 的 季/集。</summary>
        public static void MapSeason(List<SeasonInfo> seasons, List<int> partStarts, int hintSeason,
            int fileEpisode, bool explicitSE, out int season, out int episode, out string how)
        {
            MapSeason(seasons, partStarts, hintSeason, fileEpisode, explicitSE, null, out season, out episode, out how);
        }

        public static void MapSeason(List<SeasonInfo> seasons, List<int> partStarts, int hintSeason,
            int fileEpisode, bool explicitSE, List<int> episodePartStarts,
            out int season, out int episode, out string how, bool preferSeasonLocal = false)
        {
            season = hintSeason; episode = fileEpisode; how = "文件名";
            if (season <= 0) season = 1;

            // S00（特别篇）：原样保留
            if (explicitSE && hintSeason == 0)
            {
                season = 0; episode = fileEpisode;
                how = "文件名写 S00（特别篇），保留第 0 季";
                return;
            }

            if (seasons == null || seasons.Count == 0)
            {
                how = "TMDB 没有可用季度信息";
                return;
            }

            List<SeasonInfo> real = new List<SeasonInfo>();
            for (int i = 0; i < seasons.Count; i++)
                if (seasons[i].Number > 0 && seasons[i].Episodes > 0) real.Add(seasons[i]);
            if (real.Count == 0) { how = "TMDB 没有可用季度信息"; return; }

            // ---- 1) 文件名写了季号（第N季 / Season N / SxxExx）
            if (hintSeason > 0)
            {
                SeasonInfo target = FindSeason(real, hintSeason);
                // TMDB 只有一季、但实际分成几部分（例如 37 集里 26 集起是后半部）：
                // 文件名写"第 2 季 第 7 集" → 折成 26+7-1 = 32 集
                if (target == null && !explicitSE && episodePartStarts != null && episodePartStarts.Count >= hintSeason && real.Count == 1)
                {
                    int partStart = episodePartStarts[hintSeason - 1];
                    int folded = partStart + fileEpisode - 1;
                    if (folded >= 1 && folded <= real[0].Episodes)
                    {
                        season = real[0].Number;
                        episode = folded;
                        how = "TMDB 只有一季（" + real[0].Episodes + " 集），按分节折算：第 " + hintSeason + " 季第 " + fileEpisode + " 集 = 第 " + folded + " 集";
                        return;
                    }
                }
                if (explicitSE && (target == null || fileEpisode > target.Episodes))
                {
                    season = hintSeason;
                    episode = fileEpisode;
                    how = "TMDB 季集数据未覆盖该文件，保留文件名中的明确季集";
                    return;
                }
                if (target != null)
                {
                    // 同组文件里已经有本季的「季内编号」（例如已有 Season 2 - 12），
                    // 这一季的文件就是按本季第 N 集编的：13 也表示本季第 13 集，不能折成第 2 季第 1 集。
                    if (preferSeasonLocal && fileEpisode >= 1 && fileEpisode <= target.Episodes)
                    {
                        season = hintSeason;
                        episode = fileEpisode;
                        how = "同组有本季季内编号的文件，按季内编号：第 " + hintSeason + " 季第 " + fileEpisode + " 集";
                        return;
                    }
                    if (fileEpisode >= 1 && fileEpisode <= target.Episodes)
                    {
                        // 还要看是不是"整部连编"的集号：例如 2nd Season - 13～25（S1 有 12 集），
                        // 13 虽然没超过 S2 的 13 集，但它其实是 S2 的第 1 集。
                        int before0 = 0;
                        for (int k = 0; k < real.Count; k++)
                            if (real[k].Number < hintSeason) before0 += real[k].Episodes;

                        int sc, ec;
                        // 只有"季号是文字提示"（如 2nd Season / 第2季）才允许按整部连编重算；
                        // 文件名已经写明 SxxExx 的，就照它写的算，不能再折一次。
                        if (!explicitSE && hintSeason >= 2 && before0 > 0 && fileEpisode > before0 &&
                            TryCumulative(real, partStarts, fileEpisode, out sc, out ec))
                        {
                            season = sc; episode = ec;
                            how = "文件名写第 " + hintSeason + " 季，集号超过前面各季总集数（" + before0 + "）→ 按整部连编 → 第 " + sc + " 季第 " + ec + " 集";
                            return;
                        }

                        season = hintSeason; episode = fileEpisode;
                        how = "文件名写第 " + hintSeason + " 季，TMDB 有该季（" + target.Episodes + " 集）";
                        return;
                    }
                    // 集号超过该季集数：只有"比前面所有季加起来还大"才算累计写法
                    // （否则就是"第3季 第12集"这种人写的明确集号，不能硬折成 S02E04）
                    int before = 0;
                    for (int i = 0; i < real.Count; i++)
                        if (real[i].Number < hintSeason) before += real[i].Episodes;

                    int s2, e2;
                    if (fileEpisode > before && TryCumulative(real, partStarts, fileEpisode, out s2, out e2))
                    {
                        season = s2; episode = e2;
                        how = "文件名写第 " + hintSeason + " 季，但集号是累计的 → 第 " + s2 + " 季第 " + e2 + " 集";
                        return;
                    }
                    season = hintSeason; episode = fileEpisode;
                    how = "文件名写第 " + hintSeason + " 季，TMDB 该季只有 " + target.Episodes
                        + " 集，但集号没超过前面各季总集数（" + before + "），按文件名保留";
                    return;
                }

                // TMDB 没有这一季：把"第 N 季第 x 集"折成累计集号，落回 TMDB 已有的季
                int totalAll = 0;
                for (int k = 0; k < real.Count; k++) totalAll += real[k].Episodes;
                int flat = FlatEpisode(real, hintSeason, fileEpisode);
                int s3, e3;

                if (flat <= totalAll && TryCumulative(real, partStarts, flat, out s3, out e3))
                {
                    season = s3; episode = e3;
                    how = "文件名写第 " + hintSeason + " 季第 " + fileEpisode + " 集，TMDB 没有该季 → 累计第 " + flat + " 集，归入第 " + s3 + " 季第 " + e3 + " 集";
                    return;
                }

                // 折算会超出 TMDB 总集数（比如"第3季第32集"落在只有 36 集的单季片上），
                // 再折就成了 S01E56 这种不存在的集号 —— 按文件名自己的集号保留。
                int keepSeason = real[real.Count - 1].Number;
                for (int k = 0; k < real.Count; k++)
                {
                    int st = (partStarts != null && k < partStarts.Count) ? partStarts[k] : 1;
                    if (fileEpisode >= st && fileEpisode <= st + real[k].Episodes - 1) { keepSeason = real[k].Number; break; }
                }
                season = keepSeason;
                episode = fileEpisode;
                how = "文件名写第 " + hintSeason + " 季，TMDB 只有 " + real.Count + " 季共 " + totalAll
                    + " 集（折算会超出），按文件名集号 " + fileEpisode + " 保留";
                return;
            }

            // ---- 2) 文件名没写季号
            if (real.Count == 1)
            {
                season = real[0].Number; episode = fileEpisode;
                how = "TMDB 只有一季";
                return;
            }
            int s4, e4;
            if (TryCumulative(real, partStarts, fileEpisode, out s4, out e4))
            {
                season = s4; episode = e4;
                how = "文件名没写季号，按累计集号归入第 " + s4 + " 季";
                return;
            }
            season = real[real.Count - 1].Number;
            episode = fileEpisode;
            how = "累计集号超出 TMDB 已知集数，落到最后一季";
        }

        static SeasonInfo FindSeason(List<SeasonInfo> real, int number)
        {
            for (int i = 0; i < real.Count; i++)
                if (real[i].Number == number) return real[i];
            return null;
        }

        /// <summary>
        /// 把"第 N 季第 x 集"折成从头累计的集号。
        /// TMDB 常把两个 cour 记成"一季 24 集"，这时按 N 等分推算每季集数（24÷2=12 → 第2季第3集 = 第15集）；
        /// 除不尽就退回"前面各季实际集数之和"。
        /// </summary>
        static int FlatEpisode(List<SeasonInfo> real, int hintSeason, int fileEpisode)
        {
            int total = 0;
            for (int i = 0; i < real.Count; i++) total += real[i].Episodes;

            if (hintSeason >= 2 && total > 0)
            {
                int per = total / hintSeason;
                if (per > 0 && per * hintSeason == total)
                    return per * (hintSeason - 1) + fileEpisode;
            }

            int before = 0;
            for (int i = 0; i < real.Count; i++)
                if (real[i].Number < hintSeason) before += real[i].Episodes;
            return before + fileEpisode;
        }

        static bool TryCumulative(List<SeasonInfo> real, List<int> partStarts, int fileEpisode, out int season, out int episode)
        {
            season = 0; episode = 0;
            if (!StartsOk(partStarts, real.Count)) partStarts = DefaultStarts(real);

            int totalAll = 0;
            for (int k = 0; k < real.Count; k++) totalAll += real[k].Episodes;
            if (fileEpisode < 1 || fileEpisode > totalAll) return false;   // 超出总集数，不算累计

            for (int i = 0; i < real.Count; i++)
            {
                int start = partStarts[i];
                int end = start + real[i].Episodes - 1;
                if (i == real.Count - 1) end = int.MaxValue;
                if (fileEpisode >= start && fileEpisode <= end)
                {
                    season = real[i].Number;
                    episode = fileEpisode - start + 1;
                    return true;
                }
            }
            return false;
        }
        /// <summary>起点表必须正好 n 个、从 1 开始、严格递增，否则视为不可用。</summary>
        static bool StartsOk(List<int> starts, int n)
        {
            if (starts == null || starts.Count != n || n <= 0) return false;
            if (starts[0] != 1) return false;
            for (int i = 1; i < n; i++) if (starts[i] <= starts[i - 1]) return false;
            return true;
        }

        static List<int> DefaultStarts(List<SeasonInfo> real)
        {
            List<int> starts = new List<int>();
            int acc = 1;
            for (int i = 0; i < real.Count; i++)
            {
                starts.Add(acc);
                acc += real[i].Episodes;
            }
            return starts;
        }

        // ------------------------------------------------------------ JSON 小工具

        public static string JsonFirstString(string json, string field, bool fromFirstResult)
        {
            if (string.IsNullOrEmpty(json)) return "";
            Match m = Regex.Match(json, "\"" + Regex.Escape(field) + "\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");
            if (!m.Success) return "";
            return Unescape(m.Groups[1].Value);
        }

        public static string JsonFirstInt(string json, string field, bool fromFirstResult)
        {
            if (string.IsNullOrEmpty(json)) return null;
            Match m = Regex.Match(json, "\"" + Regex.Escape(field) + "\"\\s*:\\s*(\\d+)");
            if (!m.Success) return null;
            return m.Groups[1].Value;
        }

        /// <summary>
        /// 只取"顶层"字段。TMDB 的节目 JSON 里 genres / created_by / last_episode_to_air
        /// 这些嵌套对象里也有 name，直接找第一个 name 会抓到类型名或人名。
        /// </summary>
        public static string JsonTopString(string json, string field)
        {
            if (string.IsNullOrEmpty(json)) return "";
            string pat = "\"" + Regex.Escape(field) + "\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"";
            MatchCollection ms = Regex.Matches(json, pat);
            for (int i = 0; i < ms.Count; i++)
            {
                if (DepthAt(json, ms[i].Index) == 1)
                    return Unescape(ms[i].Groups[1].Value);
            }
            // 顶层没有就退回第一个（搜索结果的数组元素里字段在深度 2，需要这个兜底）
            if (ms.Count > 0) return Unescape(ms[0].Groups[1].Value);
            return "";
        }

        /// <summary>算某个下标处的嵌套深度（{ 与 [ 都为 1 层，字符串内部不算）。</summary>
        static int DepthAt(string json, int index)
        {
            int depth = 0;
            bool inStr = false;
            for (int i = 0; i < index && i < json.Length; i++)
            {
                char ch = json[i];
                if (inStr)
                {
                    if (ch == '\\') { i++; continue; }
                    if (ch == '"') inStr = false;
                    continue;
                }
                if (ch == '"') { inStr = true; continue; }
                if (ch == '{' || ch == '[') depth++;
                else if (ch == '}' || ch == ']') depth--;
            }
            return depth;
        }

        static string Unescape(string s)
        {
            if (s == null) return "";
            return s.Replace("\\\"", "\"").Replace("\\/", "/").Replace("\\n", " ").Replace("\\t", " ")
                    .Replace("\\\\", "\\").Replace("\\u00a0", " ");
        }

        static string CleanQuery(string title)
        {
            string t = title;
            t = Regex.Replace(t, @"[\[\(（【][^\]\)）】]*[\]\)）】]", " ");
            t = Regex.Replace(t, @"(?<![A-Za-z0-9])S\d{1,2}E\d{1,4}(?![0-9])", " ", RegexOptions.IgnoreCase);
            t = Regex.Replace(t, @"第\s*\d{1,2}\s*[季期]", " ");
            t = Regex.Replace(t, @"[_\-\u00b7]+", " ");
            // 点号也当分隔符：Yuru.Camp.2018 → "Yuru Camp 2018"，
            // 否则会整串去搜，被名叫 "Camp" 的番抢走
            // 装饰性符号统一变空格（繁體标题里的「－」会让搜索对不上）
            t = Regex.Replace(t, @"[－—–~～・「」『』《》〈〉…、,，。！？!?：:；;（）()\[\]【】·．]+", " ");
            t = t.Replace('.', ' ');
            t = Regex.Replace(t, @"[\.\s\-_。、，,！!？?：:；;·・…]*(199\d|20[0-2]\d)\s*$", "");   // 去掉结尾年份（1990~2029），魔王2099 不动
            t = Regex.Replace(t, @"\s+", " ");
            return t.Trim();
        }

        public static string PickBestId(string json, string query)
        {
            string dummy;
            return PickBestId(json, query, out dummy);
        }

        public static string PickBestId(string json, string query, out string bestName)
        {
            return PickBestId(json, query, out bestName, 0);
        }

        public static string PickBestId(string json, string query, out string bestName, int yearHint)
        {
            return PickBestIds(new string[] { json }, query, out bestName, yearHint);
        }

        /// <summary>多份搜索结果（zh-CN 一份 + en-US 一份）合起来挑，避免中文库里根本没收录</summary>
        public static string PickBestIds(string[] jsons, string query, out string bestName, int yearHint)
        {
            bestName = "";
            if (jsons == null || jsons.Length == 0) return "";
            string json = jsons[0];
            if (string.IsNullOrEmpty(json)) return "";
            const string resultsKey = "\"results\"";
            int rk = json.IndexOf(resultsKey, StringComparison.Ordinal);
            if (rk < 0) return "";

            // 逐个结果对象打分：名字越像、有海报、投票数越高越优先
            List<string[]> objs = new List<string[]>();
            for (int gi = 0; gi < jsons.Length; gi++)
            {
                string gjson = jsons[gi];
                if (string.IsNullOrEmpty(gjson)) continue;
                int grk = gjson.IndexOf(resultsKey, StringComparison.Ordinal);
                if (grk < 0) continue;
            int i = grk;
            while (true)
            {
                int s = gjson.IndexOf('{', i);
                if (s < 0) break;
                int e = gjson.IndexOf('}', s);
                if (e < 0) break;
                string o = gjson.Substring(s, e - s + 1);
                string id = JsonFirstInt(o, "id", true);
                string name = JsonFirstString(o, "name", true);
                string orig = JsonFirstString(o, "original_name", true);
                string poster = JsonFirstString(o, "poster_path", true);
                string votes = JsonFirstInt(o, "vote_count", true);
                string firstAir = JsonFirstString(o, "first_air_date", true);
                string origLang = JsonFirstString(o, "original_language", true);
                if (firstAir == null) firstAir = JsonFirstString(o, "air_date", true);
                if (id != null && name != null)
                    objs.Add(new string[] { id, name, orig ?? "", poster ?? "", votes ?? "0", firstAir ?? "", origLang ?? "" });
                i = e + 1;
            }
            }
            if (objs.Count == 0) return "";

            string q = ChineseConverter.ToSimplified(Norm(query));
            string bestId = objs[0][0];
            double bestScore = -1;
            for (int k = 0; k < objs.Count; k++)
            {
                string[] o = objs[k];
                string n = ChineseConverter.ToSimplified(Norm(o[1]));
                string on = ChineseConverter.ToSimplified(Norm(o[2]));
                double score = 0;
                // 中文译名用词不同时，按"字重合比例"给分（辉夜…初吻不会结束 vs 永不结束的初吻）
                if (Regex.IsMatch(q, @"[\u4e00-\u9fff]") && Regex.IsMatch(n, @"[\u4e00-\u9fff]"))
                {
                    int shared = 0;
                    HashSet<char> qs = new HashSet<char>();
                    foreach (char ch in q) if (ch >= '\u4e00' && ch <= '\u9fff') qs.Add(ch);
                    foreach (char ch in n) if (qs.Contains(ch)) shared++;
                    double ratio = qs.Count == 0 ? 0 : (double)shared / qs.Count;
                    if (ratio >= 0.9) score += 90;
                    else if (ratio >= 0.75) score += 70;
                    else if (ratio >= 0.6) score += 45;
                }
                bool exact = (n == q);
                if (exact) score += 150;
                else if ((n.StartsWith(q) || q.StartsWith(n)))
                {
                    string extra = "";
                    if (n.StartsWith(q) && n.Length > q.Length) extra = n.Substring(q.Length);
                    // "overlord: blood genealogy" 这种「查询词 + 冒号副标题」不是同一部，降权
                    if (extra.Length > 0 && !char.IsLetter(extra[0])) score += 20;
                    else score += 60;
                }
                else if (n.Contains(q) || q.Contains(n)) score += 30;
                // 原名完全一致 = 强匹配（"NEW GAME!" 这种，避免被 "New Game! Animation" 抢走）
                if (on.Length > 0 && on == q) score += 100;
                else if (on.Length > 0 && (on.Contains(q) || q.Contains(on))) score += 25;
                if (o[3].Length > 0) score += 10;
                // 查询词是拉丁文（overlord / charlotte）时，有中文名的候选优先
                if (!Regex.IsMatch(q, @"[\u4e00-\u9fff]") && IsChineseTitle(o[1])) score += 30;
                double v = 0;
                if (double.TryParse(o[4], out v)) score += Math.Min(40, Math.Log10(v + 1) * 10);
                // 0 票 / 个位数票的多是 TMDB 上的空壳或重复条目，别让它抢走正主
                if (v <= 0) score -= 60;
                else if (v < 5) score -= 30;
                // 名字里带下划线（Death_Parade）这种不是 TMDB 正常写法，基本是乱填的条目
                if (o[1].IndexOf('_') >= 0) score -= 40;
                // 日文原产（anime）加分；0 票的英文空壳条目再压一档
                string ol = o.Length > 6 ? o[6] : "";
                if (ol == "ja") score += 35;
                else if (ol == "en" && v <= 0) score -= 20;
                if (yearHint > 0)
                {
                    Match dm = Regex.Match(o.Length > 5 ? o[5] : "", @"(19|20)\d{2}");
                    int showYear = 0;
                    if (dm.Success) int.TryParse(dm.Value, out showYear);
                    if (showYear > 0)
                    {
                        int diff = Math.Abs(showYear - yearHint);
                        if (exact && diff <= 5) diff = 0;   // 完全同名优先，年份差几岁不扣
                        if (diff == 0) score += 45;
                        else if (diff <= 1) score += 15;
                        else if (diff <= 3) score -= 20;
                        else score -= 60;
                    }
                }
                score -= k * 1.0;
                if (score > bestScore) { bestScore = score; bestId = o[0]; bestName = Unescape(o[1]); }
            }
            return bestId;
        }

        /// <summary>标题是不是"已经是中文名"：有汉字且不含日文假名。</summary>
        /// <summary>从 translations JSON 里挑中文译名（电影读 title，剧集读 name）。</summary>
        public static string PickFromTranslationsGeneric(string json)
        {
            if (string.IsNullOrEmpty(json)) return "";
            string[] prefs = new string[] { "CN", "TW", "HK", "SG" };
            foreach (string region in prefs)
            {
                Match m = Regex.Match(json,
                    "\"iso_3166_1\"\\s*:\\s*\"" + region + "\"[\\s\\S]{0,400}?\"(?:title|name)\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");
                if (m.Success)
                {
                    string v = Unescape(m.Groups[1].Value);
                    if (IsChineseTitle(v)) return v;
                }
            }
            Match any = Regex.Match(json,
                "\"iso_639_1\"\\s*:\\s*\"zh(?:-[A-Za-z]+)?\"[\\s\\S]{0,400}?\"(?:title|name)\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");
            if (any.Success)
            {
                string v = Unescape(any.Groups[1].Value);
                if (IsChineseTitle(v)) return v;
            }
            return "";
        }
        public static bool IsChineseTitle(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            bool cjk = false, kana = false;
            foreach (char ch in s)
            {
                if (ch >= '\u3041' && ch <= '\u3096') kana = true;
                else if (ch >= '\u30A1' && ch <= '\u30FA') kana = true;
                else if (ch >= '\u4E00' && ch <= '\u9FFF') cjk = true;
            }
            return cjk && !kana;
        }
        public static string PickFromTranslations(string json)
        {
            if (string.IsNullOrEmpty(json)) return "";

            // translations 里每条是 {"iso_3166_1":"TW","iso_639_1":"zh",...,"data":{"name":"..."}}
            // 这里按 iso_639_1 出现的位置切片，前后各取一段来找地区和译名（避免嵌套对象正则匹配不到）
            List<string[]> list = new List<string[]>();
            MatchCollection keys = Regex.Matches(json, "\"iso_639_1\"\\s*:\\s*\"(zh[^\"]*)\"");
            for (int i = 0; i < keys.Count; i++)
            {
                Match k = keys[i];
                int preStart = Math.Max(0, k.Index - 400);
                string pre = json.Substring(preStart, k.Index - preStart);
                MatchCollection regions = Regex.Matches(pre, "\"iso_3166_1\"\\s*:\\s*\"([A-Za-z]{2})\"");
                string region = regions.Count > 0 ? regions[regions.Count - 1].Groups[1].Value : "";

                int postLen = Math.Min(1500, json.Length - k.Index);
                string post = json.Substring(k.Index, postLen);
                string name = "";
                int di = post.IndexOf("\"data\"", StringComparison.Ordinal);
                string seg = di >= 0 ? post.Substring(di) : post;
                Match nm = Regex.Match(seg, "\"name\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");
                if (nm.Success) name = Unescape(nm.Groups[1].Value).Trim();
                if (name.Length == 0 || LooksLikeRomanized(name)) continue;
                list.Add(new string[] { k.Groups[1].Value, region, name });
            }
            if (list.Count == 0) return "";

            // 只用 TMDB 上写着的中文名，一个字都不改（不转繁简）
            if (PreferSimplified)
            {
                // 优先大陆/新加坡的简体译名
                for (int i = 0; i < list.Count; i++)
                    if (list[i][1].Equals("CN", StringComparison.OrdinalIgnoreCase) ||
                        list[i][1].Equals("SG", StringComparison.OrdinalIgnoreCase))
                        return list[i][2];
                // 没有简体译名：用已经是简体的那条
                for (int i = 0; i < list.Count; i++)
                    if (!ChineseConverter.HasTraditional(list[i][2])) return list[i][2];
                // 只有繁体：原样用，不转换
                return list[0][2];
            }

            // 优先繁体（TW/HK）
            for (int i = 0; i < list.Count; i++)
                if (list[i][1].Equals("TW", StringComparison.OrdinalIgnoreCase) ||
                    list[i][1].Equals("HK", StringComparison.OrdinalIgnoreCase))
                    return list[i][2];
            for (int i = 0; i < list.Count; i++)
                if (ChineseConverter.HasTraditional(list[i][2])) return list[i][2];
            return list[0][2];
        }
        static bool LooksLikeRomanized(string s)
        {
            int cjk = NamingEngine.CountCjk(s);
            return cjk == 0 && Regex.IsMatch(s, @"^[A-Za-z0-9\s\.\-,:'!?]+$");
        }

        public static string PickFromAlternative(string json)
        {
            if (string.IsNullOrEmpty(json)) return "";
            Match m = Regex.Match(json, "\"iso_3166_1\"\\s*:\\s*\"(TW|CN|HK|SG)\"[^{}]*?\"title\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");
            string order = PreferSimplified ? "CN|SG|TW|HK" : "TW|HK|CN|SG";
            string[] parts = order.Split('|');
            for (int i = 0; i < parts.Length; i++)
            {
                Match mm = Regex.Match(json, "\"iso_3166_1\"\\s*:\\s*\"" + parts[i] + "\"[^{}]*?\"title\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");
                if (mm.Success)
                {
                    string v = Unescape(mm.Groups[1].Value).Trim();
                    if (v.Length > 0 && NamingEngine.CountCjk(v) > 0) return v;
                }
            }
            return "";
        }

        /// <summary>比对季名用：去空格和标点、繁转简、小写。</summary>
        public static string NormNameForCompare(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            string t = s.ToLowerInvariant();
            t = Regex.Replace(t, @"[\s\.\-_~～:：,，!！?？;；、·…\[\]【】()（）《》""''\'/\\|｜]", "");
            try { t = ChineseConverter.ToSimplified(t); } catch { }
            return t;
        }

        /// <summary>取各季的名字（中文优先），用于"文件名里带季名"时定季。每部只做一次。</summary>
        public void EnsureSeasonNames(TmdbShow show)
        {
            if (show == null || string.IsNullOrEmpty(show.Id)) return;
            if (show.SeasonNamesTried) return;
            show.SeasonNamesTried = true;

            // 基础请求里已经带了（原语言）季名，先收进来
            for (int i = 0; i < show.Seasons.Count; i++)
            {
                SeasonInfo si = show.Seasons[i];
                if (si.Number <= 0 || string.IsNullOrEmpty(si.Name)) continue;
                if (!show.SeasonNamesByLang.ContainsKey(si.Number.ToString())) show.SeasonNamesByLang[si.Number.ToString()] = si.Name;
            }

            int real = 0;
            for (int i = 0; i < show.Seasons.Count; i++) if (show.Seasons[i].Number > 0 && show.Seasons[i].Episodes > 0) real++;
            if (real < 2) return;            // 只有一季就不必按季名认季

            // 节目详情里的季名往往是"第 N 季"这种通用名，
            // 真正的季标题在 /tv/{id}/season/{n} 里（例如"领主的养女"），逐个取
            int maxNum = 0;
            for (int i = 0; i < show.Seasons.Count; i++)
                if (show.Seasons[i].Number > 0 && show.Seasons[i].Number <= 8 && show.Seasons[i].Number > maxNum)
                    maxNum = show.Seasons[i].Number;

            string[] langs = { "zh-CN", "zh-TW" };
            for (int n = 1; n <= maxNum; n++)
            {
                for (int li = 0; li < langs.Length; li++)
                {
                    try
                    {
                        string json = WebGetPath("tv/" + show.Id + "/season/" + n + "?api_key=" + key + "&language=" + langs[li]);
                        if (string.IsNullOrEmpty(json)) continue;
                        string nm = JsonTopString(json, "name");
                        if (string.IsNullOrEmpty(nm)) continue;
                        if (IsGenericSeasonName(nm, n)) continue;
                        show.SeasonNamesByLang[n.ToString()] = nm;
                        break;      // 这一季拿到具体名字就够了
                    }
                    catch { }
                }
            }
        }
        /// <summary>"第 2 季" / "Season 2" / "Specials" 这种通用名不算季标题。</summary>
        static bool IsGenericSeasonName(string name, int num)
        {
            if (string.IsNullOrEmpty(name)) return true;
            string n = name.Trim();
            if (Regex.IsMatch(n, @"^第\s*\d+\s*[季期]$")) return true;
            if (Regex.IsMatch(n, @"^(season|series)\s*\d+$", RegexOptions.IgnoreCase)) return true;
            if (Regex.IsMatch(n, @"^(specials?|特别篇|特別篇)$", RegexOptions.IgnoreCase)) return true;
            if (n.Length <= 3) return true;
            return false;
        }

        static string Norm(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            string t = Regex.Replace(s.ToLowerInvariant(), @"[\s;:,.!?'""\-_/\\|·。，！？、；：（）()\[\]【】~～]", "");
            return t;
        }

        // ------------------------------------------------------------ HTTP

        public static void Throttle()
        {
            lock (Gate)
            {
                int wait = MinGapMs - (int)(DateTime.Now - LastRequest).TotalMilliseconds;
                if (wait > 0) Thread.Sleep(wait);
                LastRequest = DateTime.Now;
            }
        }

        /// <summary>按 path 依次尝试各个域名；哪个成功就把哪个记下来。</summary>
        /// <summary>Snm:集数,Snm:集数 → 用于离线库</summary>
        public static string SeasonsToString(TmdbShow s)
        {
            if (s == null || s.Seasons == null || s.Seasons.Count == 0) return "";
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < s.Seasons.Count; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(s.Seasons[i].Number).Append(':').Append(s.Seasons[i].Episodes);
            }
            return sb.ToString();
        }

        public static List<SeasonInfo> SeasonsFromString(string text)
        {
            List<SeasonInfo> list = new List<SeasonInfo>();
            if (string.IsNullOrEmpty(text)) return list;
            string[] parts = text.Split(',');
            for (int i = 0; i < parts.Length; i++)
            {
                string[] kv = parts[i].Split(':');
                if (kv.Length != 2) continue;
                int n, e;
                if (!int.TryParse(kv[0], out n)) continue;
                if (!int.TryParse(kv[1], out e)) continue;
                if (e <= 0) continue;
                list.Add(new SeasonInfo(n, e));
            }
            list.Sort(delegate (SeasonInfo a, SeasonInfo b) { return a.Number.CompareTo(b.Number); });
            return list;
        }

        /// <summary>把离线库条目还原成 TmdbShow（季集都在里面，不需要联网）。</summary>
        const char XSEP = '\u001F';
        const char XKV = '\u001E';

        /// <summary>把季名、分部起点等附加数据序列化成一行文本。</summary>
        public static string BuildExtra(TmdbShow show)
        {
            if (show == null) return "";
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            if (show.PartStartsTried)
                sb.Append("ps").Append(XKV).Append(string.Join(",", show.PartStarts)).Append(XSEP);
            if (show.EpisodeStartsTried)
                sb.Append("es").Append(XKV).Append(string.Join(",", show.EpisodeStarts)).Append(XSEP);
            if (show.SeasonNamesTried)
            {
                sb.Append("snm").Append(XKV).Append("1").Append(XSEP);
                foreach (KeyValuePair<string, string> kv in show.SeasonNamesByLang)
                {
                    if (string.IsNullOrEmpty(kv.Value)) continue;
                    sb.Append("sn").Append(XKV).Append(kv.Key).Append(XKV).Append(kv.Value.Replace(XSEP, ' ').Replace(XKV, ' ')).Append(XSEP);
                }
            }
            return sb.ToString();
        }

        /// <summary>从离线库把附加数据还原到 show（并标记 Tried，避免再次联网补）。</summary>
        public static void ApplyExtra(TmdbShow show, string extra)
        {
            if (show == null || string.IsNullOrEmpty(extra)) return;
            string[] parts = extra.Split(XSEP);
            for (int i = 0; i < parts.Length; i++)
            {
                if (parts[i].Length == 0) continue;
                string[] kv = parts[i].Split(XKV);
                if (kv.Length < 2) continue;
                if (kv[0] == "snm") { show.SeasonNamesTried = true; continue; }
                if (kv[0] == "ps")
                {
                    show.PartStarts.Clear();
                    foreach (string s in kv[1].Split(',')) { int n; if (int.TryParse(s, out n)) show.PartStarts.Add(n); }
                    show.PartStartsTried = true;
                }
                else if (kv[0] == "es")
                {
                    show.EpisodeStarts.Clear();
                    foreach (string s in kv[1].Split(',')) { int n; if (int.TryParse(s, out n)) show.EpisodeStarts.Add(n); }
                    show.EpisodeStartsTried = true;
                }
                else if (kv[0] == "sn" && kv.Length >= 3)
                {
                    show.SeasonNamesByLang[kv[1]] = kv[2];
                    show.SeasonNamesTried = true;
                }
            }
        }

        /// <summary>把附加数据写回离线库（下次同一条目直接复用）。</summary>
        public void SaveExtra(TmdbShow show)
        {
            if (show == null || string.IsNullOrEmpty(show.Id)) return;
            try { OfflineDb.PutExtra(show.Id, BuildExtra(show)); } catch (Exception) { }
            try { OfflineDb.PutById(show.Id, show.Name, show.NameSource, SeasonsToString(show)); } catch (Exception) { }
        }

        public static TmdbShow ShowFromOffline(OfflineEntry e)
        {
            if (e == null || string.IsNullOrEmpty(e.Name)) return null;
            List<SeasonInfo> seasons = SeasonsFromString(e.Seasons);
            if (seasons.Count == 0) return null;
            TmdbShow s = new TmdbShow();
            s.Id = e.Id;
            s.Name = e.Name;
            s.Seasons = seasons;
            s.NameSource = string.IsNullOrEmpty(e.Source) ? "离线库" : (e.Source + "·离线");
            try { ApplyExtra(s, e.Extra); } catch (Exception) { }
            return s;
        }

        public static string WebGetPath(string path)
        {
            System.Threading.Interlocked.Increment(ref NetQueries);
            string[] tryHosts;
            int start;
            lock (hostLock)
            {
                tryHosts = hosts.ToArray();
                start = hostIdx;
            }
            Exception last = null;
            for (int k = 0; k < tryHosts.Length; k++)
            {
                string h = tryHosts[(start + k) % tryHosts.Length];
                try
                {
                    string json = WebGet(h + path);
                    lock (hostLock)
                    {
                        for (int i = 0; i < hosts.Count; i++)
                            if (hosts[i] == h) { hostIdx = i; break; }
                    }
                    return json;
                }
                catch (Exception ex) { last = ex; }
            }
            throw last ?? new Exception("所有 API 域名都连不上");
        }

        public static string WebGet(string url)
        {
            try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; } catch { }
            Exception last = null;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                Throttle();
                string got = null;
                Exception err = null;
                Thread worker = new Thread(delegate ()
                {
                    try
                    {
                        using (WebClient wc = new WebClient())
                        {
                            wc.Encoding = Encoding.UTF8;
                            wc.Headers.Add("User-Agent", AppInfo.UserAgent);
                            got = wc.DownloadString(url);
                        }
                    }
                    catch (Exception e) { err = e; }
                });
                worker.IsBackground = true;
                worker.Start();
                if (!worker.Join(TimeoutMs))
                {
                    err = new TimeoutException("请求超过 6 秒未响应");
                }
                if (err == null && got != null)
                {
                    Interlocked.Exchange(ref ConsecutiveFailures, 0);
                    return got;
                }
                last = err;
                ConsecutiveFailures++;
                Thread.Sleep(300 * (attempt + 1));
            }
            throw last ?? new Exception("网络请求失败");
        }
    }
}
