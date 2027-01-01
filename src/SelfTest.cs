using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Diagnostics;

namespace AnimeRenamer
{
    /// <summary>无界面自检：`动漫批量重命名.exe --selftest` 跑完把结果写进同目录 selftest.log 并返回退出码。</summary>
    public static class SelfTest
    {
        static StringBuilder log;
        static int fails;

        static void Check(bool cond, string what)
        {
            log.AppendLine((cond ? "  OK   " : "  FAIL ") + what);
            if (!cond) fails++;
        }

        static NameResult Engine(string input)
        {
            NameOptions o = new NameOptions();
            o.ExtOverride = Path.GetExtension(input);
            o.EpWidth = 2;
            return NamingEngine.Convert(input, o);
        }

        static void Case(string input, string expect)
        {
            NameOptions o = new NameOptions();
            o.ExtOverride = Path.GetExtension(input);
            o.EpWidth = 2;
            NameResult r = NamingEngine.Convert(input, o);
            string got = r.Ok ? r.NewName : ("<" + r.Reason + ">");
            Check(got == expect, input + "  =>  " + got + (got == expect ? "" : "   (期望 " + expect + ")"));
        }

        public static int Run(string exePath)
        {
            log = new StringBuilder();
            fails = 0;
            log.AppendLine("动漫批量重命名 v" + AppInfo.Version + " 自检");

            // 记录开始时已有的临时目录，跑完把本次新建的清掉
            HashSet<string> tmpBefore = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (string d0 in Directory.GetDirectories(Path.GetTempPath(), "rn_*"))
                    tmpBefore.Add(d0);
            }
            catch { }
            log.AppendLine("时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            log.AppendLine("程序：" + exePath);

            log.AppendLine();
            log.AppendLine("[命名规则]");
            Case("[ANi] 用【循環利息】強制收回借出的魔力 - 06 [1080P][Baha][WEB-DL][AAC AVC][CHT].mp4",
                 "用【循環利息】強制收回借出的魔力.S01E06.1080P.Baha.WEB-DL.AAC.AVC.CHT.ANi.mp4");
            Case("佐佐木與文鳥小嗶.S02E01.1080P.Baha.WEB-DL.AAC.AVC.CHT.ANi.mp4",
                 "佐佐木與文鳥小嗶.S02E01.1080P.Baha.WEB-DL.AAC.AVC.CHT.ANi.mp4");
            Case("[ANi] 冰劍的魔術師將要統一世界 2 - 03 [1080P][Baha][WEB-DL][AAC AVC][CHT].mp4",
                 "冰劍的魔術師將要統一世界.S02E03.1080P.Baha.WEB-DL.AAC.AVC.CHT.ANi.mp4");
            Case("[ANi] 偵探已經，死了。Season 2 - 03 [1080P][Baha][WEB-DL][AAC AVC][CHT].mp4",
                 "偵探已經，死了。.S02E03.1080P.Baha.WEB-DL.AAC.AVC.CHT.ANi.mp4");
            Case("The.Apothecary.Diaries.S03E01.1080p.NF.WEB-DL.AAC2.0.H.264-VARYG.mkv",
                 "The.Apothecary.Diaries.S03E01.1080p.NF.WEB-DL.AAC2.0.H.264-VARYG.mkv");

            // 括号里混了中文时，整段规格不能被吞进标题；中文标题后的英文片名要去掉
            {
                NameResult specMixed = Engine("[Prejudice-Studio] 被放逐的作弊赋予魔术师享受随心所欲的第二人生。 Chiifuyo - 09 [B-Intl WEB-DL 1080P AVC 8Bit AAC MKV][简繁内封].mkv");
                Check(specMixed.Ok && specMixed.Tags.Count >= 5, "混中文的规格括号仍能提取标签（" + specMixed.Tags.Count + " 个）");
                Check(specMixed.Ok && specMixed.Title.IndexOf("Chiifuyo") < 0, "中文标题后的英文片名被去掉");
                Check(specMixed.Ok && specMixed.Title.IndexOf("B-Intl") < 0 && specMixed.Title.IndexOf("简繁内封") < 0, "规格和字幕不进标题");
            }
            // [国漫] 直接丢弃，既不进标题也不进标签
            {
                NameResult regionTitle = Engine("[GM-Team][国漫][沧元图 第3季][The Demon Hunter Ⅲ][2026][37][GB][4K HEVC 10Bit].mp4");
                Check(regionTitle.Ok && regionTitle.Title.IndexOf("国漫") < 0 && regionTitle.Title.IndexOf("沧元图") >= 0, "国漫不进标题（标题=" + regionTitle.Title + "）");
                bool hasRegionTag = false;
                foreach (string tg in regionTitle.Tags) if (tg == "国漫") hasRegionTag = true;
                Check(!hasRegionTag, "国漫也不进标签");
            }

            // 字幕条数写法（ASSx2）以前不在规格词表里，会让整个规格括号被当标题
            Case("[LoliHouse] Kanojo, Okarishimasu - 49 [WebRip 1080p HEVC-10bit AAC ASSx2].mkv",
                 "Kanojo,.Okarishimasu.S01E49.WebRip.1080p.HEVC-10bit.AAC.ASSx2.LoliHouse.mkv");

            // 连写的规格词（HEVC-10bit）以前认不出来，整段括号会被当标题塞回去
            Case("[Studio GreenTea] Kusuriya no Hitorigoto [52][WebRip][HEVC-10bit 1080p AAC][JPSC].mp4",
                 "Kusuriya.no.Hitorigoto.S01E52.WebRip.HEVC-10bit.1080p.AAC.JPSC.Studio.GreenTea.mp4");
            Case("[ANi] 测试片 - 05 [1080P][AAC AVC][CHT].mp4",
                 "测试片.S01E05.1080P.AAC.AVC.CHT.ANi.mp4");

            log.AppendLine();
            log.AppendLine("[繁简与季度判定]");
            string trad = "遭到流放的轉生重騎士憑藉遊戲知識大開無雙";
            Check(ChineseConverter.ToSimplified(trad) == "遭到流放的转生重骑士凭藉游戏知识大开无双",
                  "繁体转简体：" + ChineseConverter.ToSimplified(trad));
            Check(ChineseConverter.HasTraditional(trad) && !ChineseConverter.HasTraditional("侦探已死"), "能识别繁体");

            // TMDB 节目 JSON 里嵌套对象也有 name，必须只取顶层那个
            string showJson = "{\"adult\":false,\"genres\":[{\"id\":16,\"name\":\"Animation\"}]," +
                              "\"created_by\":[{\"name\":\"某制作人\"}]," +
                              "\"last_episode_to_air\":{\"name\":\"Episode 1\"}," +
                              "\"name\":\"本当の番組名\",\"original_name\":\"本当の番組名\",\"original_language\":\"ja\"}";
            string topName = TmdbService.JsonTopString(showJson, "name");
            string topOrig = TmdbService.JsonTopString(showJson, "original_name");
            string topLang = TmdbService.JsonTopString(showJson, "original_language");
            Check(topName == "本当の番組名", "只取顶层 name，不抓类型/人名/单集名（拿到：" + topName + "）");
            Check(topOrig == "本当の番組名" && topLang == "ja", "顶层 original_name / original_language 也能取到");

            string tr = "{\"translations\":[" +
                "{\"iso_3166_1\":\"TW\",\"iso_639_1\":\"zh\",\"data\":{\"name\":\"偵探已經，死了。\"}}," +
                "{\"iso_3166_1\":\"CN\",\"iso_639_1\":\"zh\",\"data\":{\"name\":\"侦探已死\"}}]}";
            string picked = TmdbService.PickFromTranslations(tr);
            Check(picked == "侦探已死", "选译名优先简体（拿到：" + picked + "）");

            string tr2 = "{\"translations\":[{\"iso_3166_1\":\"TW\",\"iso_639_1\":\"zh\",\"data\":{\"name\":\"偵探已經，死了。\"}}]}";
            string picked2 = TmdbService.PickFromTranslations(tr2);
            Check(picked2 == "偵探已經，死了。", "只有繁体时原样使用 TMDB 的名字，不转换（拿到：" + picked2 + "）");

            // 繁体译名 + 一个简体译名并存时，简体那条优先，且也是原样
            string tr3 = "{\"translations\":[" +
                "{\"iso_3166_1\":\"TW\",\"iso_639_1\":\"zh\",\"data\":{\"name\":\"偵探已經，死了。\"}}," +
                "{\"iso_3166_1\":\"CN\",\"iso_639_1\":\"zh\",\"data\":{\"name\":\"侦探已死\"}}]}";
            string picked3 = TmdbService.PickFromTranslations(tr3);
            Check(picked3 == "侦探已死", "简繁并存时取简体那条（拿到：" + picked3 + "）");

            TmdbShow two = new TmdbShow();          // 两季，各 12 集
            two.Seasons.Add(new SeasonInfo(1, 12));
            two.Seasons.Add(new SeasonInfo(2, 12));
            List<int> starts2 = new List<int>(new int[] { 1, 13 });

            int s1, e1; string h1;
            TmdbService.MapSeason(two.Seasons, starts2, 2, 3, false, out s1, out e1, out h1);
            Check(s1 == 2 && e1 == 3, "文件名写第二季 + TMDB 有该季 → S" + s1.ToString("00") + "E" + e1.ToString("00") + "（" + h1 + "）");

            int s2, e2; string h2;
            TmdbService.MapSeason(two.Seasons, starts2, 0, 3, false, out s2, out e2, out h2);
            Check(s2 == 1 && e2 == 3, "文件名没季号 → 按累计落 S" + s2.ToString("00") + "E" + e2.ToString("00") + "（" + h2 + "）");

            int s3, e3; string h3;
            TmdbService.MapSeason(two.Seasons, starts2, 0, 20, false, out s3, out e3, out h3);
            Check(s3 == 2 && e3 == 8, "累计集号第 20 集 → S" + s3.ToString("00") + "E" + e3.ToString("00") + "（" + h3 + "）");

            // TMDB 只有一季 24 集，但文件名写"第二季 第 3 集" → 累计成 S01E15
            TmdbShow one = new TmdbShow();
            one.Seasons.Add(new SeasonInfo(1, 24));
            int s4, e4; string h4;
            TmdbService.MapSeason(one.Seasons, new List<int>(new int[] { 1 }), 2, 3, false, out s4, out e4, out h4);
            Check(s4 == 1 && e4 == 15, "文件名写第二季但 TMDB 只有一季 → S" + s4.ToString("00") + "E" + e4.ToString("00") + "（" + h4 + "）");

            int s5, e5; string h5;
            TmdbService.MapSeason(one.Seasons, new List<int>(new int[] { 1 }), 1, 3, false, out s5, out e5, out h5);
            Check(s5 == 1 && e5 == 3, "文件名写第一季 → S" + s5.ToString("00") + "E" + e5.ToString("00") + "（" + h5 + "）");

            // S00 特别篇保留
            int s6, e6; string h6;
            TmdbService.MapSeason(two.Seasons, starts2, 0, 2, true, out s6, out e6, out h6);
            Check(s6 == 0 && e6 == 2, "S00 特别篇保留第 0 季（" + h6 + "）");

            // 「2nd Season - 13」：S1 有 12 集，13 是整部连编的写法 → 应该是 S02E01
            TmdbShow r2 = new TmdbShow();
            r2.Seasons.Add(new SeasonInfo(1, 12));
            r2.Seasons.Add(new SeasonInfo(2, 13));
            List<int> st2 = new List<int>(new int[] { 1, 13 });
            int sa1, ea1; string ha1;
            TmdbService.MapSeason(r2.Seasons, st2, 2, 13, false, out sa1, out ea1, out ha1);
            Check(sa1 == 2 && ea1 == 1, "第2季第13集（S1 有 12 集）按整部连编 → S" + sa1.ToString("00") + "E" + ea1.ToString("00") + "（" + ha1 + "）");
            int sa2, ea2; string ha2;
            TmdbService.MapSeason(r2.Seasons, st2, 2, 25, false, out sa2, out ea2, out ha2);
            Check(sa2 == 2 && ea2 == 13, "第2季第25集 → S" + sa2.ToString("00") + "E" + ea2.ToString("00"));
            int sa3, ea3; string ha3;
            TmdbService.MapSeason(r2.Seasons, st2, 2, 6, false, out sa3, out ea3, out ha3);
            Check(sa3 == 2 && ea3 == 6, "第2季第6集（没超过前季总集数）保持 S" + sa3.ToString("00") + "E" + ea3.ToString("00"));

            // 文件名已经写明 SxxExx 的，绝不能再按"整部连编"折一次（否则 S02E13 会被改成 S02E01）
            int sb1, eb1; string hb1;
            TmdbService.MapSeason(r2.Seasons, st2, 2, 13, true, out sb1, out eb1, out hb1);
            Check(sb1 == 2 && eb1 == 13, "文件名已写 S02E13 → 保持 S" + sb1.ToString("00") + "E" + eb1.ToString("00") + "（" + hb1 + "）");
            int sb2, eb2; string hb2;
            TmdbService.MapSeason(r2.Seasons, st2, 2, 5, true, out sb2, out eb2, out hb2);
            Check(sb2 == 2 && eb2 == 5, "文件名已写 S02E05 → 保持 S" + sb2.ToString("00") + "E" + eb2.ToString("00"));

            // 同组已有「Season 2 - 12」这种季内编号的文件 → 13 是第 2 季第 13 集，不能再当整部累计折成 S02E01
            List<Row> localGroup = new List<Row>();
            Row lr12 = new Row(); lr12.OrigSeason = 2; lr12.OrigEpisode = 12; localGroup.Add(lr12);
            Row lr13 = new Row(); lr13.OrigSeason = 2; lr13.OrigEpisode = 13; localGroup.Add(lr13);
            HashSet<int> localHints = RenameForm.GetSeasonLocalHints(localGroup, r2.Seasons);
            Check(localHints.Contains(2), "同组有 Season 2 - 12 → 判定第 2 季按季内编号");
            int sl1, el1; string hl1;
            TmdbService.MapSeason(r2.Seasons, st2, 2, 13, false, null, out sl1, out el1, out hl1, localHints.Contains(2));
            Check(sl1 == 2 && el1 == 13, "同组有 Season 2 - 12 时，Season 2 - 13 保持 S" + sl1.ToString("00") + "E" + el1.ToString("00") + "（" + hl1 + "）");
            List<Row> cumulGroup = new List<Row>();
            for (int ep = 13; ep <= 25; ep++) { Row cr = new Row(); cr.OrigSeason = 2; cr.OrigEpisode = ep; cumulGroup.Add(cr); }
            HashSet<int> cumulHints = RenameForm.GetSeasonLocalHints(cumulGroup, r2.Seasons);
            Check(!cumulHints.Contains(2), "只有 Season 2 - 13…25（没有季内小编号）→ 仍按整部累计编号");
            int sc1, ec1; string hc1;
            TmdbService.MapSeason(r2.Seasons, st2, 2, 13, false, null, out sc1, out ec1, out hc1, cumulHints.Contains(2));
            Check(sc1 == 2 && ec1 == 1, "没有季内编号证据时 Season 2 - 13 仍按累计 → S02E01（" + hc1 + "）");

            // 「第3季 第12集」：TMDB 该季只有 8 集，但 12 没超过前两季合计 18，不能硬折成 S02E04
            TmdbShow three = new TmdbShow();
            three.Seasons.Add(new SeasonInfo(1, 8));
            three.Seasons.Add(new SeasonInfo(2, 10));
            three.Seasons.Add(new SeasonInfo(3, 8));
            List<int> st3 = new List<int>(new int[] { 1, 9, 19 });
            int s7, e7; string h7;
            TmdbService.MapSeason(three.Seasons, st3, 3, 12, false, out s7, out e7, out h7);
            Check(s7 == 3 && e7 == 12, "第3季第12集不折成累计 → S" + s7.ToString("00") + "E" + e7.ToString("00") + "（" + h7 + "）");

            // 「第4季 - 94」：94 超过前三季合计 72，是真累计写法 → S04E22
            TmdbShow fourS = new TmdbShow();
            for (int k = 1; k <= 4; k++) fourS.Seasons.Add(new SeasonInfo(k, 24));
            List<int> st4 = new List<int>(new int[] { 1, 25, 49, 73 });
            int s8, e8; string h8;
            TmdbService.MapSeason(fourS.Seasons, st4, 4, 94, false, out s8, out e8, out h8);
            Check(s8 == 4 && e8 == 22, "第4季第94集是累计写法 → S" + s8.ToString("00") + "E" + e8.ToString("00") + "（" + h8 + "）");

            // 「第三季 第32集」但 TMDB 只有 1 季 36 集：不能折算成 S01E56
            TmdbShow one36 = new TmdbShow();
            one36.Seasons.Add(new SeasonInfo(1, 36));
            List<int> st36 = new List<int>(new int[] { 1 });
            int s9, e9; string h9;
            TmdbService.MapSeason(one36.Seasons, st36, 3, 32, false, out s9, out e9, out h9);
            Check(s9 == 1 && e9 == 32, "单季36集 + 第三季第32集 → S" + s9.ToString("00") + "E" + e9.ToString("00") + "（" + h9 + "）");

            var mismatchedShow = new List<SeasonInfo> { new SeasonInfo { Number = 1, Episodes = 1 } };
            for (int episode = 1; episode <= 5; episode++)
            {
                int season, mappedEpisode;
                string reason;
                TmdbService.MapSeason(mismatchedShow, new List<int> { 1 }, 2, episode, true,
                    out season, out mappedEpisode, out reason);
                Check(season == 2 && mappedEpisode == episode, "NEW GAME!! 明确 S02 季集保留，第 " + episode + " 集");
            }

            // 同样单季，但累计写法在范围内 → 仍应折算（第2季第3集 → 第15集）
            int s10, e10; string h10;
            TmdbService.MapSeason(one36.Seasons, st36, 2, 3, false, out s10, out e10, out h10);
            Check(s10 == 1 && e10 == 21, "单季36集 + 第二季第3集 → S" + s10.ToString("00") + "E" + e10.ToString("00") + "（" + h10 + "）");
            log.AppendLine();
            log.AppendLine("[排序按状态分组]");
            try
            {
                Row todo = new Row(); todo.OldName = "z_todo.mp4"; todo.NewName = "Z名.S01E03.mp4";
                todo.Status = "待改名"; todo.Info = new NameResult(); todo.Info.Season = 1; todo.Info.Episode = 3;
                Row done = new Row(); done.OldName = "a_done.mp4"; done.NewName = "a_done.mp4";
                done.Status = "已符合规则"; done.Info = new NameResult(); done.Info.Season = 1; done.Info.Episode = 1;
                Row skip = new Row(); skip.OldName = "b_skip.mp4"; skip.NewName = "";
                skip.Status = "跳过：没识别出集数"; skip.Info = new NameResult();

                List<Row> g = new List<Row>(new Row[] { done, skip, todo });
                g.Sort(delegate (Row x, Row y) { return RenameForm.CompareRows(x, y, 0); });
                Check(g[0].Status == "待改名" && g[1].Status == "已符合规则" && g[2].Status.StartsWith("跳过"),
                    "按原文件名排序：待改名 → 已符合规则 → 跳过");

                List<Row> g2 = new List<Row>(new Row[] { skip, todo, done });
                g2.Sort(delegate (Row x, Row y) { return RenameForm.CompareRows(x, y, 1); });
                Check(g2[0] == todo && g2[1] == done && g2[2] == skip, "按新文件名排序：同样先按状态分组");

                List<Row> g3 = new List<Row>(new Row[] { skip, todo, done });
                g3.Sort(delegate (Row x, Row y) { return RenameForm.CompareRows(x, y, 2); });
                Check(g3[0] == todo && g3[2] == skip, "按季·集排序：同样先按状态分组");
            }
            catch (Exception ex)
            {
                Check(false, "状态分组排序异常：" + ex.Message);
            }

            log.AppendLine();
            log.AppendLine("[边界与容错]");
            try
            {
                // 空列表
                RenameForm fe = new RenameForm();
                fe.FillRows(new List<string>());
                Check(fe.rows.Count == 0, "空目录不崩（0 行）");
                fe.SortRows(true);
                Check(true, "0 行时排序不崩");

                // 不存在的文件
                fe.FillRows(new List<string> { Path.Combine(Path.GetTempPath(), "不存在的文件 - 01.mp4") });
                Check(fe.rows.Count == 1, "文件不存在也能解析出行（不崩）");

                // 列头点击非法列
                System.Reflection.MethodInfo hc = typeof(RenameForm).GetMethod("Grid_HeaderClick",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                if (hc != null)
                {
                    int[] cols = { -1, 0, 99 };
                    bool ok = true;
                    foreach (int col in cols)
                    {
                        try
                        {
                            var arg = new System.Windows.Forms.DataGridViewCellMouseEventArgs(col, -1, 0, 0,
                                new System.Windows.Forms.MouseEventArgs(System.Windows.Forms.MouseButtons.Left, 1, 0, 0, 0));
                            hc.Invoke(fe, new object[] { fe.Grid, arg });
                        }
                        catch { ok = false; }
                    }
                    Check(ok, "点非法列（-1/0/99）不崩");
                }
                fe.Dispose();

                // 目标重名检测
                string dd = Path.Combine(Path.GetTempPath(), "rn_dup_" + Guid.NewGuid().ToString("N").Substring(0, 6));
                Directory.CreateDirectory(dd);
                File.WriteAllText(Path.Combine(dd, "同名片子 - 01.mp4"), "x");
                File.WriteAllText(Path.Combine(dd, "同名片子 - 01 .mp4"), "x");
                RenameForm fd = new RenameForm();
                fd.FillRows(new List<string>(Directory.GetFiles(dd)));
                int dupMarked = 0;
                foreach (Row r in fd.rows) if (r.NewName.Length == 0 && r.Info.Reason == "目标重名") dupMarked++;
                Check(fd.rows.Count == 2 && dupMarked == 1, "两个文件算出同一个新名 → 第二个标「目标重名」并取消勾选（标记 " + dupMarked + " 个）");
                fd.Dispose();

                // 配置容错
                string bad = Path.Combine(Path.GetTempPath(), "rn_settings_" + Guid.NewGuid().ToString("N").Substring(0, 6) + ".ini");
                File.WriteAllText(bad, "settingsversion=abc\nwinsize=乱写\nseason=x\nepwidth=-5\n", new UTF8Encoding(false));
                Settings sb = Settings.Load(bad);
                Check(sb != null && sb.EpWidth >= 1 && sb.EpWidth <= 4, "配置乱写也能读（EpWidth=" + sb.EpWidth + "）");

                // 历史文件垃圾行
                string badh = Path.Combine(Path.GetTempPath(), "rn_hist_" + Guid.NewGuid().ToString("N").Substring(0, 6) + ".log");
                File.WriteAllText(badh, "这不是历史\n|||\n2026-01-01 00:00:00 | 未回退 | C:\\x\n1 | a | > | b\n抓狂行\n", new UTF8Encoding(false));
                List<HistoryBatch> hb = History.Load(badh);
                Check(hb.Count == 1, "历史文件有垃圾行也能读（批次 " + hb.Count + "）");

                // 日志上限与轮换
                string lgp = Path.Combine(Path.GetTempPath(), "rn_logtest_" + Guid.NewGuid().ToString("N").Substring(0, 6) + ".txt");
                for (int k = 0; k < 40; k++) LogFile.AppendCapped(lgp, new string('x', 100) + Environment.NewLine, 2000);
                long lgLen = new FileInfo(lgp).Length;
                string lgpOld = Path.Combine(Path.GetDirectoryName(lgp),
                    Path.GetFileNameWithoutExtension(lgp) + ".old" + Path.GetExtension(lgp));
                Check(lgLen <= 2200 && File.Exists(lgpOld), "日志超过上限会轮换（现 " + lgLen + " 字节，旧文件已生成）");

                // 片名对照表垃圾行
                string badm = Path.Combine(Path.GetTempPath(), "rn_map_" + Guid.NewGuid().ToString("N").Substring(0, 6) + ".ini");
                File.WriteAllText(badm, "没有等号的一行\n=a\nb=\n正常=中文名\n", new UTF8Encoding(false));
                Dictionary<string, string> mp = TitleMap.Load(badm);
                Check(mp.Count >= 1, "对照表垃圾行也能读（条目 " + mp.Count + "）");
            }
            catch (Exception ex)
            {
                Check(false, "边界容错检查异常：" + ex.GetType().Name + " / " + ex.Message);
            }

            log.AppendLine();
            log.AppendLine("[字幕跟随改名]");
            try
            {
                string sd3 = Path.Combine(Path.GetTempPath(), "rn_sub_" + Guid.NewGuid().ToString("N").Substring(0, 6));
                Directory.CreateDirectory(sd3);
                string vid = Path.Combine(sd3, "[ANi] 字幕测试片 - 01 [1080P].mkv");
                File.WriteAllText(vid, "x");
                string sub1 = Path.Combine(sd3, "[ANi] 字幕测试片 - 01 [1080P].ass");
                string sub2 = Path.Combine(sd3, "[ANi] 字幕测试片 - 01 [1080P].chs.ass");
                string other = Path.Combine(sd3, "[ANi] 别的片子 - 02 [1080P].ass");
                File.WriteAllText(sub1, "x"); File.WriteAllText(sub2, "x"); File.WriteAllText(other, "x");

                string newVidName = "字幕测试片.S01E01.1080P.ANi.mkv";
                List<string[]> sp2 = Sidecars.Pairs(vid, newVidName);
                Check(sp2.Count == 2, "只收同主名的字幕（找到 " + sp2.Count + " 个，别片的不算）");

                List<string[]> all = new List<string[]>();
                all.Add(new string[] { vid, Path.Combine(sd3, newVidName) });
                foreach (string[] x in sp2) all.Add(x);
                int fSub; List<string> eSub;
                List<string[]> d4 = RenameOps.Apply(all, out fSub, out eSub);
                string expectSub1 = Path.Combine(sd3, "字幕测试片.S01E01.1080P.ANi.ass");
                string expectSub2 = Path.Combine(sd3, "字幕测试片.S01E01.1080P.ANi.chs.ass");
                Check(d4.Count == 3 && File.Exists(expectSub1) && File.Exists(expectSub2) && File.Exists(other),
                    "视频和两个字幕都改了名，别的片子没动（成功 " + d4.Count + " 个）");

                List<string[]> back4 = new List<string[]>();
                foreach (string[] x in d4) back4.Add(new string[] { x[1], x[0] });
                int fSub2; List<string> eSub2;
                List<string[]> d5 = RenameOps.Apply(back4, out fSub2, out eSub2);
                Check(d5.Count == 3 && File.Exists(vid) && File.Exists(sub1) && File.Exists(sub2),
                    "撤销能把字幕一起还原（" + d5.Count + " 个）");
            }
            catch (Exception ex)
            {
                Check(false, "字幕跟随检查异常：" + ex.GetType().Name + " / " + ex.Message);
            }

            log.AppendLine();
            log.AppendLine("[连续扫描不崩]");
            try
            {
                string rd = Path.Combine(Path.GetTempPath(), "rn_rescan_" + Guid.NewGuid().ToString("N").Substring(0, 6));
                Directory.CreateDirectory(rd);
                for (int k = 1; k <= 3; k++)
                    File.WriteAllText(Path.Combine(rd, "[ANi] 连续扫描 " + k + " - " + (k + 5).ToString("00") + " [1080P].mp4"), "x");
                List<string> first = new List<string>(Directory.GetFiles(rd));

                RenameForm fr2 = new RenameForm();
                fr2.FillRows(first);
                fr2.FillRows(first);                 // 行数相同、对象全换 ← 就是之前 KeyNotFound 的场景
                Check(fr2.rows.Count == 3, "同一目录连续扫描两次不崩（行数 " + fr2.rows.Count + "）");

                // 行数不变但内容全换，也不能崩
                foreach (string f in first) File.Delete(f);
                for (int k = 1; k <= 3; k++)
                    File.WriteAllText(Path.Combine(rd, "[BBB] 换了一批 " + k + " - " + (k + 8).ToString("00") + " [1080P].mp4"), "x");
                List<string> second = new List<string>(Directory.GetFiles(rd));
                fr2.FillRows(second);
                Check(fr2.rows.Count == 3 && fr2.rows[0].OldName.StartsWith("[BBB]"), "换一批同名数量的文件再扫描不崩");
                fr2.Dispose();
            }
            catch (Exception ex)
            {
                Check(false, "连续扫描检查异常：" + ex.GetType().Name + " / " + ex.Message);
            }

            log.AppendLine();
            log.AppendLine("[全选/取消全选]");
            try
            {
                string sd2 = Path.Combine(Path.GetTempPath(), "rn_all_" + Guid.NewGuid().ToString("N").Substring(0, 6));
                Directory.CreateDirectory(sd2);
                for (int k = 1; k <= 3; k++)
                    File.WriteAllText(Path.Combine(sd2, "[ANi] 测试动画 " + k + " - " + (10 + k).ToString("00") + " [1080P].mp4"), "x");
                List<string> fs2 = new List<string>(Directory.GetFiles(sd2));

                RenameForm fa = new RenameForm();
                fa.FillRows(fs2);

                fa.ClickForTest(fa.BtnCheckAll);          // 走真实按钮，验证事件接线
                int c1 = 0;
                foreach (System.Windows.Forms.DataGridViewRow gr in fa.Grid.Rows)
                {
                    object cv = gr.Cells[0].Value;
                    if (cv != null && cv != DBNull.Value && Convert.ToBoolean(cv)) c1++;
                }
                Check(c1 == fa.rows.Count && fa.rows.Count == 3, "真实点击「全选」后表格里勾选数 = " + c1);

                fa.ClickForTest(fa.BtnUncheckAll);
                int c2 = 0;
                foreach (System.Windows.Forms.DataGridViewRow gr in fa.Grid.Rows)
                {
                    object cv = gr.Cells[0].Value;
                    if (cv != null && cv != DBNull.Value && Convert.ToBoolean(cv)) c2++;
                }
                Check(c2 == 0, "真实点击「取消全选」后表格里勾选数 = " + c2);

                fa.ClickForTest(fa.BtnCheckTodo);
                bool todoOk = true;
                foreach (System.Windows.Forms.DataGridViewRow gr in fa.Grid.Rows)
                {
                    Row rr = gr.Tag as Row;
                    object cv = gr.Cells[0].Value;
                    bool cellChecked = cv != null && cv != DBNull.Value && Convert.ToBoolean(cv);
                    bool should = rr.NewName.Length > 0 && rr.NewName != rr.OldName;
                    if (cellChecked != should) { todoOk = false; break; }
                }
                Check(todoOk, "真实点击「全选（除已符合）」只勾需要改名的行");
                fa.Dispose();
            }
            catch (Exception ex)
            {
                Check(false, "全选检查异常：" + ex.Message);
            }

            log.AppendLine();
            log.AppendLine("[排序耗时]");
            try
            {
                List<string> many = new List<string>();
                for (int k = 0; k < 400; k++)
                    many.Add(Path.Combine(Path.GetTempPath(), "perf", "[ANi] 测试片子 " + (400 - k) + " - "
                        + ((k % 24) + 1).ToString("00") + " [1080P][Baha][WEB-DL].mp4"));
                RenameForm fp = new RenameForm();
                fp.CreateControl();
                Stopwatch sw2 = Stopwatch.StartNew();
                fp.FillRows(many);
                long tFill = sw2.ElapsedMilliseconds;
                sw2.Restart();
                fp.sortAsc = false;
                fp.SortRows(true);
                long tSort = sw2.ElapsedMilliseconds;
                sw2.Restart();
                fp.sortAsc = true;
                fp.SortRows(true);
                long tSort2 = sw2.ElapsedMilliseconds;
                Check(tSort < 1500 && tSort2 < 1500,
                    "400 行排序耗时 降序 " + tSort + " ms / 升序 " + tSort2 + " ms（载入 " + tFill + " ms）");
                fp.Dispose();
            }
            catch (Exception ex)
            {
                Check(false, "排序耗时检查异常：" + ex.Message);
            }

            log.AppendLine();
            log.AppendLine("[表格排序不丢勾选]");
            try
            {
                string sd = Path.Combine(Path.GetTempPath(), "rn_sort_" + Guid.NewGuid().ToString("N").Substring(0, 6));
                Directory.CreateDirectory(sd);
                for (int k = 1; k <= 3; k++)
                    File.WriteAllText(Path.Combine(sd, "文件 " + k + " 集.mp4"), "x");
                List<string> fs = new List<string>(Directory.GetFiles(sd));

                RenameForm f2 = new RenameForm();
                f2.FillRows(fs);
                RenameForm rf = f2;
                for (int k = 0; k < rf.rows.Count; k++) rf.rows[k].Checked = true;
                rf.RebuildList();
                int before = 0;
                foreach (Row r in rf.rows) if (r.Checked) before++;
                rf.sortAsc = false;
                rf.SortRows(true);
                int after = 0;
                foreach (Row r in rf.rows) if (r.Checked) after++;
                Check(before == 3 && after == 3, "排序后勾选不丢（前 " + before + " 个，后 " + after + " 个）");

                // 表格里每一行的勾选格必须和它自己的 Row 对得上
                bool aligned = true;
                foreach (System.Windows.Forms.DataGridViewRow gr in rf.Grid.Rows)
                {
                    Row tag = gr.Tag as Row;
                    if (tag == null) { aligned = false; break; }
                    object cv = gr.Cells[0].Value;
                    bool cellChecked = cv != null && cv != DBNull.Value && Convert.ToBoolean(cv);
                    if (cellChecked != tag.Checked) { aligned = false; break; }
                }
                Check(aligned, "排序后每一行的勾选格与其数据一致");
                f2.Dispose();
            }
            catch (Exception ex)
            {
                Check(false, "排序勾选检查异常：" + ex.Message);
            }

            log.AppendLine();
            log.AppendLine("[排序]");
            try
            {
                Row a = new Row(); a.OldName = "c.mp4"; a.NewName = "C名.S01E03.mp4"; a.TmdbSeason = 1; a.TmdbEpisode = 3;
                Row b = new Row(); b.OldName = "a.mp4"; b.NewName = "A名.S02E01.mp4"; b.TmdbSeason = 2; b.TmdbEpisode = 1;
                Row c = new Row(); c.OldName = "b.mp4"; c.NewName = "B名.S01E10.mp4"; c.TmdbSeason = 1; c.TmdbEpisode = 10;
                List<Row> l1 = new List<Row>(new Row[] { a, b, c });
                l1.Sort(delegate (Row x, Row y) { return RenameForm.CompareRows(x, y, 0); });
                Check(l1[0].OldName == "a.mp4" && l1[2].OldName == "c.mp4", "按原文件名升序排列");

                List<Row> l2 = new List<Row>(new Row[] { a, b, c });
                l2.Sort(delegate (Row x, Row y) { return RenameForm.CompareRows(x, y, 1); });
                Check(l2[0].NewName.StartsWith("A名"), "按新文件名升序排列");

                List<Row> l3 = new List<Row>(new Row[] { c, a, b });
                l3.Sort(delegate (Row x, Row y) { return RenameForm.CompareRows(x, y, 2); });
                Check(l3[0].OldName == "c.mp4" && l3[1].OldName == "b.mp4" && l3[2].OldName == "a.mp4",
                    "按季·集升序：S01E03 → S01E10 → S02E01");

                // 状态列排序：状态按 NewName 与 OldName 的关系判定
                a.Status = "待改名"; a.NewName = "C名.S01E03.mp4";
                b.Status = "已符合规则"; b.NewName = b.OldName;
                c.Status = "跳过"; c.NewName = "";
                List<Row> l4 = new List<Row>(new Row[] { b, c, a });
                l4.Sort(delegate (Row x, Row y) { return RenameForm.CompareRows(x, y, 3); });
                Check(l4[0] == a && l4[1] == b && l4[2] == c, "按状态列排序：待改名 → 已符合 → 跳过");
            }
            catch (Exception ex)
            {
                Check(false, "排序检查异常：" + ex.Message);
            }

            log.AppendLine();
            log.AppendLine("[离线数据的季集起点]");
            try
            {
                // 离线库没有播出日期：起点必须按各季独立累计（1,25,49,73），不能全是 1
                OfflineEntry oe2 = new OfflineEntry();
                oe2.Name = "测试四季度"; oe2.Id = "1";
                oe2.Seasons = "0:16,1:24,2:24,3:24,4:24";
                TmdbShow os = TmdbService.ShowFromOffline(oe2);
                TmdbService svc2 = new TmdbService("00000000000000000000000000000000");
                List<int> st9 = svc2.GetPartStarts(os);
                bool startsGood = st9.Count == 4 && st9[0] == 1 && st9[1] == 25 && st9[2] == 49 && st9[3] == 73;
                Check(startsGood, "离线的季起点按各季累计（" + string.Join(",", st9.ConvertAll(delegate (int x) { return x.ToString(); }).ToArray()) + "）");

                int s11, e11; string h11;
                TmdbService.MapSeason(os.Seasons, st9, 4, 94, false, out s11, out e11, out h11);
                Check(s11 == 4 && e11 == 22, "离线数据也能把第4季第94集折成 S" + s11.ToString("00") + "E" + e11.ToString("00"));
            }
            catch (Exception ex)
            {
                Check(false, "离线起点检查异常：" + ex.GetType().Name + " / " + ex.Message);
            }

            log.AppendLine();
            log.AppendLine("[按季名定季]");
            try
            {
                TmdbShow sn = new TmdbShow();
                sn.Seasons.Add(new SeasonInfo(1, 36));
                sn.Seasons.Add(new SeasonInfo(2, 24));
                sn.SeasonNamesByLang["1"] = "小书痴的下克上";
                sn.SeasonNamesByLang["2"] = "领主的养女";

                int n1 = sn.SeasonByName("[ANi] 小書痴的下剋上 為了成為圖書管理員不擇手段！領主的養女 - 03 [1080P].mp4");
                Check(n1 == 2, "总名+季名同时出现时取季名（第 2 季），实得第 " + n1 + " 季");

                int n2 = sn.SeasonByName("[ANi] 小書痴的下剋上 為了成為圖書管理員不擇手段！ - 11 [1080P].mp4");
                Check(n2 == 1, "只有总名时落第 1 季，实得第 " + n2 + " 季");

                int n3 = sn.SeasonByName("[ANi] 完全无关的片子 - 01.mp4");
                Check(n3 == -1, "认不出时返回 -1");

                Check(TmdbService.NormNameForCompare("領主的養女") == TmdbService.NormNameForCompare("领主的养女"),
                    "繁体季名和简体季名能对上");

                // 季名等于剧名/原名时不能拿来认季（"NEW GAME!" / "NEW GAME!!" 全是 newgame）
                TmdbShow selfNamed = new TmdbShow();
                selfNamed.Name = "新游戏";
                selfNamed.OriginalName = "NEW GAME!";
                selfNamed.Seasons.Add(new SeasonInfo(1, 12));
                selfNamed.Seasons.Add(new SeasonInfo(2, 12));
                selfNamed.SeasonNamesByLang["1"] = "NEW GAME!";
                selfNamed.SeasonNamesByLang["2"] = "NEW GAME!!";
                Check(selfNamed.SeasonByName("NEW GAME！！.S02E01.被看到了不好意思的一面.mkv") == -1,
                    "季名等于剧名时不认季（返回 -1）");
                Check(RenameForm.TitleDiffers("小書痴的下剋上 為了成為圖書管理員不擇手段！領主的養女",
                                              "爱书的下克上：为了成为图书管理员不择手段！"),
                    "繁简不同也算标题不一致（才会去取季名）");
                Check(!RenameForm.TitleDiffers("爱书的下克上：为了成为图书管理员不择手段！",
                                               "爱书的下克上：为了成为图书管理员不择手段！"),
                    "标题一致时不再多请求季名");
            }
            catch (Exception ex)
            {
                Check(false, "按季名定季异常：" + ex.GetType().Name + " / " + ex.Message);
            }

            log.AppendLine();
            log.AppendLine("[连点三次强制刷新]");
            try
            {
                RenameForm fc = new RenameForm();
                DateTime t0 = new DateTime(2026, 12, 4, 12, 0, 0);
                bool a1 = fc.RegisterAnalyzeClick(t0);
                bool a2 = fc.RegisterAnalyzeClick(t0.AddSeconds(1));
                bool a3 = fc.RegisterAnalyzeClick(t0.AddSeconds(2));
                Check(!a1 && !a2 && a3, "连点三次才触发（" + a1 + "," + a2 + "," + a3 + "）");

                bool b1 = fc.RegisterAnalyzeClick(t0.AddSeconds(3));
                bool b2 = fc.RegisterAnalyzeClick(t0.AddSeconds(20));
                bool b3 = fc.RegisterAnalyzeClick(t0.AddSeconds(40));
                Check(!b1 && !b2 && !b3, "间隔超过 4 秒不累计（" + b1 + "," + b2 + "," + b3 + "）");
                fc.Dispose();
            }
            catch (Exception ex)
            {
                Check(false, "连点计数检查异常：" + ex.GetType().Name + " / " + ex.Message);
            }

            log.AppendLine();
            log.AppendLine("[双域名与离线库]");
            try
            {
                TmdbService.SetHosts("");
                Check(TmdbService.CurrentHost.EndsWith("/3/"), "默认用内置域名（当前 " + TmdbService.CurrentHost + "）");

                TmdbService.SetHosts("https://a.example/3/, https://b.example/3/");
                Check(TmdbService.CurrentHost == "https://a.example/3/", "自定义基址按顺序生效（当前 " + TmdbService.CurrentHost + "）");
                TmdbService.SetHosts("");

                // 季集序列化
                TmdbShow st = new TmdbShow();
                st.Seasons.Add(new SeasonInfo(1, 24));
                st.Seasons.Add(new SeasonInfo(2, 12));
                string enc = TmdbService.SeasonsToString(st);
                List<SeasonInfo> dec = TmdbService.SeasonsFromString(enc);
                Check(enc == "1:24,2:12" && dec.Count == 2 && dec[1].Episodes == 12, "季集序列化/反序列化（" + enc + "）");

                // 离线库：写入 → 落盘 → 重新加载 → 命中
                string offPath = Path.Combine(Path.GetTempPath(), "rn_off_" + Guid.NewGuid().ToString("N").Substring(0, 6) + ".txt");
                OfflineDb.Load(offPath);
                OfflineDb.Put("某个测试片名", "12345", "测试片名中文", "译名表", "1:12,2:12");
                OfflineDb.Save();
                OfflineDb.Load(offPath);
                OfflineEntry oe = OfflineDb.Find("某个测试片名");
                TmdbShow rebuilt = TmdbService.ShowFromOffline(oe);
                Check(oe != null && rebuilt != null && rebuilt.Seasons.Count == 2 && rebuilt.Name == "测试片名中文",
                    "离线库能存盘并还原季集（" + OfflineDb.Count + " 条）");

                // 用离线条目查找：即使 key 是假的也不该联网报错
                TmdbService svc3 = new TmdbService("00000000000000000000000000000000");
                TmdbShow got3 = svc3.Lookup("某个测试片名");
                Check(got3 != null && got3.Name == "测试片名中文", "离线命中时不发网络请求（拿到 " + (got3 == null ? "null" : got3.Name) + "）");

                // 导入
                string offPath2 = Path.Combine(Path.GetTempPath(), "rn_off2_" + Guid.NewGuid().ToString("N").Substring(0, 6) + ".txt");
                File.WriteAllText(offPath2, "导入片名\t999\t导入中文名\t别名表\t1:6\n", new UTF8Encoding(false));
                int added = OfflineDb.Import(offPath2);
                Check(added == 1 && OfflineDb.Find("导入片名") != null, "导入离线库（新增 " + added + " 条）");
                OfflineDb.Load(offPath);
            }
            catch (Exception ex)
            {
                Check(false, "双域名/离线库检查异常：" + ex.GetType().Name + " / " + ex.Message);
            }

            log.AppendLine();
            log.AppendLine("[缓存与对照表]");
            try
            {
                TmdbService svc = new TmdbService("0123456789abcdef0123456789abcdef");
                System.Reflection.FieldInfo cf = typeof(TmdbService).GetField("cache",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                System.Collections.IDictionary dict = (System.Collections.IDictionary)cf.GetValue(svc);
                dict.Add("__probe__", null);
                svc.Key = "0123456789abcdef0123456789abcdef";      // 同一个 Key 不该清
                Check(dict.Count == 1, "重复设置同一个 Key 不清缓存");
                svc.Key = "ffffffffffffffffffffffffffffffff";        // 换 Key 必须清
                Check(dict.Count == 0, "换 Key 后缓存被清空（原来这里恒不清）");
            }
            catch (Exception ex)
            {
                Check(false, "缓存检查异常：" + ex.Message);
            }

            try
            {
                string mp = Path.Combine(Path.GetTempPath(), "rn_titlemap_test.ini");
                Dictionary<string, string> m1 = new Dictionary<string, string>();
                m1["原标题 A"] = "想用的中文名";
                TitleMap.Save(mp, m1);
                Dictionary<string, string> m2 = TitleMap.Load(mp);
                Check(m2.Count == 1 && m2["原标题 A"] == "想用的中文名", "片名对照表保存/读取一致");
                try { File.Delete(mp); } catch { }
            }
            catch (Exception ex)
            {
                Check(false, "对照表检查异常：" + ex.Message);
            }

            log.AppendLine();
            log.AppendLine("[文件操作与配置]");
            string dir = FindWritableDir(exePath);
            if (dir == null)
            {
                Check(false, "找不到可写目录（临时目录 / 程序目录 / AppData 都不让写），可能是沙箱环境");
            }
            else
            {
                log.AppendLine("  工作目录：" + dir);
                RunFileTests(dir);
            }

            log.AppendLine();
            log.AppendLine("[界面]");
            try
            {
                using (RenameForm f = new RenameForm())
                {
                    System.Windows.Forms.DataGridView g = (System.Windows.Forms.DataGridView)
                        typeof(RenameForm).GetField("grid", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(f);
                    Check(g != null, "窗体构造成功，表格已创建");
                    Check(g != null && g.Columns.Count == 5, "表格 5 列（勾选/原名/新名/状态/详情）");
                    if (g != null)
                    {
                        Check(g.AlternatingRowsDefaultCellStyle.BackColor != g.DefaultCellStyle.BackColor, "隔行底色已设置");
                        List<string> files = new List<string>();
                        files.Add(Path.Combine(dir ?? ".", "[ANi] 用【循環利息】強制收回借出的魔力 - 06 [1080P][Baha][WEB-DL][AAC AVC][CHT].mp4"));
                        files.Add(Path.Combine(dir ?? ".", "佐佐木與文鳥小嗶.S02E01.1080P.Baha.WEB-DL.AAC.AVC.CHT.ANi.mp4"));
                        files.Add(Path.Combine(dir ?? ".", "The.Apothecary.Diaries.S03E01.1080p.NF.WEB-DL.AAC2.0.H.264-VARYG.mkv"));
                        typeof(RenameForm).GetMethod("FillRows", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance,
                            null, new Type[] { typeof(List<string>) }, null)
                            .Invoke(f, new object[] { files });
                        Check(g.Rows.Count == 3, "填入 3 行（实际 " + g.Rows.Count + "）");
                        if (g.Rows.Count == 3)
                        {
                            System.Windows.Forms.DataGridViewRow hit = null;
                            foreach (System.Windows.Forms.DataGridViewRow gr in g.Rows)
                                if (Convert.ToString(gr.Cells[2].Value).IndexOf("循環利息") >= 0) hit = gr;
                            Check(hit != null, "找到【循環利息】那一行");
                            if (hit != null)
                            {
                                Check(Convert.ToString(hit.Cells[2].Value).StartsWith("用【循環利息】強制收回借出的魔力.S01E06"),
                                      "新文件名列正确：" + hit.Cells[2].Value);
                                string detail = Convert.ToString(hit.Cells[4].Value);
                                Check(detail.StartsWith("S01E06"), "详情列正确：" + detail);
                                Check(detail.Length <= 70, "详情列只显示差异部分（长度 " + detail.Length + "）");
                            }
                            bool statusOk = false;
                            foreach (System.Windows.Forms.DataGridViewRow gr in g.Rows)
                                if (Convert.ToString(gr.Cells[3].Value).Length > 0) statusOk = true;
                            Check(statusOk, "状态列每行都有内容");
                        }
                        CheckGridPixels(g);
                    }
                }
            }
            catch (Exception ex)
            {
                Check(false, "界面：" + ex.Message);
            }

            // 清理本次自检新建的临时目录，别把 %TEMP% 堆满
            try
            {
                foreach (string d1 in Directory.GetDirectories(Path.GetTempPath(), "rn_*"))
                {
                    if (tmpBefore.Contains(d1)) continue;
                    try { Directory.Delete(d1, true); } catch { }
                }
            }
            catch { }

            log.AppendLine();
            log.AppendLine(fails == 0 ? "全部通过" : ("失败 " + fails + " 项"));
            try
            {
                File.WriteAllText(Path.Combine(Path.GetDirectoryName(exePath), "selftest.log"), log.ToString(), new UTF8Encoding(false));
            }
            catch { }
            return fails == 0 ? 0 : 1;
        }

        static void RunFileTests(string dirIn)
        {
            string dir = Path.Combine(dirIn, "rn_selftest_" + Guid.NewGuid().ToString("N").Substring(0, 6));
            try
            {
                Directory.CreateDirectory(dir);
                string old1 = Path.Combine(dir, "[ANi] 用【循環利息】強制收回借出的魔力 - 06 [1080P][Baha][WEB-DL][AAC AVC][CHT].mp4");
                string new1 = Path.Combine(dir, "用【循環利息】強制收回借出的魔力.S01E06.1080P.Baha.WEB-DL.AAC.AVC.CHT.ANi.mp4");
                File.WriteAllText(old1, "x");

                List<string[]> pairs = new List<string[]>();
                pairs.Add(new string[] { old1, new1 });
                int fail; List<string> errs;
                List<string[]> done = RenameOps.Apply(pairs, out fail, out errs);
                Check(done.Count == 1 && fail == 0, "改名成功" + (errs.Count > 0 ? "（" + errs[0] + "）" : ""));
                Check(File.Exists(new1) && !File.Exists(old1), "文件名已替换");

                string hp = Path.Combine(dir, "重命名历史.log");
                History.Append(hp, done, dir);
                List<HistoryBatch> h = History.Load(hp);
                Check(h.Count == 1 && h[0].Files.Count == 1, "历史写入可读回");

                List<string[]> back = new List<string[]>();
                back.Add(new string[] { done[0][1], done[0][0] });
                List<string[]> undone = RenameOps.Apply(back, out fail, out errs);
                Check(undone.Count == 1 && File.Exists(old1), "撤销恢复原名");

                // 历史里只记了文件名（老格式）也要能撤销
                string dir2 = Path.Combine(dir, "sub");
                Directory.CreateDirectory(dir2);
                string keepOld = Path.Combine(dir2, "原名 文件.mp4");
                string keepNew = Path.Combine(dir2, "改名 之后.mp4");
                File.WriteAllText(keepOld, "x");
                List<string[]> p2 = new List<string[]>();
                p2.Add(new string[] { keepOld, keepNew });
                int f2; List<string> e2;
                List<string[]> d2 = RenameOps.Apply(p2, out f2, out e2);
                string hp2 = Path.Combine(dir, "hist_sub.log");
                History.Append(hp2, d2, dir2);
                List<HistoryBatch> hb = History.Load(hp2);
                bool resolved = hb.Count == 1 && History.FullPath(hb[0].Folder, hb[0].Files[0][1]) == keepNew;
                Check(resolved, "历史里存的是完整路径，可反查出新文件（" + (hb.Count > 0 ? hb[0].Files[0][1] : "") + "）");

                string nameOnly = Path.GetFileName(keepNew);
                Check(History.FullPath(hb[0].Folder, nameOnly) == keepNew, "老格式（只有文件名）也能补成完整路径");

                List<string[]> back2 = new List<string[]>();
                back2.Add(new string[] { History.FullPath(hb[0].Folder, hb[0].Files[0][1]),
                                         History.FullPath(hb[0].Folder, hb[0].Files[0][0]) });
                int f3; List<string> e3;
                List<string[]> d3 = RenameOps.Apply(back2, out f3, out e3);
                Check(d3.Count == 1 && File.Exists(keepOld), "按历史撤销能真正恢复原文件名");

                Settings s = new Settings();
                s.Template = "{title}.{se}{tags}.{group}";
                s.TmdbKey = "0123456789abcdef0123456789abcdef";
                string sp = Path.Combine(dir, "settings.ini");
                s.Save(sp);
                Settings s2 = Settings.Load(sp);
                Check(s2.Template == s.Template && s2.TmdbKey == s.TmdbKey, "settings.ini 保存/读取一致");
            }
            catch (Exception ex)
            {
                Check(false, "异常：" + ex.Message);
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch { }
            }
        }

        /// <summary>把表格真正画一次，按像素检查：色块有没有差别、横竖表格线有没有画出来。</summary>
        static void CheckGridPixels(System.Windows.Forms.DataGridView g)
        {
            try
            {
                for (int i = 1; i < g.Columns.Count; i++)
                {
                    g.Columns[i].AutoSizeMode = System.Windows.Forms.DataGridViewAutoSizeColumnMode.None;
                    g.Columns[i].Width = 180;
                }
                System.Windows.Forms.Form owner = g.FindForm();
                if (owner != null)
                {
                    owner.ClientSize = new System.Drawing.Size(1200, 360);
                    owner.PerformLayout();
                }
                g.Size = new System.Drawing.Size(1000, 160);
                g.CreateControl();
                g.PerformLayout();
                System.Windows.Forms.Application.DoEvents();

                using (System.Drawing.Bitmap bmp = new System.Drawing.Bitmap(g.Width, g.Height))
                {
                    using (System.Drawing.Graphics gr = System.Drawing.Graphics.FromImage(bmp))
                    {
                        gr.Clear(System.Drawing.Color.White);
                        System.Reflection.MethodInfo onPaint = typeof(System.Windows.Forms.Control).GetMethod("OnPaint",
                            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance, null,
                            new Type[] { typeof(System.Windows.Forms.PaintEventArgs) }, null);
                        onPaint.Invoke(g, new object[] { new System.Windows.Forms.PaintEventArgs(gr, new System.Drawing.Rectangle(0, 0, g.Width, g.Height)) });
                    }
                    System.Drawing.Rectangle r0 = g.GetCellDisplayRectangle(1, 0, false);
                    System.Drawing.Rectangle r1 = g.GetCellDisplayRectangle(1, 1, false);
                    if (r0.Width < 30 || r1.Height < 10) { log.AppendLine("  SKIP  表格未布局（无界面环境），跳过像素检查"); return; }
                    System.Drawing.Color lineH = bmp.GetPixel(r0.Left + 30, r0.Bottom - 1);
                    System.Drawing.Color lineV = bmp.GetPixel(r0.Right - 1, r0.Top + 5);
                    System.Drawing.Color c0 = bmp.GetPixel(r0.Left + 4, r0.Top + 4);
                    System.Drawing.Color c1 = bmp.GetPixel(r1.Left + 4, r1.Top + 4);

                    Check(lineH.R < 235 && lineH.B < 235, "行分隔线画出来了（" + lineH + "）");
                    Check(lineV.R < 235 && lineV.B < 235, "列分隔线画出来了（" + lineV + "）");
                    Check(c0 != c1, "隔行色块有差别（" + c0 + " / " + c1 + "）");
                }
            }
            catch (Exception ex)
            {
                Check(false, "像素检查异常：" + ex.Message);
            }
        }

        /// <summary>找一个真的能写的目录：临时目录 → 程序目录 → LocalAppData → AppData。</summary>
        static string FindWritableDir(string exePath)
        {
            List<string> cands = new List<string>();
            try { cands.Add(Path.GetTempPath()); } catch { }
            try { cands.Add(Path.GetDirectoryName(exePath)); } catch { }
            try { cands.Add(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)); } catch { }
            try { cands.Add(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)); } catch { }
            for (int i = 0; i < cands.Count; i++)
            {
                string d = cands[i];
                if (string.IsNullOrEmpty(d) || !Directory.Exists(d)) continue;
                try
                {
                    string probe = Path.Combine(d, "__st_" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".tmp");
                    File.WriteAllText(probe, "x");
                    File.Delete(probe);
                    return d;
                }
                catch { }
            }
            return null;
        }
    }
}
