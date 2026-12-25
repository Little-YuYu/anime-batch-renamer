using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace AnimeRenamer
{
    /// <summary>电影命名：拆出「片名/年份/规格/组名」，规格原样保留（不改写、不丢弃）。</summary>
    public static class MovieNaming
    {
        public class Tokens
        {
            public string Ext = "";
            public string Title = "";
            public string Year = "";
            public string Group = "";
            public List<string> Resolution = new List<string>();
            public List<string> Platform = new List<string>();
            public List<string> Source = new List<string>();
            public List<string> Video = new List<string>();
            public List<string> BitDepth = new List<string>();
            public List<string> Audio = new List<string>();
            public List<string> Hdr = new List<string>();
            public List<string> Subs = new List<string>();
            public List<string> Extra = new List<string>();
        }

        static readonly Regex ReBracket = new Regex(@"\[([^\]]*)\]|【([^】]*)】|\(([^)]*)\)|（([^）]*)）");
        static readonly Regex ReYear = new Regex(@"(?<![0-9A-Fa-f])(19|20)\d{2}(?![0-9A-Fa-f])");
        static readonly Regex ReEpisode = new Regex(@"(?i)(?<![A-Za-z0-9])S\d{1,2}\s*E\d{1,4}(?![0-9])|第\s*\d{1,3}\s*[集话話]");

        // 复合词优先匹配（点/横线在词内部要保留）
        static readonly Regex ReToken = new Regex(@"(?i)(" +
            @"dts-hd\.ma\.\d(?:\.\d)?|dts-hd|truehd(?:\.\d(?:\.\d)?)?(?:\.atmos)?|atmos|" +
            @"ddp\d(?:\.\d)?|dd\d(?:\.\d)?|aac\d(?:\.\d)?|dts\d(?:\.\d)?|eac3|ac3|flac|alac|opus|mp3|pcm|" +
            @"web-dl|webdl|webrip|blu-?ray|bdrip|remux|dvdrip|hdtv|uhdbd|bd|web|" +
            @"multi-?subs|chs_jp|chs&jpn|sc_tc|jptc|jpsc|" +
            @"hdr10\+|hdr10|hdr|dovi|dolbyvision|" +
            @"x26[45][-_]?\d{0,2}bit|x26[45]|h\.?26[45][-_]?\d{0,2}bit|h\.?26[45]|hevc[-_]?\d{0,2}bit|hevc|avc[-_]?\d{0,2}bit|avc|av1|xvid|divx|vp9|" +
            @"\d{1,2}-?bit|hi10p|" +
            @"\d{3,4}x\d{3,4}|\d{3,4}[pi]|4k|8k|uhd|" +
            @"[0-9A-Fa-f]{8}|(?:19|20)\d{2}" +
            @")|([^\.\s_\+\-\[\]\(\)【】]+)");

        static readonly string[] PlatformList = { "amzn", "amazon", "bilibili", "b-global", "bglobal", "nf", "netflix", "ma", "hmax", "max", "dsnp", "atvp", "hulu", "cr", "crunchyroll", "iqiyi", "iq", "wetv", "ytb", "youtube", "tver", "bsite", "abema", "u-next", "hidive", "sentai", "pmtp", "funi", "vrv", "tv", "baha", "aniplus", "cr-webrip",
            "hamivideo", "hami", "itunes", "appletv", "atv", "disney", "disneyplus", "hbomax", "hbo", "primevideo", "prime",
            "kktv", "myvideo", "linetv", "friday", "litv", "cathay", "giloo", "catchplay", "gtv", "pts", "mqtt" };
        static readonly string[] SourceList = { "web-dl", "webdl", "webrip", "web", "bluray", "blu-ray", "bdrip", "remux", "dvdrip", "dvd", "hdtv", "uhdbd", "bd", "hdrip", "bdmv" };
        static readonly string[] SubList = { "chs", "cht", "jpn", "jpsc", "jptc", "sc_tc", "chs_jp", "chs&jpn", "gb", "big5", "简繁", "简日", "繁日", "中字", "内封", "内嵌", "双语", "subs", "sub", "multisub", "multi-subs", "assx2", "srtx2" };
        static readonly string[] ExtraList = { "hq", "60fps", "24fps", "23.976", "2audio", "3audio", "4audio", "2audios", "3audios", "dualaudio", "dual-audio", "dub", "dubbed", "unedited", "uncensored", "silent", "veryslow", "slow" };

        public static bool IsSpecWord(string t)
        {
            string s = (t ?? "").Trim().ToLowerInvariant();
            if (s.Length == 0) return false;
            if (Regex.IsMatch(s, @"^(4k|8k|uhd|4320p|2160p|1080p|1080i|720p|576p|480p|360p|\d{3,4}x\d{3,4}|\d{3,4}p)$")) return true;
            foreach (string x in PlatformList) if (s == x) return true;
            foreach (string x in SourceList) if (s == x) return true;
            foreach (string x in ExtraList) if (s == x) return true;
            if (Regex.IsMatch(s, @"^(x26[45]|h\.?26[45]|hevc|avc|av1|xvid|divx|vp9|mpeg2)([-_]?\d{0,2}bit)?$")) return true;
            if (Regex.IsMatch(s, @"^(\d{1,2}-?bit|hi10p)$")) return true;
            if (Regex.IsMatch(s, @"^(aac|ac3|eac3|ddp|dd|dts|dts-hd|truehd|atmos|flac|alac|opus|mp3|pcm)(\.\w+)*(\d(\.\d)?)?$")) return true;
            if (Regex.IsMatch(s, @"^(hdr10\+?|hdr|dv|dovi|dolbyvision)$")) return true;
            foreach (string x in SubList) if (s == x) return true;
            return false;
        }

        public static Tokens Parse(string fileName)
        {
            Tokens tk = new Tokens();
            tk.Ext = Path.GetExtension(fileName);
            string stem = Path.GetFileNameWithoutExtension(fileName);
            if (string.IsNullOrEmpty(stem)) return tk;

            Match ym = ReYear.Match(stem);
            if (ym.Success) tk.Year = ym.Value;

            // 括号内容
            List<string> bracketTexts = new List<string>();
            string noBracket = ReBracket.Replace(stem, delegate (Match m)
            {
                string c = (m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Success ? m.Groups[2].Value : m.Groups[3].Success ? m.Groups[3].Value : m.Groups[4].Value).Trim();
                if (c.Length > 0) bracketTexts.Add(c);
                return " ";
            });

            List<string> titleWords = new List<string>();

            // 第一个括号若是"组名"（不含规格词、且是 ASCII 或含组名关键字），直接当组名，不进标题
            int startIdx = 0;
            if (bracketTexts.Count > 0)
            {
                string first = bracketTexts[0].Trim();
                bool cjkGroup = Regex.IsMatch(first, @"^[\u4e00-\u9fff&·]+$") && first.Length <= 14
                    && !Regex.IsMatch(first, @"剧场版|劇場版|映画|特別篇|特别篇|特典|预告|預告|合集|总集|總集");
                bool yearOnlyBracket = Regex.IsMatch(first, @"^(19|20)\d{2}$") || Regex.IsMatch(first, @"^\d{4}$");
                // [Titanic][1997]：第一个括号后面紧跟年份，说明它是片名而不是组名
                bool nextIsYear = bracketTexts.Count > 1 && Regex.IsMatch(bracketTexts[1], @"^(19|20)\d{2}$");
                bool looksLikeGroupName = Regex.IsMatch(first, @"(?i)组|社|字幕|压制|汉化|制片|译制|制作|工作室|实验室|放映室|影室|出品|发行|發行|翻译|翻譯|片源|raws|sub|fansub|release|encode");
                // [Titanic][1997]：两个方括号紧挨着才算"前面是片名"；
                // [A&B] Avatar [2009] 这种括号后面还有标题文字，A&B 仍是组名
                bool bracketFollowedByYear = false;
                {
                    string rest = stem.TrimStart();
                    int close = rest.IndexOfAny(new char[] { ']', '】', ')', '）' });
                    if (close > 0)
                    {
                        string after = rest.Substring(close + 1).TrimStart();
                        bracketFollowedByYear = Regex.IsMatch(after, @"^[\[【(（]\s*(19|20)\d{2}\s*[\]】)）]");
                    }
                }
                if (nextIsYear && bracketFollowedByYear && !looksLikeGroupName) yearOnlyBracket = true;
                if (first.Length > 0 && first.Length <= 40 && !HasSpecWord(first) && !yearOnlyBracket
                    && (Regex.IsMatch(first, @"^[\x20-\x7E]+$") || cjkGroup
                        || Regex.IsMatch(first, @"组|社|字幕|压制|汉化|制片|译制|制作|工作室|实验室|放映室|影室|出品|发行|發行|翻译|翻譯|片源")))
                {
                    tk.Group = first;
                    startIdx = 1;
                }
            }
            string bracketYear = "";
            foreach (string bt in bracketTexts)
            {
                Match yb = ReYear.Match(bt);
                if (yb.Success) bracketYear = yb.Value;
            }
            if (bracketYear.Length > 0) tk.Year = bracketYear;

            for (int bi = startIdx; bi < bracketTexts.Count; bi++)
            {
                string bt = bracketTexts[bi];
                if (Regex.IsMatch(bt, @"^(19|20)\d{2}$")) continue;          // 年份单独处理
                // 第二个及以后括号里的“标签”（X-TAG、HDR10+、60fps…）：原样留在规格区，不进片名
                // 已有组名时，后续方括号里的短 ASCII 词（Airota / SBSUB）当组/其它，别拼进片名
                if (bi > startIdx && !string.IsNullOrEmpty(tk.Group) && Regex.IsMatch(bt, @"^[A-Za-z][A-Za-z0-9&\-_.]{1,15}$") && !HasSpecWord(bt))
                { tk.Extra.Add(bt); continue; }
                if (bi > startIdx && IsTagBracket(bt))
                {
                    List<string> probe = new List<string>();
                    Classify(bt, tk, probe, false, true);
                    if (probe.Count > 0) tk.Extra.Add(bt);   // 不是规格（X-TAG），原样留在“其它”
                    continue;
                }
                Classify(bt, tk, titleWords, false, true);
            }
            Classify(noBracket, tk, titleWords, bracketYear.Length > 0, false);

            // 结尾裸组名
            if (string.IsNullOrEmpty(tk.Group) && titleWords.Count >= 2)
            {
                string last = titleWords[titleWords.Count - 1];
                int upper = 0;
                foreach (char ch in last) if (ch >= 'A' && ch <= 'Z') upper++;
                bool titleHasCjk = false;
                for (int wi = 0; wi < titleWords.Count - 1 && !titleHasCjk; wi++)
                    if (Regex.IsMatch(titleWords[wi], @"[\u4e00-\u9fff]")) titleHasCjk = true;
                bool groupish = Regex.IsMatch(last, @"^[A-Za-z][A-Za-z0-9&\-_]{1,15}$")
                    && (upper >= 2 || Regex.IsMatch(last, @"[0-9]") || (titleHasCjk && last.Length >= 4))
                    && !IsSpecWord(last)
                    && !Regex.IsMatch(last, @"(?i)^(the|of|and|in|from|a|an|to|for|on|at|with)$");
                if (groupish)
                {
                    tk.Group = last;
                    titleWords.RemoveAt(titleWords.Count - 1);
                }
            }

            // 结尾中文组名：前提是前一个词是字幕/规格说明（晚街与灯、白鹭字幕社 这类）
            if (string.IsNullOrEmpty(tk.Group) && titleWords.Count >= 2)
            {
                string last = titleWords[titleWords.Count - 1];
                string prev = titleWords[titleWords.Count - 2];
                bool lastIsCjk = Regex.IsMatch(last, @"^[\u4e00-\u9fff·！？：、，。]+$");
                // 前面出现过字幕说明（它已经被收进 Subs，不在 titleWords 里），说明后面这个中文词多半是组名
                bool prevIsTag = tk.Subs.Count > 0 || Regex.IsMatch(prev, @"简繁|简体|繁体|双语|双字|内封|内嵌|字幕|中字|生肉|熟肉|PGS|ASS|SRT|CHS|CHT", RegexOptions.IgnoreCase)
                    || LooksLikeSpecText(prev);
                if (lastIsCjk && last.Length >= 3 && last.Length <= 10 && prevIsTag && titleWords.Count >= 2)
                {
                    tk.Group = last;
                    titleWords.RemoveAt(titleWords.Count - 1);
                }
            }

            tk.Title = Regex.Replace(string.Join(" ", titleWords.ToArray()).Trim(), @"\s+", " ");
            if (tk.Title.Length == 0)
            {
                // 数字片名：1917 / 2012 / 1984（被当成"年份"吃掉了，但年份本身就是片名）
                Match numeric = Regex.Match(noBracket, @"(?<![0-9])(19|20)\d{2}(?![0-9])");
                if (numeric.Success) tk.Title = numeric.Value;
                else
                {
                    // [Titanic][1997] 这种：第一个括号是片名，不是组名
                    for (int bi = startIdx; bi < bracketTexts.Count; bi++)
                    {
                        string bt = bracketTexts[bi];
                        if (Regex.IsMatch(bt, @"^(19|20)\d{2}$") || HasSpecWord(bt) || IsTagBracket(bt)) continue;
                        tk.Title = bt;
                        break;
                    }
                }
            }
            if (string.IsNullOrEmpty(tk.Year))
            {
                Match y2 = ReYear.Match(tk.Title);
                if (y2.Success) tk.Year = y2.Value;
            }
            return tk;
        }

        /// <summary>括号里是不是"标签"：X-TAG / HDR10+ / 60fps 这种没有中文、短、带符号或全大写。</summary>
        static bool IsTagBracket(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            string s = text.Trim();
            if (s.Length == 0 || s.Length > 20) return false;
            if (Regex.IsMatch(s, @"[\u4e00-\u9fff]")) return false;
            if (Regex.IsMatch(s, @"[Hh][Dd][Rr]10\+?")) return true;
            if (Regex.IsMatch(s, @"^\d{1,3}\s*fps$", RegexOptions.IgnoreCase)) return true;
            if (Regex.IsMatch(s, @"^[A-Z0-9][A-Z0-9\.\-\+_]{1,19}$")) return true;   // X-TAG / HDR10+ / DTS-HD.MA.5.1
            if (Regex.IsMatch(s, @"^[A-Za-z0-9]+(?:[-+][A-Za-z0-9]+)+$")) return true;  // X-TAG 混合大小写
            return false;
        }
        /// <summary>粗略判断一个词是否规格：1080p/x265/FLAC/CHS/PGS…</summary>
        static bool LooksLikeSpecText(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            return Regex.IsMatch(s, @"(?i)^(\d{3,4}p|\d{3,4}i|x26[45]|h\.?26[45]|hevc|avc|aac|ac3|dts|ddp|flac|opus|truehd|atmos|pgs|ass|srt|chs|cht|gb|big5|web|webrip|bluray|bdrip|hdr\d*\+?|10bit|8bit|remux|uhd|ma|s1|s2)$");
        }
        static bool HasSpecWord(string text)
        {
            foreach (Match m in ReToken.Matches(text))
            {
                string w = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
                if (IsSpecWord(w)) return true;
            }
            return false;
        }

        static void Classify(string text, Tokens tk, List<string> titleWords, bool keepDigits, bool insideBracket)
        {
            // tmdb-893250 / tmdb893250 / tmdb 893250：ID 标记一律摘出来，不进片名
            foreach (Match tm in Regex.Matches(text, @"(?i)tmdb[-_ ]?\d{3,9}"))
                tk.Extra.Add(tm.Value);
            text = Regex.Replace(text, @"(?i)tmdb[-_ ]?\d{3,9}", " ");
            // 整个括号就是一个编码/音轨标签（H.265-PandaQT、Audio-DreamHD、DTS5.1…）：
            // 整块当规格丢掉，别把 PandaQT / Audio 这种碎词混进片名
            // 只对“括号里的内容”整块判定为规格；片名正文里出现 HEVC/FLAC 这种词不能把标题吞掉
            if (insideBracket && (Regex.IsMatch(text, @"(?i)^(audio|sub|subs|multi|dual|atmos|hdr|dxva|web|bluray|bdrip|bd)")
                || Regex.IsMatch(text, @"(?i)(h\.?26[45]|hevc|avc|x26[45]|dts|ddp\s?\d|dd\s?\d|aac|flac|opus|truehd|atmos)")))
            {
                // 规格照常记账（BluRay/X265/10bit…），但碎词（PandaQT/DreamHD）不进片名
                foreach (Match sm in Regex.Matches(text, @"[A-Za-z0-9][A-Za-z0-9\.\-\+]*"))
                    AddSpec(sm.Value, tk);
                return;
            }
            StringBuilder plain = new StringBuilder();
            foreach (Match m in ReToken.Matches(text))
            {
                if (m.Groups[1].Success)
                {
                    if (plain.Length > 0) { FlushPlain(plain.ToString(), tk, titleWords, keepDigits); plain.Length = 0; }
                    string tok = m.Groups[1].Value;
                    if (!AddSpec(tok, tk))
                    {
                        if (Regex.IsMatch(tok, @"^(19|20)\d{2}$"))
                        {
                            if (keepDigits) { titleWords.Add(tok); }
                            else if (tk.Year.Length == 0) tk.Year = tok;
                        }
                        else if (!Regex.IsMatch(tok, @"^[^\w\u4e00-\u9fff]+$"))
                        {
                            titleWords.Add(tok);
                        }
                    }
                }
                else
                {
                    plain.Append(' ').Append(m.Groups[2].Value);
                }
            }
            if (plain.Length > 0) FlushPlain(plain.ToString(), tk, titleWords, keepDigits);
        }

        static void FlushPlain(string text, Tokens tk, List<string> titleWords, bool keepDigits)
        {
            foreach (string w in Regex.Split(text, @"[\s\._\+]+"))
            {
                string t = w.Trim();
                if (t.Length == 0) continue;
                if (AddSpec(t, tk)) continue;
                // tmdb-893250 这种 ID 标记：留在“其它”（以后可直接用它查 TMDB）
                if (Regex.IsMatch(t, @"^(?i)tmdb[-_]?\d{3,9}$")) { tk.Extra.Add(t); continue; }
                // 剧场版编号 M29 / M28：保留在规格区，不进片名
                if (Regex.IsMatch(t, @"^(?i)m\d{1,2}$")) { tk.Extra.Add(t); continue; }
                // 中文简繁/双语/内封这类字幕说明
                if (t.Length <= 20 && Regex.IsMatch(t, @"简繁|简体|繁体|双语|双字|内封|内嵌|字幕|中字|生肉|熟肉|日双语")) { tk.Subs.Add(t); continue; }
                if (Regex.IsMatch(t, @"^[0-9A-Fa-f]{8}$")) continue;
                if (Regex.IsMatch(t, @"^[^\w\u4e00-\u9fff]+$")) continue;      // 纯标点
                if (Regex.IsMatch(t, @"^(19|20)\d{2}$"))
                {
                    if (keepDigits) { titleWords.Add(t); continue; }
                    if (tk.Year.Length == 0) tk.Year = t;
                    continue;
                }
                titleWords.Add(t);
            }
        }

        static bool AddSpec(string w, Tokens tk)
        {
            string low = w.ToLowerInvariant();
            if (Regex.IsMatch(w, @"^[0-9A-Fa-f]{8}$")) return true;   // 校验码，丢掉
            if (Regex.IsMatch(low, @"^(4k|8k|uhd|4320p|2160p|1080p|1080i|720p|576p|480p|360p)$")) { tk.Resolution.Add(w); return true; }
            if (Regex.IsMatch(low, @"^\d{3,4}x\d{3,4}$")) { tk.Resolution.Add(w); return true; }
            foreach (string x in PlatformList) if (low == x) { tk.Platform.Add(w); return true; }
            foreach (string x in SourceList) if (low == x) { tk.Source.Add(w); return true; }
            if (Regex.IsMatch(low, @"^(x26[45]|h\.?26[45]|hevc|avc|av1|xvid|divx|vp9|mpeg2)([-_]?\d{0,2}bit)?$"))
            {
                Match bd = Regex.Match(low, @"(\d{1,2})bit$");
                tk.Video.Add(w);
                if (bd.Success) tk.BitDepth.Add(bd.Groups[1].Value + "bit");
                return true;
            }
            if (Regex.IsMatch(low, @"^(\d{1,2}-?bit|hi10p)$")) { tk.BitDepth.Add(w); return true; }
            if (Regex.IsMatch(low, @"^(aac|ac3|eac3|ddp|dd|dts|dts-hd|truehd|atmos|flac|alac|opus|mp3|pcm)")) { tk.Audio.Add(w); return true; }
            if (Regex.IsMatch(low, @"^(hdr10\+?|hdr|dv|dovi|dolbyvision)$")) { tk.Hdr.Add(w); return true; }
            foreach (string x in SubList) if (low == x) { tk.Subs.Add(w); return true; }
            foreach (string x in ExtraList) if (low == x) { tk.Extra.Add(w); return true; }
            return false;
        }

        public static string Compose(Tokens tk, string titleOverride, int yearOverride)
        {
            string title = titleOverride;
            if (string.IsNullOrEmpty(title)) title = tk.Title;
            // TMDB 有时 zh-CN 字段填的是繁体（變形金剛…），电影名统一转简体
            if (!string.IsNullOrEmpty(title) && ChineseConverter.HasTraditional(title))
            {
                string simp = ChineseConverter.ToSimplified(title);
                if (!string.IsNullOrEmpty(simp)) title = simp;
            }
            string year = yearOverride > 0 ? yearOverride.ToString() : tk.Year;
            List<string> parts = new List<string>();
            if (!string.IsNullOrEmpty(title)) parts.Add(Clean(title));
            if (!string.IsNullOrEmpty(year)) parts.Add(year);
            parts.AddRange(tk.Resolution);
            parts.AddRange(tk.Platform);
            parts.AddRange(tk.Source);
            parts.AddRange(tk.Video);
            // HEVC-10bit 这种已经把位深写进视频编码里了，就别再单独加一个 10bit
            foreach (string bd in tk.BitDepth)
            {
                bool dup = false;
                for (int vi = 0; vi < tk.Video.Count; vi++)
                {
                    string low = tk.Video[vi].ToLowerInvariant();
                    if (low.Contains(bd.ToLowerInvariant())) { dup = true; break; }
                }
                if (!dup) parts.Add(bd);
            }
            parts.AddRange(tk.Audio);
            parts.AddRange(tk.Hdr);
            parts.AddRange(tk.Subs);
            parts.AddRange(tk.Extra);
            if (!string.IsNullOrEmpty(tk.Group)) parts.Add(Clean(tk.Group));
            string name = string.Join(".", parts.ToArray());
            name = Regex.Replace(name, @"\.{2,}", ".");
            name = name.Trim('.', ' ');
            return name + tk.Ext;
        }

        static string Clean(string s)
        {
            StringBuilder sb = new StringBuilder();
            foreach (char ch in s)
            {
                if (ch == '[') sb.Append('【');
                else if (ch == ']') sb.Append('】');
                else if (ch == '/' || ch == '\\' || ch == ':' || ch == '*' || ch == '?' || ch == '"' || ch == '<' || ch == '>' || ch == '|') sb.Append(' ');
                else sb.Append(ch);
            }
            return Regex.Replace(sb.ToString(), @"\s+", " ").Trim();
        }
    }
}