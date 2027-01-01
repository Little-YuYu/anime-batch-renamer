using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace AnimeRenamer
{
    public static class AppInfo
    {
        public const string Version = "9.2.7.10-beta";
        public const string Title = "动漫批量重命名";
            public static bool Selftest = false;   // --selftest 时不自动扫描（自检构造窗体会去扫真实目录，拖慢/干扰计时）
        public const string UserAgent = "AnimeRenamer/9.2.7.10-beta";
    }

    public class NameOptions
    {
        public string ExtOverride;
        public string Template = "{title}.{se}{tags}.{group}";
        public int DefaultSeason = 0;
        public int EpWidth = 2;
        public bool ReorderTags = false;
        public bool DropContainerTag = true;
        public string TitleOverride;
        public bool ForceMovie;
        public int MovieYearOverride;
        public int SeasonOverride = 0;
        public int EpisodeOverride = 0;
        public bool IgnoreSeasonHint = false;
        public string FolderTitle;
        public string FolderGroup;
    }

    public class NameResult
    {
        public bool Ok;
        public string NewName;
        public string Reason;
        public string Title;
        public string Group;
        public int Season;
        public int Episode;
        public string EpSuffix = "";
        public int FileSeason;
        public int FileEpisode;
        public bool ExplicitSE;
        public bool AlreadyDone;
        public bool SeasonFromDefault;
        public bool IsCollection;
        public bool IsMovie;
        public int MovieYear;
        public string Remark = "";
        public string CollectionRange = "";
        public List<string> Tags = new List<string>();
    }

    public class Seg
    {
        public int Kind;          // 0 = text, 1 = group, 2 = tag, 3 = episode marker
        public string Text;
        public Seg(int kind, string text) { Kind = kind; Text = text; }
    }

    public class SeasonInfo
    {
        public int Number;
        public int Episodes;
        public string Name;
        public DateTime? AirDate;
        public SeasonInfo() { }
        public SeasonInfo(int number, int episodes) { Number = number; Episodes = episodes; }
    }

    /// <summary>命名引擎：把原始文件名拆成 标题 / 季 / 集 / 标签 / 组，再按模板拼回去。</summary>
    public static class NamingEngine
    {
        public static readonly string[] VideoExt = {
            ".mkv", ".mp4", ".avi", ".mov", ".m4v", ".ts", ".m2ts", ".wmv", ".flv", ".rmvb", ".rm",
            ".mpg", ".mpeg", ".webm", ".mts", ".m2t", ".tp", ".trp", ".f4v", ".mpe", ".mpv", ".vob",
            ".iso", ".asf", ".divx", ".ogm", ".3g2", ".mxf", ".wtv", ".dvr-ms", ".dat", ".amv",
            ".m1v", ".m2v", ".3gp", ".ogv", ".mka"
        };

        public static readonly string[] SubExt = {
            ".ass", ".srt", ".ssa", ".sub", ".idx", ".sup", ".vtt", ".mks", ".smi", ".sami", ".ttml", ".dfxp"
        };

        public static readonly string[] JunkExt = {
            ".rar", ".zip", ".7z", ".tar", ".gz", ".bz2", ".xz", ".001", ".002", ".003", ".torrent", ".nfo"
        };

        // 容器名标签：和扩展名重复时可省略
        public static readonly HashSet<string> ContainerTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "mkv", "mp4", "avi", "mov", "m4v", "ts", "m2ts", "webm", "wmv", "flv", "rmvb", "rm",
            "mpg", "mpeg", "mpeg2", "mka", "ogm", "3gp", "ogv"
        };

        // 规格词表（决定一个裸词是否算标签，而不是标题的一部分）
        public static readonly HashSet<string> SpecWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "bdrip","bd","bluray","blu-ray","webrip","web-dl","webdl","web","hdtv","dvdrip","tvrip","remux",
            "x264","x265","h264","h265","h.264","h.265","hevc","avc","av1","vp9","xvid","divx","mpeg2",
            "aac","flac","ac3","eac3","dts","dtshd","opus","truehd","atmos","pcm","alac","mp3",
            "10bit","8bit","hi10p","hdr","hdr10","sdr","dv","ma",
            "5.1","2.0","7.1",
            "srt","srtx2","srtx3","ass","ssa","sub","subs","vtt","pgs","sup",
            "chs","cht","gb","big5","jpn","eng","jp","en","sc","tc","chi","jap","multi","jpsc","jptc","jpsc+jptc","简日","繁日","简繁日","chs+cht",
            "cr","baha","b-global","bglobal","abema","netflix","nf","amzn","adn","disney","hidive",
            "unext","u-next","fod","tver","gyao","dmm","bandai","anione","ani-one",
            "chinese","japanese","english","dub","dubbed","subbed","cantonese","mandarin",
            "remaster","uncensored","censored",
            "1080p","720p","480p","2160p","4k","1080","720","480","2160",
            "1920x1080","1280x720","3840x2160","ma10p","ma10bit"
        };

        public static readonly string[] SpecWordsOrdered = { };

        /// <summary>地区词：既不是标题也不是标签，直接丢掉（例如 [国漫]）。</summary>
        public static readonly HashSet<string> RegionWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "国漫","日漫","美漫","韩漫","港漫","台漫","日剧","美剧","韩剧","港剧","台剧","国产","国创"
        };

        static readonly Regex ReSE = new Regex(@"(?<![A-Za-z0-9])S(\d{1,2})\s*E(\d{1,4})(v\d)?(?![0-9])", RegexOptions.IgnoreCase);
        static readonly Regex ReCNSeason = new Regex(@"第\s*(\d{1,2}|[一二三四五六七八九十]+)\s*[季期]");
        static readonly Regex ReSeasonEN = new Regex(@"(?<![A-Za-z0-9])(?:Season|S)\s*(\d{1,2})(?![0-9A-Za-z])", RegexOptions.IgnoreCase);
        static readonly Regex ReOrdinalSeason = new Regex(@"(?<![A-Za-z0-9])(\d{1,2})(?:st|nd|rd|th)\s*Season", RegexOptions.IgnoreCase);
        static readonly Regex ReRoman = new Regex(@"(?<![A-Za-z0-9])(XX|XIX|XVIII|XVII|XVI|XV|XIV|XIII|XII|XI|X|IX|VIII|VII|VI|V|IV|III|II)(?![A-Za-z0-9])");
        static readonly Regex ReCNEp = new Regex(@"第\s*(\d{1,4}|[一二三四五六七八九十百]+)\s*[话話集]");
        static readonly Regex ReDashEp = new Regex(@"(?:^|[\s_])[-–—]\s*(\d{1,4})(v\d)?(?![0-9])");
        static readonly Regex ReBareEp = new Regex(@"(?:^|[.\s_\[\(（【])(\d{1,4})(v\d)?(?=$|[.\s_\])）】])");
        static readonly Regex ReBracket = new Regex(@"[\[【(（]([^\]】)）]*)[\]】)）]");
        static readonly Regex RePromo = new Regex(@"新番|新番组|合集|完结|招募|招人|发布页|发布贴", RegexOptions.IgnoreCase);   // 组名不在这里剔，交给组名判定
        static readonly Regex ReDeco = new Regex(@"[★☆◆◇■□●○◎※♪♬✦✧]+");
        static readonly Regex ReIllegal = new Regex(@"[\\/:*?""<>|]");
        static readonly Regex ReTmdbTag = new Regex(@"(?<tok>[.\s_\-]?\{\s*tmdbid\s*[=:]\s*\d{1,9}\s*\})|(?<tok>[.\s_\-]?\{\s*tmdb[.\-_]?\d{1,9}\s*\})|(?<tok>[.\s_\-]?\(\s*tmdb(?:id)?[.\-_=:]?\s*\d{1,9}\s*\))|(?<tok>[.\s_\-]tmdbid\s*[=:]\s*\d{1,9})|(?<tok>[.\s_\-]tmdb[.\-_]?\d{1,9}(?=[.\s_\-]|$))");
        static readonly Regex ReSlashSplit = new Regex(@"[/｜]");   // 不拆 &：LoliHouse&VCB-Studio、3.I.G&CASO 要保持完整

        public static bool IsVideoFile(string path)
        {
            return InList(VideoExt, Path.GetExtension(path));
        }

        public static bool IsSubFile(string path)
        {
            return InList(SubExt, Path.GetExtension(path));
        }

        public static bool IsJunkFile(string path)
        {
            string e = Path.GetExtension(path);
            if (string.IsNullOrEmpty(e)) return false;
            string lower = e.ToLowerInvariant();
            for (int i = 0; i < JunkExt.Length; i++)
                if (JunkExt[i] == lower) return true;
            return Regex.IsMatch(lower, @"^\.\d{3}$");
        }

        static bool InList(string[] list, string ext)
        {
            if (string.IsNullOrEmpty(ext)) return false;
            string e = ext.ToLowerInvariant();
            for (int i = 0; i < list.Length; i++)
                if (list[i] == e) return true;
            return false;
        }

        /// <summary>忽略「标签顺序」和大小写后，两个文件名是否等价（AAC/AVC 互换不算改名）。</summary>
        public static bool SameNameIgnoringOrder(string a, string b)
        {
            if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
            string s1, e1, s2, e2;
            SplitName(a, out s1, out e1);
            SplitName(b, out s2, out e2);
            if (!string.Equals(e1, e2, StringComparison.OrdinalIgnoreCase)) return false;
            // 只允许「规格区」内部换序：片名、年份、季集号、组名都按位置逐项比。
            // 以前把整串分段排序再比，会出现 奇遇.2025 与 奇遇.2024 被判同名的问题。
            List<string> contentA = new List<string>();
            List<string> contentB = new List<string>();
            Dictionary<string, int> specA = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, int> specB = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (string seg in s1.Split('.'))
            {
                if (seg.Length == 0) continue;
                if (LooksLikeSpecContent(seg)) { specA[seg] = (specA.ContainsKey(seg) ? specA[seg] : 0) + 1; }
                else contentA.Add(seg);
            }
            foreach (string seg in s2.Split('.'))
            {
                if (seg.Length == 0) continue;
                if (LooksLikeSpecContent(seg)) { specB[seg] = (specB.ContainsKey(seg) ? specB[seg] : 0) + 1; }
                else contentB.Add(seg);
            }
            if (contentA.Count != contentB.Count) return false;
            for (int i = 0; i < contentA.Count; i++)
                if (!string.Equals(contentA[i], contentB[i], StringComparison.OrdinalIgnoreCase)) return false;
            if (specA.Count != specB.Count) return false;
            foreach (KeyValuePair<string, int> kv in specA)
            {
                int n;
                if (!specB.TryGetValue(kv.Key, out n) || n != kv.Value) return false;
            }
            return true;
        }
        public static void SplitName(string fileName, out string stem, out string ext)
        {
            stem = fileName;
            ext = "";
            int dot = fileName.LastIndexOf('.');
            if (dot > 0 && dot < fileName.Length - 1)
            {
                string candidate = fileName.Substring(dot);
                if (Regex.IsMatch(candidate, @"^\.[A-Za-z0-9]{1,6}$"))
                {
                    stem = fileName.Substring(0, dot);
                    ext = candidate;
                }
            }
        }

        // ---------------------------------------------------------------- 主流程

        public static NameResult Convert(string fileName, NameOptions opt)
        {
            if (opt == null) opt = new NameOptions();
            NameResult r = new NameResult();
            string stem, ext;
            SplitName(fileName, out stem, out ext);
            if (!string.IsNullOrEmpty(opt.ExtOverride) && opt.ExtOverride.Length > 1) ext = opt.ExtOverride;

            if (string.IsNullOrEmpty(stem)) { r.Reason = "文件名为空"; return r; }

            if (opt.ForceMovie)
            {
                MovieNaming.Tokens mt = MovieNaming.Parse(fileName);
                string movName = MovieNaming.Compose(mt, opt.TitleOverride, opt.MovieYearOverride);
                if (string.IsNullOrEmpty(movName) || movName.Length <= mt.Ext.Length + 1) { r.Reason = "没识别出片名"; return r; }
                r.IsMovie = true;
                int movYear = 0;
                if (opt.MovieYearOverride > 0) movYear = opt.MovieYearOverride;
                else int.TryParse(mt.Year, out movYear);
                r.MovieYear = movYear;
                r.Title = mt.Title;
                r.Group = mt.Group;
                r.Season = 0;
                r.Episode = 0;
                r.NewName = movName;
                r.Ok = true;
                return r;
            }

            // 相机/手机/无人机拍的素材（DJI_2026…、PYU_0059.MOV、._PYU_0060.MOV）不是番剧，别改名
            {
                bool appleDouble = fileName.StartsWith("._", StringComparison.Ordinal);
                string bare = Regex.Replace(Path.GetFileNameWithoutExtension(fileName), @"^\._", "");
                bool camPrefix = Regex.IsMatch(bare, @"(?i)^(dji|pyu|gopr|gx\d{2}|gh\d{2}|img|vid|pxl|dsc|mvi|mvimg|hdr|_mg|sony|canon|nikon)[_\- ]?\d");
                bool camStamp = Regex.IsMatch(bare, @"^[A-Za-z]{2,6}[_\-]\d{8,}")
                    || Regex.IsMatch(bare, @"(?i)^(p\d{7}|c\d{4}|gopr\d{4}|img[_\-]?\d{4}|dsc[_\-]?\d{4}|vid[_\-]?\d{4})$")
                    || Regex.IsMatch(bare, @"^\d{5,6}$");   // AVCHD 00001.MTS 这种
                if (appleDouble || camPrefix || camStamp)
                {
                    r.Reason = "相机/手机素材";
                    return r;
                }
            }

            // 电影/剧场版：先不动（以后专门做电影改名），别把 "Movie 29" 当集号
            {
                bool strongMovie = Regex.IsMatch(fileName, @"(?i)gekijouban|劇場版|剧场版|映画");
                bool weakMovie = Regex.IsMatch(fileName, @"(?i)\bmovie\b|电影|劇場|剧场");
                bool hasEpisode = Regex.IsMatch(fileName, @"(?i)(?<![A-Za-z0-9])S\d{1,2}E\d{1,4}(?![0-9])|第\s*\d{1,3}\s*[集话話]");
                if (strongMovie || (weakMovie && !hasEpisode))
                {
                    r.Reason = "电影/剧场版";
                    return r;
                }
            }

            // 变体后缀 v2 / v3：从主名里摘出来，最后贴回集号后面
            string version = "";
            Match vmatch = Regex.Match(stem, @"(?<![A-Za-z0-9])[Vv](\d{1,2})(?=$|[.\s_\[\]()（）【】])");
            if (vmatch.Success)
            {
                // 只把结尾/独立出现的 vN 当版本，且不能是 "V2" 这种季号
                int vi = vmatch.Index;
                string tail = stem.Substring(vi + vmatch.Length);
                if (Regex.IsMatch(tail, @"^[.\s_\-\[\]【】]*$"))
                {
                    version = "v" + vmatch.Groups[1].Value;
                    stem = (stem.Substring(0, vi) + " " + tail).Trim();
                }
            }

            // 0) 全角数字 ２０２０ → 半角，否则 int.Parse 会炸
            if (stem.IndexOfAny(new char[] { '０','１','２','３','４','５','６','７','８','９' }) >= 0)
            {
                char[] cs = stem.ToCharArray();
                for (int ci = 0; ci < cs.Length; ci++)
                    if (cs[ci] >= '０' && cs[ci] <= '９') cs[ci] = (char)('0' + (cs[ci] - '０'));
                stem = new string(cs);
            }

            // 0) 集号后面的"分集标题"（Hands.off...S01E02.Why.Are.You.Here.Aoba.1080p）删掉
            stem = StripEpisodeTitle(stem);

            // 0) 声道写法统一：AAC(5.1) / DDP(2.0) / OPUS 2.0 → AAC5.1 / DDP2.0 / OPUS2.0
            stem = Regex.Replace(stem, @"\(\s*(\d{1,2}\.\d)\s*\)", "$1");
            stem = Regex.Replace(stem, @"(?i)\b(opus|aac|ac3|eac3|dts|flac|ddp|dd|pcm)\s+(\d{1,2}\.\d)\b", "$1$2");

            // 1) 先认 SxxExx
            bool explicitSE = false;
            int fileSeason = -1, fileEpisode = -1;
            string epSuffix = "";
            string tailAfterSE = "";
            Match m = ReSE.Match(stem);
            if (m.Success)
            {
                fileSeason = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                fileEpisode = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
                if (!string.IsNullOrEmpty(m.Groups[3].Value)) epSuffix = m.Groups[3].Value;
                explicitSE = true;
                // SxxExx 之后的内容是"单集标题 + 规格"，不是剧名，单独处理
                tailAfterSE = stem.Substring(m.Index + m.Length);
                stem = stem.Substring(0, m.Index);
            }
            else
            {
                // 2) 中文集号
                Match me = ReCNEp.Match(stem);
                if (me.Success)
                {
                    fileEpisode = CnNumber(me.Groups[1].Value);
                    stem = (stem.Substring(0, me.Index) + " " + stem.Substring(me.Index + me.Length));
                }
                else
                {
                    // 3) "- 06" / "- 06v2"
                    Match md = ReDashEp.Match(stem);
                    if (md.Success)
                    {
                        fileEpisode = int.Parse(md.Groups[1].Value, CultureInfo.InvariantCulture);
                        if (!string.IsNullOrEmpty(md.Groups[2].Value)) epSuffix = md.Groups[2].Value;
                        stem = (stem.Substring(0, md.Index) + " " + stem.Substring(md.Index + md.Length));
                    }
                    else
                    {
                        // 4) 独立的数字段，取靠后的第一个合理值
                        MatchCollection cols = Regex.Matches(stem, @"(?:^|[.\s_\[\(（【])(\d{1,4})(v\d)?(?=$|[.\s_\])）】])");
                        int best = -1;
                        int bestLen = -1;
                        for (int i = 0; i < cols.Count; i++)
                        {
                            Match c = cols[i];
                            int val = int.Parse(c.Groups[1].Value, CultureInfo.InvariantCulture);
                            if (val < 1 || val > 999) continue;
                            if (val >= 1900 && val <= 2100) continue;
                            // 小数（DDP5.1 / AAC2.0 / 1.5）里的后一段不是集号
                            int leadIdx = c.Index;
                            if (stem[leadIdx] == '.' && leadIdx > 0 &&
                                (char.IsDigit(stem[leadIdx - 1]) || char.IsLetter(stem[leadIdx - 1]))) continue;
                            // 5.1 / 2.0 这类声道写法：数字后面紧跟 ".数字" 也不算集号
                            int afterIdx = c.Index + c.Length;
                            if (afterIdx + 1 < stem.Length && stem[afterIdx] == '.' && char.IsDigit(stem[afterIdx + 1])) continue;
                            int pos = c.Index + c.Length;
                            if (pos > bestLen) { bestLen = pos; best = i; }
                        }
                        if (best >= 0)
                        {
                            Match c = cols[best];
                            fileEpisode = int.Parse(c.Groups[1].Value, CultureInfo.InvariantCulture);
                            if (!string.IsNullOrEmpty(c.Groups[2].Value)) epSuffix = c.Groups[2].Value;
                            int cutFrom = c.Index;
                            int cutTo = c.Index + c.Length;
                            // 数字被括号包着（[3] / 【3】）时连括号一起去掉，避免残留 "]"
                            // 只有当整个括号里就这一个数字（[3] / 【3】）时，才连括号一起删
                            bool bracketOnly = cutFrom < stem.Length &&
                                (stem[cutFrom] == '[' || stem[cutFrom] == '【' || stem[cutFrom] == '(' || stem[cutFrom] == '（');
                            if (bracketOnly && cutTo < stem.Length &&
                                (stem[cutTo] == ']' || stem[cutTo] == '】' || stem[cutTo] == ')' || stem[cutTo] == '）'))
                                cutTo++;
                            stem = (stem.Substring(0, cutFrom) + " " + stem.Substring(cutTo));
                        }
                    }
                }
            }

            // 合集（01-13 / | 13-24 / 全10话 / [01-12 精校合集]）不编单集号
            bool collectionMode = false;
            string collectionRange = "";
            Match col = Regex.Match(stem, @"(?i)\|\s*(\d{1,3})\s*-\s*(\d{1,3})|\[\s*(\d{1,3})\s*-\s*(\d{1,3})[^\]]{0,12}(?:合集|精校|全|Fin)?\s*\]|全\s*(\d{1,3})\s*[话話]");
            if (col.Success && !explicitSE)
            {
                collectionMode = true;
                if (col.Groups[1].Success) collectionRange = col.Groups[1].Value + "-" + col.Groups[2].Value;
                else if (col.Groups[3].Success) collectionRange = col.Groups[3].Value + "-" + col.Groups[4].Value;
                else collectionRange = "全" + col.Groups[5].Value + "话";
                if (fileEpisode < 0) fileEpisode = 0;
            }

            if (fileEpisode < 0) { r.Reason = "没识别出集数"; return r; }

            // 季号提示：文件名里显式的 SxxExx 季号最优先
            int hint = 0;
            bool explicitSeasonHint = false;
            // 显式写了 S00 的（OVA/特别篇）就保留 S00，别并进 S01 撞名
            bool explicitZeroSeason = explicitSE && fileSeason == 0;
            if (explicitSE && fileSeason >= 0 && (fileSeason > 0 || explicitZeroSeason))
            {
                hint = fileSeason;
                explicitSeasonHint = true;
            }
            else
            {
                Match sh = ReCNSeason.Match(stem);
                if (!sh.Success) sh = ReOrdinalSeason.Match(stem);
                if (!sh.Success) sh = ReSeasonEN.Match(stem);
                if (!sh.Success) sh = ReRoman.Match(stem);
                if (sh.Success)
                {
                    int n = CnNumber(sh.Groups[1].Value);
                    if ((n <= 0 || n > 30) && sh.Groups[1].Value.Length > 0 && char.IsLetter(sh.Groups[1].Value[0]))
                        n = RomanToInt(sh.Groups[1].Value);
                    if (n > 0 && n <= 30)
                    {
                        hint = n;
                        explicitSeasonHint = true;
                        stem = (stem.Substring(0, sh.Index) + " " + stem.Substring(sh.Index + sh.Length));
                    }
                }

                // 兜底：结尾的独立数字，多半是"第 2 期"那种写法（冰劍的魔術師將要統一世界 2）
                if (hint == 0)
                {
                    MatchCollection nums = Regex.Matches(stem, @"(?<![A-Za-z0-9])(\d{1,2})(?![0-9])");
                    for (int k = nums.Count - 1; k >= 0; k--)
                    {
                        Match cm = nums[k];
                        int n2;
                        if (!int.TryParse(cm.Groups[1].Value, out n2)) continue;
                        if (n2 < 2 || n2 > 30) continue;
                        string rest = stem.Substring(cm.Index + cm.Length);
                        if (!OnlySpecsLeft(rest)) continue;
                        hint = n2;
                        explicitSeasonHint = true;
                        stem = stem.Substring(0, cm.Index) + stem.Substring(cm.Index + cm.Length);
                        break;
                    }
                }
            }

            // 2) 分词：括号 → 组/标签/标题，裸词 → 标签/标题

            string dotGroup = "";
            // 开头的 (组名) / （组名）：括号是普通字符，Tokenize 不认，这里先摘出来当组名
            string leadGroup = "";
            {
                Match lg = Regex.Match(stem, @"^\s*[\(（]\s*([^\(\)（）]{1,40}?)\s*[\)）]\s*");
                if (lg.Success)
                {
                    string inner = lg.Groups[1].Value.Trim();
                    bool isYear = Regex.IsMatch(inner, @"^(19|20)\d{2}$");
                    bool hasWord = Regex.IsMatch(inner, @"[A-Za-z\u4e00-\u9fff]");
                    if (!isYear && hasWord && !LooksLikeSpecContent(inner) && IsGroupLike(inner))
                    {
                        leadGroup = NormalizeGroup(inner);
                        stem = stem.Substring(lg.Length);
                    }
                }
            }
            List<Seg> segs = Tokenize(stem, ext, opt);
            string tailGroup = "";
            if (!string.IsNullOrEmpty(tailAfterSE))
            {
                // SxxExx 之后是"单集标题 + 规格"：单集标题丢掉，规格和组名留下
                // 结尾这种 "I.G&CASO"（大写字母开头、带点的连续段）当组名，别拆成 I / G&CASO
                Match dg = Regex.Match(tailAfterSE, @"(?<=[\._])([A-Z][A-Za-z0-9&]{0,10}(?:\.[A-Z][A-Za-z0-9&]{0,10}){1,4})\s*$");
                if (dg.Success && !LooksLikeSpecContent(dg.Groups[1].Value)
                    && !Regex.IsMatch(dg.Groups[1].Value, @"(?i)1080p|720p|2160p|WEB|DL|BDRIP|BLURAY|AVC|HEVC|x26[45]|AAC|AC3|DDP|EAC3|DTS|FLAC|OPUS|CHS|CHT|GB|BIG5|MP4|MKV"))
                {
                    dotGroup = dg.Groups[1].Value;
                    tailAfterSE = tailAfterSE.Substring(0, dg.Index).TrimEnd('.', '_', '-', ' ');
                }

                List<Seg> tailSegs = Tokenize(tailAfterSE, ext, opt, true);
                if (tailSegs.Count >= 2)
                {
                    Seg last = tailSegs[tailSegs.Count - 1];
                    if (last.Kind == 0 && tailSegs[tailSegs.Count - 2].Kind == 2 && IsGroupName(last.Text))
                    {
                        tailGroup = NormalizeGroup(last.Text);
                        tailSegs.RemoveAt(tailSegs.Count - 1);
                    }
                }
                for (int i = 0; i < tailSegs.Count; i++)
                {
                    if (tailSegs[i].Kind == 2) segs.Add(tailSegs[i]);
                    else if (tailSegs[i].Kind == 0) segs.Add(new Seg(2, tailSegs[i].Text));  // 认不出的尾巴也当标签，别丢
                }
            }

            string group = "";
            for (int i = 0; i < segs.Count; i++)
            {
                if (segs[i].Kind == 1) { group = NormalizeGroup(segs[i].Text); segs.RemoveAt(i); break; }
            }
            // 结尾的裸字幕组：紧跟在规格标签后面的纯 ASCII 词才算（...1080P.Baha.ANi）
            if (string.IsNullOrEmpty(group) && segs.Count >= 2)
            {
                Seg last = segs[segs.Count - 1];
                Seg prev = segs[segs.Count - 2];
                if (last.Kind == 0 && prev.Kind == 2 && IsGroupName(last.Text))
                {
                    group = NormalizeGroup(last.Text);
                    segs.RemoveAt(segs.Count - 1);
                }
            }
            if (string.IsNullOrEmpty(group) && !string.IsNullOrEmpty(leadGroup)) group = leadGroup;
            if (string.IsNullOrEmpty(group) && !string.IsNullOrEmpty(dotGroup)) group = NormalizeGroup(dotGroup);
            if (string.IsNullOrEmpty(group) && !string.IsNullOrEmpty(tailGroup))
                group = tailGroup;
            if (string.IsNullOrEmpty(group) && !string.IsNullOrEmpty(opt.FolderGroup))
                group = NormalizeGroup(opt.FolderGroup);

            List<string> tags = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            List<string> titleParts = new List<string>();
            for (int i = 0; i < segs.Count; i++)
            {
                Seg s = segs[i];
                if (s.Kind == 2) CollectTag(s.Text, tags, seen, ext, opt);
                else if (s.Kind == 0 && s.Text.Trim().Length > 0) titleParts.Add(s.Text.Trim());
            }

            if (opt.ReorderTags) tags = ReorderTags(tags);

            string title = PrepareTitle(string.Join(" ", titleParts.ToArray()));
            if (CountCjk(title) == 0 && !string.IsNullOrEmpty(opt.FolderTitle))
            {
                string ft = PrepareTitle(opt.FolderTitle);
                if (CountCjk(ft) > 0) title = ft;
            }
            // 只有【作品名】这种全角括号时，会被误判成组名，导致标题为空 → 换回来
            if ((string.IsNullOrEmpty(title) || !HasWordChar(title)) && !string.IsNullOrEmpty(group))
            {
                title = group;
                group = "";
            }
            if (string.IsNullOrEmpty(title) || !HasWordChar(title)) { r.Reason = "没识别出标题"; return r; }

            if (!string.IsNullOrEmpty(opt.TitleOverride))
            {
                // TMDB 名保持原样（不硬转点）：原来文件名用空格分隔就继续用空格，用点就继续用点，
                // 这样扫十次也都是同一个名字，不会来回改（二次改名）
                // 以 TMDB 片名为准：Tmdb 上怎么写就怎么用，含空格就保留空格（不转点、不拆词）
                string ov = CleanOverride(opt.TitleOverride).Trim();
                if (ov.Length > 0)
                {
                    title = ov;
                    // TMDB 的 zh-CN 字段有时被人填成繁体（無意間變成狗…），这里统一转简体
                    if (ChineseConverter.HasTraditional(title))
                    {
                        string simp = ChineseConverter.ToSimplified(title);
                        if (!string.IsNullOrEmpty(simp)) title = simp;
                    }
                }
            }

            // 标题里残留的半个括号（[s01e01] 被拆走后留下的 "["）
            title = Regex.Replace(title, @"\[\s*\]|【\s*】|\(\s*\)|（\s*）", " ").Trim();
            title = Regex.Replace(title, @"[\[【(（]\s*$", "").Trim();
            title = Regex.Replace(title, @"^\s*[\]】)）]", "").Trim();

            // 3) 季号
            int season = hint;
            bool fromDefault = false;
            if (opt.SeasonOverride > 0) season = opt.SeasonOverride;
            else if (season <= 0 && !explicitZeroSeason)
            {
                season = opt.DefaultSeason > 0 ? opt.DefaultSeason : 1;
                fromDefault = opt.DefaultSeason <= 0;
            }

            // 标题末尾的年份去掉：只认"真实年份"（1990 ~ 今年+1），避免把 魔王2099 这类作品名当成年份
            {
                Match ym = Regex.Match(title, @"^(?<base>.*?)[\.\s\-_。、，,！!？?：:；;·・…]*(?<y>(19|20)\d{2})\s*$");
                if (ym.Success)
                {
                    int yv;
                    if (int.TryParse(ym.Groups["y"].Value, out yv)
                        && yv >= 1990 && yv <= DateTime.Now.Year + 1
                        && ym.Groups["base"].Value.Trim().Length >= 2
                        && !Regex.IsMatch(title, @"(19|20)\d{2}\s*年版?\s*$"))
                        title = ym.Groups["base"].Value.TrimEnd('.', ' ', '。', '、');
                }
            }
            r.FileSeason = hint;
            r.FileEpisode = fileEpisode;
            r.ExplicitSE = explicitSE;
            r.Tags = tags;
            r.Group = group;
            r.Title = title;
            r.Season = season;
            r.Episode = fileEpisode;
            r.EpSuffix = epSuffix;
            r.SeasonFromDefault = fromDefault;
            if (opt.EpisodeOverride > 0) { r.Episode = opt.EpisodeOverride; r.EpSuffix = ""; }


            // 3.5) 标题末尾的括号内容当"备注"（如 (换OPED整活版=w=)），放到集号后面
            string remark = "";
            for (int ri = 0; ri < 3; ri++)
            {
                Match rm = Regex.Match(title, @"^(?<base>.*?)\.(?<rem>\([^()]{1,40}\))$");
                if (!rm.Success) break;
                string rem = rm.Groups["rem"].Value;
                string bare = rem.Trim('(', ')', ' ', '.');
                if (bare.Length == 0) break;
                if (Regex.IsMatch(bare, @"^(19|20)\d{2}$")) break;          // 年份不算备注
                if (LooksLikeSpecContent(bare)) break;                       // 规格不算备注
                // 只有像"备注"的才挪（整活版/无修/检索用…），中文别名之类留在标题里
                if (!Regex.IsMatch(bare, @"整活|换|換|备注|說明|说明|检索|檢索|无修|無修|修正|重制|重製|补|補|特典|预告|預告|版本|版=|w=|★")) break;
                remark = remark.Length == 0 ? rem : rem + "." + remark;
                title = rm.Groups["base"].Value;
            }
            r.Remark = remark;

            // 剩下的括号是别名：去掉括号并进标题（藥師少女的獨語 (藥屋少女的呢喃) → 藥師少女的獨語.藥屋少女的呢喃）
            for (int ui = 0; ui < 3; ui++)
            {
                Match um = Regex.Match(title, @"^(?<base>.*?)\.\((?<alias>[^()]{1,40})\)$");
                if (!um.Success) break;
                string alias = um.Groups["alias"].Value.Trim();
                if (alias.Length == 0) break;
                if (Regex.IsMatch(alias, @"^(19|20)\d{2}$")) break;
                if (LooksLikeSpecContent(alias)) break;
                title = um.Groups["base"].Value + "." + alias;
            }
            // 宣传标记（★10月新番★ 之类）不进标题
            title = Regex.Replace(title, @"★[^★\.\[]{0,12}(新番|新番组|新番組)[^★\.\[]{0,12}★?", "");
            title = Regex.Replace(title, @"^[\.\s\-_]+|[\.\s\-_]+$", "");

            // 4) 套模板
            r.IsCollection = collectionMode;
            r.CollectionRange = collectionRange;
            string se = collectionMode ? "" : BuildSE(r.Season, r.Episode, opt.EpWidth, version + epSuffix);
            if (!string.IsNullOrEmpty(remark)) se = se.Length > 0 ? se + "." + remark : remark;
            // 集号之后才出现的"纯文字标签"基本都是分集标题（[Yosuga no Sora In Solitude]），丢掉
            {
                Match epm = Regex.Match(stem, @"(?i)(?<![A-Za-z0-9])S\d{1,2}\s*[Ee]\d{1,3}(?![0-9])");
                int epIdx = epm.Success ? epm.Index : -1;
                if (epIdx < 0)
                {
                    Match nm2 = Regex.Match(stem, @"\s-\s\d{1,4}(?![0-9])");
                    if (nm2.Success) epIdx = nm2.Index;
                }
                if (epIdx > 0)
                {
                    for (int ti = tags.Count - 1; ti >= 0; ti--)
                    {
                        string tg = tags[ti];
                        string probe = tg.Replace('.', ' ');
                        int at = stem.IndexOf(probe, StringComparison.OrdinalIgnoreCase);
                        if (at < 0) at = stem.IndexOf(tg, StringComparison.OrdinalIgnoreCase);
                        if (at <= epIdx) continue;
                        if (LooksLikeSpecContent(tg) || IsStrongSpec(tg)) continue;
                        if (Regex.IsMatch(tg, @"^\d{1,4}(\.\d)?$")) continue;
                        tags.RemoveAt(ti);
                    }
                }
            }

            string tagText = tags.Count > 0 ? "." + string.Join(".", tags.ToArray()) : "";
            string name = opt.Template;
            if (!name.Contains("{title}")) name = "{title}." + name;
            name = name.Replace("{title}", title);
            name = name.Replace("{season}", r.Season.ToString("00", CultureInfo.InvariantCulture));
            name = name.Replace("{episode}", r.Episode.ToString(CultureInfo.InvariantCulture));
            name = name.Replace("{se}", se);
            name = name.Replace("{tags}", tagText);
            name = name.Replace("{group}", string.IsNullOrEmpty(group) ? "" : "." + group);
            name = name.Replace("{ext}", ext);

            name = Sanitize(name);
            if (string.IsNullOrEmpty(name)) { r.Reason = "新文件名为空"; return r; }
            if (name.Length > 240) { r.Reason = "新文件名过长（>240字符）"; return r; }
            r.NewName = name + ext;
            r.Ok = true;
            return r;
        }

        /// <summary>去掉紧跟集号的分集标题（不是规格词的那一段英文/日文）。</summary>
        /// <summary>把集号后面"纯文字"的方括号整块挖掉（分集标题），规格/组名/语言括号保留。</summary>
        static string StripTextBrackets(string tail)
        {
            if (string.IsNullOrEmpty(tail)) return tail;
            StringBuilder outp = new StringBuilder();
            int last = 0;
            foreach (Match bm in ReBracket.Matches(tail))
            {
                string c = bm.Groups[1].Value.Trim();
                bool keep = true;
                if (c.Length > 0)
                {
                    if (Regex.IsMatch(c, @"^\d{1,4}(v\d)?$|^\d{1,3}\s*-\s*\d{1,3}(v\d)?$")) keep = true;
                    else if (RePromo.IsMatch(c) || IsRegionOnly(c)) keep = true;
                    else
                    {
                        bool hasSpec = Regex.IsMatch(c, @"(?i)1080p|720p|2160p|480p|WEB-?DL|WEBRip|BDRip|BluRay|AVC|HEVC|x26[45]|AAC|AC3|DDP|EAC3|FLAC|OPUS|简|繁|字幕|内封|内嵌|CHS|CHT|GB|BIG5|MKV|MP4|UNCENSORED|MULTi|Dual|MSubs");
                        bool groupish = Regex.IsMatch(c, @"组|社|部|工作室|同好会|字幕|压制|汉化|&|·") || IsGroupLike(c) == false && false;
                        if (hasSpec || groupish) keep = true;
                        else keep = false;   // 纯文字 → 分集标题，丢掉
                    }
                }
                if (!keep) continue;
                outp.Append(tail.Substring(last, bm.Index - last)).Append(bm.Value);
                last = bm.Index + bm.Length;
            }
            outp.Append(tail.Substring(last));
            return outp.ToString();
        }
        /// <summary>集号之后的尾巴里，纯文字括号是分集标题，连后面一起截掉。</summary>
        static string StripTitleBrackets(string tail)
        {
            if (string.IsNullOrEmpty(tail)) return tail;
            foreach (Match bm in ReBracket.Matches(tail))
            {
                string c = bm.Groups[1].Value.Trim();
                if (c.Length == 0) continue;
                if (RePromo.IsMatch(c) || IsRegionOnly(c)) continue;
                if (Regex.IsMatch(c, @"^\d{1,4}(v\d)?$|^\d{1,3}\s*-\s*\d{1,3}(v\d)?$")) continue;
                if (Regex.IsMatch(c, @"(?i)1080p|720p|2160p|480p|WEB-?DL|WEBRip|BDRip|AVC|HEVC|x26[45]|AAC|DDP|FLAC|简|繁|字幕|内封|内嵌|CHS|CHT|GB|BIG5|MKV|MP4|UNCENSORED|MULTi|Dual")) continue;
                if (LooksLikeSpecContent(c)) continue;
                if (IsGroupLike(c)) continue;
                return tail.Substring(0, bm.Index);
            }
            return tail;
        }
        static string StripEpisodeTitle(string stem)
        {
            int after = -1;
            Match em = Regex.Match(stem, @"(?i)(?<![A-Za-z0-9])S\d{1,2}\s*[Ee]\d{1,3}(?![0-9])");
            if (em.Success) after = em.Index + em.Length;
            else
            {
                Match em2 = Regex.Match(stem, @"\s-\s(\d{1,4})(?![0-9])");
                if (!em2.Success) return stem;
                after = em2.Index + em2.Length;
            }
            if (after < 0 || after >= stem.Length) return stem;

            int i = after;
            int removedStart = -1, removedEnd = -1;
            int removedSegs = 0;
            while (i < stem.Length && removedSegs < 8)
            {
                while (i < stem.Length && (stem[i] == '.' || stem[i] == ' ' || stem[i] == '_' || stem[i] == '-')) i++;
                if (i >= stem.Length) break;
                int start = i;
                while (i < stem.Length && stem[i] != '.' && stem[i] != ' ' && stem[i] != '_') i++;
                string w = stem.Substring(start, i - start).Trim('[', ']', '(', ')', '【', '】');
                if (w.Length == 0) continue;
                if (Regex.IsMatch(w, @"^\d{1,4}(v\d)?$")) break;                            // 又一个数字，停止
                if (LooksLikeSpecContent(w) || IsStrongSpec(w)) break;    // 碰到规格词，停止
                if (!Regex.IsMatch(w, @"^[A-Za-z0-9'!&,:;~\-]+$")) break;                   // 含中文等，停止
                if (removedStart < 0) removedStart = start;
                removedEnd = i;
                removedSegs++;
            }
            if (removedStart < 0 || removedEnd <= removedStart) return stem;
            // 连前面的点一起删
            while (removedStart > 0 && (stem[removedStart - 1] == '.' || stem[removedStart - 1] == ' ')) removedStart--;
            return stem.Substring(0, removedStart) + stem.Substring(removedEnd);
        }
        static string BuildSE(int season, int ep, int width, string suffix)
        {
            if (width < 1) width = 1;
            if (width > 4) width = 4;
            return "S" + season.ToString("00", CultureInfo.InvariantCulture) +
                   "E" + ep.ToString().PadLeft(width, '0') + (suffix ?? "");
        }

        // ---------------------------------------------------------------- 分词

        public static List<Seg> Tokenize(string stem, string ext, NameOptions opt, bool afterEpisode = false)
        {
            List<Seg> segs = new List<Seg>();
            List<string> brackets = new List<string>();
            List<int> kinds = new List<int>();      // 0 = 内联标题, 1 = 组, 2 = 标签, 3 = 丢弃
            List<bool> fullWidth = new List<bool>();   // true = 原文件名用的是【】
            System.Text.StringBuilder work = new System.Text.StringBuilder();
            int pos = 0;

            // 集号出现的位置：这之后的纯文字括号基本都是"分集标题"（[Yosuga no Sora In Solitude…]）
            int epPos = -1;
            {
                Match seM = Regex.Match(stem, @"(?i)(?<![A-Za-z0-9])S\d{1,2}\s*[Ee]\d{1,3}(?![0-9])");
                if (seM.Success) epPos = seM.Index;
                else
                {
                    Match nM = Regex.Match(stem, @"\s-\s\d{1,4}(?![0-9])");
                    if (nM.Success) epPos = nM.Index;
                }
            }

            foreach (Match m in ReBracket.Matches(stem))
            {
                if (m.Index > pos) work.Append(stem.Substring(pos, m.Index - pos));
                pos = m.Index + m.Length;
                string content = m.Groups[1].Value.Trim();
                int kind;
                if (content.Length == 0 || RePromo.IsMatch(content)) kind = 3;
                else if (IsRegionOnly(content)) kind = 3;
                else if (Regex.IsMatch(content, @"^[0-9A-Fa-f]{8}$")) kind = 3;   // (DA6AEAFE) 这种校验码
            else if (Regex.IsMatch(content, @"^\d{1,4}(v\d)?$|^\d{1,3}\s*-\s*\d{1,3}(v\d)?$")) kind = 3;   // [01] / [182] / [18-19] 这种就是集号区间，别进标题
            else if (Regex.IsMatch(content, @"^(19|20)\d{2}$")) kind = 3;   // (2015) 这种年份直接丢
                else if (afterEpisode)
                {
                    // 集号之后：带规格/语言/组名特征的当标签，纯文字的当分集标题丢掉
                    bool specish = LooksLikeSpecContent(content) || Regex.IsMatch(content, @"(?i)1080p|720p|2160p|480p|WEB-?DL|WEBRip|BDRip|BluRay|AVC|HEVC|x26[45]|AAC|AC3|DDP|EAC3|FLAC|OPUS|简|繁|字幕|内封|内嵌|CHS|CHT|GB|BIG5|MKV|MP4|UNCENSORED|MULTi|Dual|MSubs|CR|AMZN|NF|ABEMA|Baha|BILI|IQ|OV|DSNP|HIDIVE|TVRip|HDTV");
                    bool groupish2 = Regex.IsMatch(content, @"组|社|部|工作室|同好会|字幕|压制|汉化|&|·");
                    kind = (specish || groupish2) ? 2 : 3;
                }
                // 组名要排在"规格"之前判断：否则【极影字幕·毁片党】会被当成字幕标签
                else if (brackets.Count == 0 && work.ToString().Trim().Length == 0 && IsGroupLike(content)) kind = 1;   // 组名只认第一个方括号
                // 集号之后的纯文字括号 = 分集标题，直接丢（要排在规格判定之前）
                else if (epPos >= 0 && m.Index > epPos && !Regex.IsMatch(content, @"(?i)1080p|720p|2160p|480p|WEB-?DL|WEBRip|BDRip|AVC|HEVC|x26[45]|AAC|DDP|FLAC|简|繁|字幕|内封|内嵌|CHS|CHT|GB|BIG5|MKV|MP4")) kind = 3;

                else if (LooksLikeSpecContent(content)) kind = 2;
                else kind = 0;
                int idx = brackets.Count;
                brackets.Add(content);
                kinds.Add(kind);
                fullWidth.Add(m.Value.Length > 0 && m.Value[0] == '【');
                if (kind == 1 || kind == 2) work.Append(" \u0001").Append(idx).Append("\u0002 ");
                else if (kind == 0) work.Append('\u0003').Append(idx).Append('\u0003');
                else work.Append(' ');
            }
            if (pos < stem.Length) work.Append(stem.Substring(pos));

            string workStr = work.ToString();
            workStr = Regex.Replace(workStr,
                @"(?i)\b(ddp|dd|aac|ac3|eac3|dts|flac|opus|pcm)(\d)\.(\d)\b",
                "$1$2\u0005$3");
            string[] chunks = Regex.Split(workStr, @"[.\s_]+");
            for (int i = 0; i < chunks.Length; i++)
            {
                string c = chunks[i].Trim();
                if (c.Length == 0) continue;
                EmitChunk(segs, c, brackets, kinds, fullWidth, ext, opt);
            }
            return segs;
        }

        static void EmitChunk(List<Seg> segs, string chunk, List<string> brackets, List<int> kinds, List<bool> fullWidth, string ext, NameOptions opt)
        {
            System.Text.StringBuilder buf = new System.Text.StringBuilder();
            int i = 0;
            while (i < chunk.Length)
            {
                int m1 = chunk.IndexOf('\u0001', i);
                int m3 = chunk.IndexOf('\u0003', i);
                int nxt = -1;
                bool inline = false;
                if (m1 >= 0 && (m3 < 0 || m1 < m3)) { nxt = m1; inline = false; }
                else if (m3 >= 0) { nxt = m3; inline = true; }
                if (nxt < 0) { buf.Append(chunk.Substring(i)); break; }
                if (nxt > i) buf.Append(chunk.Substring(i, nxt - i));
                char close = inline ? '\u0003' : '\u0002';
                int end = chunk.IndexOf(close, nxt + 1);
                if (end < 0) { buf.Append(chunk.Substring(nxt)); break; }
                int idx = int.Parse(chunk.Substring(nxt + 1, end - nxt - 1), CultureInfo.InvariantCulture);
                string content = brackets[idx];
                if (kinds[idx] == 0)
                {
                    // 括号内容不是规格词 → 属于标题：
                    //   原文件名用的 [ ]（结构括号）→ 去掉括号，内容变成独立标题片段
                    //   原文件名用的 【 】（作品名本身带括号）→ 原样保留
                    if (fullWidth[idx]) buf.Append('【').Append(content).Append('】');
                    else buf.Append(' ').Append(content).Append(' ');
                }
                else
                {
                    if (buf.Length > 0) { AddWordSeg(segs, buf.ToString(), ext, opt); buf.Length = 0; }
                    segs.Add(new Seg(kinds[idx] == 1 ? 1 : 2, content));
                }
                i = end + 1;
            }
            if (buf.Length > 0) AddWordSeg(segs, buf.ToString(), ext, opt);
        }

        static void AddWordSeg(List<Seg> segs, string w, string ext, NameOptions opt)
        {
            string[] parts = ReSlashSplit.Split(w);
            for (int k = 0; k < parts.Length; k++)
            {
                string q = parts[k].Trim();
                if (q.Length == 0) continue;
                if (LooksLikeSpecContent(q)) segs.Add(new Seg(2, q));
                else if (Regex.IsMatch(q, @"^\d{1,2}$") && segs.Count > 0 && segs[segs.Count - 1].Kind == 2)
                    segs.Add(new Seg(2, q));   // 紧跟在规格后面的小数字：FLAC_3 的 3，属于规格
                else segs.Add(new Seg(0, q));
            }
        }
        static bool IsGroupLike(string content)
        {
            if (content.Length == 0 || content.Length > 40) return false;
            if (RePromo.IsMatch(content)) return false;
            // 纯字幕说明（简繁内封 / 简日双语 …）不算组名
            if (IsSubtitleOnly(content)) return false;
            // 带「组/社/部/工作室/同好会/字幕/压制/汉化」或「·」「&」的，当组名（如 极影字幕·毁片党）
            bool groupish = Regex.IsMatch(content, @"组|社|部|工作室|同好会|字幕|压制|压片|汉化|漢化|发布|發布|&|·|×");
            if (!groupish && LooksLikeSpecContent(content)) return false;
            return true;
        }

        /// <summary>整段只是字幕语言说明（简繁内封 / 简日双语 / 中字 …）。</summary>
        static bool IsSubtitleOnly(string content)
        {
            if (content.Length == 0 || content.Length > 12) return false;
            if (!Regex.IsMatch(content, @"字幕|内封|内嵌|双语|中字|双字|简繁|简日|繁日|简体|繁体")) return false;
            // 除了这些字之外不许有别的内容
            return Regex.IsMatch(content, @"^(简|繁|日|中|英|韩|双|内|嵌|封|外|挂|字|幕|语|文|体|版|\s|/|＋|\+|·)*$");
        }

        static bool OnlySpecsLeft(string s)
        {
            if (string.IsNullOrEmpty(s)) return true;
            string x = ReBracket.Replace(s, " ");
            string[] parts = Regex.Split(x, @"[.\s_\-]+");
            for (int i = 0; i < parts.Length; i++)
            {
                string q = parts[i].Trim();
                if (q.Length == 0) continue;
                if (!LooksLikeSpecContent(q)) return false;
            }
            return true;
        }

        /// <summary>像不像一个字幕组名（纯 ASCII、不含空格的短词）。</summary>
        public static bool IsGroupName(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            string t = s.Trim();
            if (t.Length == 0 || t.Length > 24) return false;
            if (!Regex.IsMatch(t, @"^[A-Za-z][A-Za-z0-9\-_.&']*$")) return false;
            if (LooksLikeSpecContent(t)) return false;
            return true;
        }

        /// <summary>判断一段文字是不是"规格/标签"而不是标题。</summary>
        public static bool LooksLikeSpecContent(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            string t = s.Trim();
            if (t.Length == 0) return false;
            if (Regex.IsMatch(t, @"^\d{3,4}\s*[pPiI]$")) return true;
            if (Regex.IsMatch(t, @"^\d{3,4}\s*[xX×]\s*\d{3,4}$")) return true;
            if (Regex.IsMatch(t, @"^\d{1,2}\s*bit$", RegexOptions.IgnoreCase)) return true;
            if (Regex.IsMatch(t, @"^\d+(\.\d+)?\s*ch$", RegexOptions.IgnoreCase)) return true;
            if (Regex.IsMatch(t, @"^hi10p$", RegexOptions.IgnoreCase)) return true;
            // 音频：AAC2.0 / DDP5.1 / AC3 这种带声道的写法
            if (Regex.IsMatch(t, @"^(aac|ac3|eac3|dtshd|dts|flac|opus|mp3|truehd|atmos|pcm|alac|ddp|dd|vorbis)(\d(\.\d)?)?$", RegexOptions.IgnoreCase)) return true;
            // 带点/横线连写的音轨：DTS-HD.MA.5.1 / TrueHD.7.1.Atmos / DTS-HD
            if (Regex.IsMatch(t, @"^(dts|truehd|ddp|dd|aac|ac3|eac3|flac|opus|mp3|atmos|pcm|alac|vorbis)([-.][a-z0-9]+)*(\.\d(\.\d)?)*$", RegexOptions.IgnoreCase)) return true;
            // 编码 + 组名后缀：H.264-VARYG / x265-ABC
            if (Regex.IsMatch(t, @"^(h\.?26[45]|x26[45]|hevc|avc)([-.][A-Za-z0-9]{2,12})?$", RegexOptions.IgnoreCase)) return true;
            // 音轨/版本类标记：Dub / Unedited / Uncensored / Silent
            if (Regex.IsMatch(t, @"^(dub|dubbed|unedited|uncensored|silent|multi|multisub|dual)$", RegexOptions.IgnoreCase)) return true;
            if (Regex.IsMatch(t, @"^S\d{1,2}$")) return false;      // S2 是季号，不是标签
            // 中文/日文字幕说明：简繁内封 / 简繁日内封字幕 / 简日双语 / 中字
            if (t.Length <= 16 && Regex.IsMatch(t, @"字幕|内封|内嵌|简繁|简体|繁体|简日|繁日|中日|双语|中字|双字|生肉|熟肉")) return true;

            string[] toks = Regex.Split(t.ToLowerInvariant(), @"[\s_/&\[\]()（）|｜]+");
            bool any = false;
            int strong = 0, unknown = 0;
            for (int i = 0; i < toks.Length; i++)
            {
                string q = toks[i].Trim('.', '-', '_').Trim();
                if (q.Length == 0) continue;
                if (IsSpecWord(q)) { any = true; if (IsStrongSpec(q)) strong++; continue; }

                // 连写的规格词：HEVC-10bit / H.264-FLAC 这种，按 - 拆开每段都得是规格词
                if (q.IndexOf('-') > 0)
                {
                    string[] parts = q.Split('-');
                    bool allSpec = true;
                    for (int k = 0; k < parts.Length; k++)
                    {
                        string pp = parts[k].Trim('.', '_');
                        if (pp.Length == 0) continue;
                        if (!IsSpecWord(pp)) { allSpec = false; break; }
                    }
                    if (allSpec) { any = true; continue; }
                }
                unknown++;       // 不是规格词，先记下来
            }
            // 未知词容忍：括号里有足够多的"硬规格"词时，个别怪词（B-Intl / Veryslow 之类）也放行
            if (any && strong >= 3) return true;
            return any && unknown == 0;
        }

        /// <summary>硬规格词：画质/编码/音频/位深/容器，出现 3 个以上就足以判定整段是规格。</summary>
        /// <summary>整段括号只是地区词（如 [国漫]）。</summary>
        static bool IsRegionOnly(string s)
        {
            string t = s.Trim().Trim('[', ']', '【', '】', '(', ')');
            if (t.Length == 0 || t.Length > 6) return false;
            if (RegionWords.Contains(t)) return true;
            // 国漫 / 国产动画 这类组合
            if (Regex.IsMatch(t, @"^(国漫|日漫|美漫|韩漫|港漫|台漫)$")) return true;
            return false;
        }

        static bool IsStrongSpec(string q)
        {
            if (Regex.IsMatch(q, @"^\d{3,4}[pi]$|^\d{3,4}x\d{3,4}$|^\d{1,2}bit$|^hi10p$")) return true;
            if (Regex.IsMatch(q, @"^(aac|ac3|eac3|dts|dtshd|flac|opus|mp3|truehd|atmos|pcm|alac|ddp|dd)\d?(\.\d)?$")) return true;
            if (Regex.IsMatch(q, @"^(x26[45]|h\.?26[45]|hevc|avc|av1|vp9|mpeg2|xvid|divx)$")) return true;
            if (Regex.IsMatch(q, @"^(mkv|mp4|avi|ts|m2ts)$")) return true;
            return false;
        }

        static bool IsSpecWord(string q)
        {
            if (q.Length == 0) return false;
            if (SpecWords.Contains(q) || ContainerTags.Contains(q)) return true;
            // 数字+单位的小组合，例如 "10bit" "8bit" "2ch"
            if (Regex.IsMatch(q, @"^\d{1,2}bit$")) return true;
            // 字幕条数写法：ASSx2 / SRT×2 / CHSx2 / 字幕x2
            if (Regex.IsMatch(q, @"^[a-z]{2,6}[x×]\d{1,2}$")) return true;
            if (Regex.IsMatch(q, @"^\d{1,2}[x×][a-z]{2,6}$")) return true;
            if (Regex.IsMatch(q, @"^字幕[x×]\d{1,2}$")) return true;
            return false;
        }

        /// <summary>
        /// 去掉中文标题后面的英文/罗马数字别名。例：
        /// "沧元图 The Demon Hunter Ⅲ 2026" → "沧元图 2026"
        /// 只有前面已经有中文时才动手；整段都是英文的标题不受影响。
        /// </summary>
        public static string StripTrailingLatinAlias(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            string[] parts = Regex.Split(s.Trim(), @"\s+");
            if (parts.Length < 2) return s;

            bool hasCjk = false;
            for (int i = 0; i < parts.Length; i++)
                if (Regex.IsMatch(parts[i], @"[\u3400-\u4dbf\u4e00-\u9fff]")) { hasCjk = true; break; }
            if (!hasCjk) return s;

            // 结尾只挂着一个"正常大小写"的英文词（restart / Next / Final）当作名字的一部分保留，
            // 不去掉 —— 否则「魔法少女育成計畫 restart」会被砍成「魔法少女育成計畫」
            {
                int tail = parts.Length - 1;
                int run = 0;
                while (tail - run >= 0 && Regex.IsMatch(parts[tail - run], @"^[A-Za-z][A-Za-z0-9'\-]*$")) run++;
                if (run == 1)
                {
                    string w1 = parts[parts.Length - 1];
                    bool allCaps = Regex.IsMatch(w1, @"^[A-Z0-9]+$");
                    if (!allCaps && w1.Length >= 3) return s;   // 单个正常英文词 → 原样保留
                }
            }

            var keep = new List<string>();
            for (int i = 0; i < parts.Length; i++)
            {
                string w = parts[i];
                bool cjk = Regex.IsMatch(w, @"[\u3400-\u4dbf\u4e00-\u9fff]");
                if (cjk) { keep.Add(w); continue; }
                // 4 位年份留着（标准命名里有用）
                if (Regex.IsMatch(w, @"^(19|20)\d{2}$")) { keep.Add(w); continue; }
                // 纯英文/罗马数字、且前面已经有中文 → 当作别名丢掉
                bool latinish = Regex.IsMatch(w, @"[A-Za-z\u2160-\u217f]");
                if (latinish) continue;
                // 1~2 位的孤立数字（"Part 2" / "第 2 部" 拆出来的）也丢掉
                if (Regex.IsMatch(w, @"^\d{1,2}$")) continue;
                keep.Add(w);   // 其它（纯数字集号之类）保留
            }
            return string.Join(" ", keep.ToArray());
        }

        public static string NormalizeGroup(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            string t = s.Trim();
            t = Regex.Replace(t, @"^(字幕组|字幕社|压制组|汉化组|发布组)[:：]?", "");
            t = Regex.Replace(t, @"[★☆◆◇■□●○◎※♪♬✦✧]+", "");
            t = t.Trim(' ', '-', '_', '.', '[', ']', '【', '】');
            t = t.Replace(" ", ".");
            return t;
        }

        static readonly string[] TagOrder = {
            "1080p","1080","2160p","2160","720p","720","480p","480","4k","1920x1080","1280x720","3840x2160"
        };

        public static int TagRank(string t)
        {
            string s = t.ToLowerInvariant();
            if (Regex.IsMatch(s, @"^\d{3,4}p\d{0,3}$")) return 0;
            if (Regex.IsMatch(s, @"^(cr|baha|abema|netflix|amzn|adn|disney|b-global|hidive|u-next|fod|tver|dmm)$")) return 1;
            if (Regex.IsMatch(s, @"^(web-dl|webrip|bdrip|bluray|hdtv|dvdrip|tvrip|tv|web|remux)$")) return 2;
            if (Regex.IsMatch(s, @"^(avc|hevc|h\.?26[45]|x26[45]|xvid|divx|vp9|av1|mpeg2)$")) return 3;
            if (Regex.IsMatch(s, @"^\d{1,2}bit$") || s == "hi10p") return 4;
            if (Regex.IsMatch(s, @"^(aac|flac|ac3|eac3|dts|dtshd|opus|mp3|truehd|atmos|pcm|alac)(\d.*)?$")) return 5;
            if (Regex.IsMatch(s, @"^(chs|cht|gb|big5|jpn|eng|sc|tc|multi|简|繁|日|简繁.*|繁日.*)$")) return 6;
            if (Regex.IsMatch(s, @"^(mkv|mp4|avi|mov|webm|m4v|ts|m2ts)$")) return 7;
            return 8;
        }

        public static List<string> ReorderTags(List<string> tags)
        {
            List<string> work = new List<string>(tags);
            Dictionary<string, int> idx = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < work.Count; i++) if (!idx.ContainsKey(work[i])) idx[work[i]] = i;
            work.Sort(delegate (string a, string b)
            {
                int ra = TagRank(a), rb = TagRank(b);
                if (ra != rb) return ra.CompareTo(rb);
                return idx[a].CompareTo(idx[b]);
            });
            return work;
        }

        public static void CollectTag(string raw, List<string> tags, HashSet<string> seen, string ext, NameOptions opt)
        {
            if (string.IsNullOrEmpty(raw)) return;
            string[] chunks = Regex.Split(raw, @"[\s_]+");
            for (int i = 0; i < chunks.Length; i++)
            {
                string c = chunks[i].Trim();
                if (c.Length == 0) continue;
                string[] bits = ReSlashSplit.Split(c);
                for (int k = 0; k < bits.Length; k++)
                {
                    string v = bits[k].Trim().Replace('\u0005', '.');
                    if (v.Length == 0) continue;
                    if (Regex.IsMatch(v, @"^\d{1,4}(v\d)?$")) { if (!(v.Length <= 2 && tags.Count > 0 && Regex.IsMatch(tags[tags.Count - 1], @"(?i)^(flac|aac|ac3|eac3|dts|ddp|dd|opus|pcm|alac|truehd|mp3)$"))) continue; }
                    if (RegionWords.Contains(v)) continue;          // 国漫/日漫 这类不进标签
                    v = NormalizeTag(v);
                    if (RegionWords.Contains(v)) continue;
                    if (v.Length == 0) continue;
                    if (opt.DropContainerTag && ContainerTags.Contains(v))
                    {
                        if (!string.IsNullOrEmpty(ext) && ("." + v).Equals(ext, StringComparison.OrdinalIgnoreCase)) continue;
                    }
                    if (seen.Add(v)) tags.Add(v);
                }
            }
        }

        public static string NormalizeTag(string v)
        {
            string s = v.Trim();
            s = s.Trim('.', ',', '-', '_', ' ', '[', ']', '【', '】', '(', ')', '（', '）');
            if (s.Length == 0) return "";
            // 1920x1080 / 3840x2160 / 1280x720 → 1080P / 2160P / 720P
            Match rz = Regex.Match(s, @"^(\d{3,4})\s*[xX×*]\s*(\d{3,4})$");
            if (rz.Success)
            {
                int w, h;
                if (int.TryParse(rz.Groups[1].Value, out w) && int.TryParse(rz.Groups[2].Value, out h))
                {
                    int shortSide = Math.Min(w, h);
                    if (shortSide >= 360 && shortSide <= 4320) return shortSide.ToString(CultureInfo.InvariantCulture) + "P";
                }
            }
            // 分辨率 / 语言代码保持原样大小写（1080P、CHT 不动）
            return s;
        }

        // ---------------------------------------------------------------- 标题清洗

        public static string PrepareTitle(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            string s = raw;

            // 去掉文件名里的 tmdb 标记
            s = ReTmdbTag.Replace(s, " ");
            // 去掉首尾成对括号
            Match m = Regex.Match(s.Trim(), @"^([\[【])([^\[\]【】]+)([\]】])$");
            if (m.Success) s = m.Groups[2].Value;
            // "/" "|" 分隔改成空格
            s = Regex.Replace(s, @"\s+[\/|｜]\s+", " ");
            // 季号词已抽走，这里兜底再清一次
            s = Regex.Replace(s, @"第\s*(\d{1,2}|[一二三四五六七八九十]+)\s*[季期]", " ");
            s = Regex.Replace(s, @"(?<![A-Za-z0-9])\d{1,2}(?:st|nd|rd|th)\s*Season(?![A-Za-z])", " ", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"(?<![A-Za-z0-9])Season\s*\d{1,2}(?![0-9])", " ", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"(?<![A-Za-z0-9])(XX|XIX|XVIII|XVII|XVI|XV|XIV|XIII|XII|XI|X|IX|VIII|VII|VI|V|IV|III|II)\s*$", " ");

            // 地区词（国漫 / 日漫 …）直接扔掉，不当标题也不当标签
            s = Regex.Replace(s, @"[\(\[（【]?\s*(国漫|日漫|美漫|韩漫|港漫|台漫|日剧|美剧|韩剧|港剧|台剧)\s*[\)\]）】]?", " ");
            // 中文标题后面挂着的英文/罗马字片名（例："被放逐的…第二人生。 Chiifuyo"）→ 去掉英文尾巴
            s = Regex.Replace(s, @"(?<=[\u3400-\u4dbf\u4e00-\u9fff。！？，、])[\s\.]+[A-Z][A-Za-z0-9'’\-\.]{2,}(?=$|\s*[\[])", "");
            // 空括号
            s = Regex.Replace(s, @"[\(\[（【]\s*[\)\]）】]", " ");
            s = Regex.Replace(s, @"\s+[-–—]+\s+", " ");
            s = Regex.Replace(s, @"^[-–—]+\s*", "");
            s = Regex.Replace(s, @"\s*[-–—]+$", "");
            // 中文与数字之间、标点两侧的空格
            s = Regex.Replace(s, @"(?<=[\u3400-\u4dbf\u4e00-\u9fff])\s+(?=\d)", "");
            s = Regex.Replace(s, @"(?<=\d)\s+(?=[\u3400-\u4dbf\u4e00-\u9fff])", "");
            s = Regex.Replace(s, @"\s+(?=[。，、！？；：])", "");
            s = Regex.Replace(s, @"(?<=[。，、！？；：])\s+", "");
            s = Regex.Replace(s, @"\s+", " ");
            s = StripTrailingLatinAlias(s);
            s = s.Trim(' ', '.', '_', '-');
            // 标题内部的多段用 "." 拼（和整条名字的分隔符保持一致）
            s = s.Replace(" ", ".");
            s = Regex.Replace(s, @"\.{2,}", ".");
            return s.Trim('.');
        }

        public static string CleanOverride(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            string t = ReIllegal.Replace(s, " ");
            t = Regex.Replace(t, @"\s+", " ").Trim();
            return t;
        }

        public static string ReplaceDots(string s)
        {
            if (s == null) return "";
            return s.Replace(".", "").Replace(" ", "").Replace("·", "");
        }

        public static string Sanitize(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            string t = ReIllegal.Replace(s, " ");
            t = Regex.Replace(t, @"\s*\.\s*\.\s*", ".");
            t = Regex.Replace(t, @"\.{2,}", ".");
            t = Regex.Replace(t, @"^[.\s]+", "");
            t = Regex.Replace(t, @"[.\s]+$", "");
            return t.Trim();
        }

        // ---------------------------------------------------------------- 杂项

        public static int CountCjk(string s)
        {
            if (string.IsNullOrEmpty(s)) return 0;
            int n = 0;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if ((c >= '\u3400' && c <= '\u4dbf') || (c >= '\u4e00' && c <= '\u9fff') || (c >= '\uf900' && c <= '\ufaff')) n++;
            }
            return n;
        }

        public static int CountKana(string s)
        {
            if (string.IsNullOrEmpty(s)) return 0;
            int n = 0;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if ((c >= '\u3040' && c <= '\u309f') || (c >= '\u30a0' && c <= '\u30ff')) n++;
            }
            return n;
        }

        public static bool HasWordChar(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (char.IsLetterOrDigit(c)) return true;
            }
            return false;
        }

        static readonly string[] CnDigits = { "零", "一", "二", "三", "四", "五", "六", "七", "八", "九" };

        public static int CnNumber(string s)
        {
            if (string.IsNullOrEmpty(s)) return 0;
            int n;
            if (int.TryParse(s, out n)) return n;
            int total = 0, cur = 0;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '十')
                {
                    if (cur == 0) cur = 1;
                    total += cur * 10;
                    cur = 0;
                }
                else if (c == '百')
                {
                    if (cur == 0) cur = 1;
                    total += cur * 100;
                    cur = 0;
                }
                else
                {
                    int d = Array.IndexOf(CnDigits, c.ToString());
                    if (d < 0) return 0;
                    cur = d;
                }
            }
            return total + cur;
        }

        public static int RomanToInt(string s)
        {
            if (string.IsNullOrEmpty(s)) return 0;
            string u = s.ToUpperInvariant();
            int total = 0;
            for (int i = 0; i < u.Length; i++)
            {
                int v = RomanDigit(u[i]);
                if (v == 0) return 0;
                if (i + 1 < u.Length && RomanDigit(u[i + 1]) > v) total -= v; else total += v;
            }
            return total;
        }

        static int RomanDigit(char c)
        {
            switch (c)
            {
                case 'I': return 1;
                case 'V': return 5;
                case 'X': return 10;
                case 'L': return 50;
                case 'C': return 100;
                default: return 0;
            }
        }
    }
}
