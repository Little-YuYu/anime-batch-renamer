using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace AnimeRenamer
{
    public class Row
    {
        public string OldFull;
        public string OldName;
        public string NewName = "";
        public string Status = "";
        public bool Checked;
        public NameResult Info;
        public string TmdbTitle = "";
        public bool TitleFromMap;      // 标题来自「片名对照表」，分析时不许被 TMDB 覆盖
        public string TmdbNote = "";
        public int TmdbSeason = -1;
        public int TmdbEpisode = -1;
        public DateTime FileTime;
        public int UiColorArgb = -1;   // 上一次写入的行颜色/提示（避免重复设样式）
        public string UiTip = "";
        // 原始解析结果（第一次解析得到的，永远不被 TMDB 覆盖，避免反复点分析时层层套娃）
        public string OrigTitle = "";
        public bool IsMovie;
        public bool MovieCandidate;
        public int MovieYear;
        public int OrigSeason = -1;
        public int OrigEpisode = -1;
        public bool OrigExplicitSE;
        public bool Manual;
        public bool CheckedManual;   // 用户手动点过勾选框，之后不再自动改
        internal DataGridViewRow GridRow;   // 对应的表格行，避免每次更新都全表扫
    }

    public class ParsedName
    {
        public string Title;
        public int FileSeason;
        public int FileEpisode;
        public bool ExplicitSE;
    }

    public partial class RenameForm : Form
    {
        // 控件
        TabControl tabs;
        TabPage tabFiles, tabText;
        TextBox txtPath, txtTpl, txtKey, txtIn, txtOut;
        NumericUpDown numSeason, numEpW;
        CheckBox chkReorder, chkDropContainer, chkUseFolder, chkSubDirs, chkSimp,
                   chkTmdbSeason, chkTmdbTitle, chkTmdbAuto;
        DataGridView grid;
        Label status;
        Button btnPick, btnRefresh, btnRename, btnUndo, btnHistory, btnCheckAll,
               btnCheckTodo, btnUncheckAll, btnOpen, btnTplDefault, btnTmdb, btnManual,
               btnApplyTitle, btnConvert, btnCopyOut, btnClearText, btnExportDb, btnImportDb;
        internal bool sortAsc = true;
        internal int sortColumn = 1;          // 当前排序列：1=原名 2=新名 3=状态 4=详情(季集)


        // 状态
        Settings cfg;
        string cfgPath;
        internal List<Row> rows = new List<Row>();
        internal int DataVersion = 0;   // 行数据版本号：WPF 列表只有它变了才重建（日志不变）
        internal DataGridView Grid { get { return grid; } }
        // 给自检用：直接触发真实按钮的 Click，验证"接线"没断
        /// <summary>自检用：直接触发按钮的 Click（窗体没显示时 PerformClick 不生效）。</summary>
        internal void ClickForTest(Button b)
        {
            if (b == null) return;
            System.Reflection.MethodInfo m = typeof(Button).GetMethod("OnClick",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            if (m != null) m.Invoke(b, new object[] { EventArgs.Empty });
        }

        internal Button BtnCheckAll { get { return btnCheckAll; } }
        internal Button BtnCheckTodo { get { return btnCheckTodo; } }
        internal Button BtnUncheckAll { get { return btnUncheckAll; } }
        TmdbService tmdb;
        bool loading;
        bool analyzing;
        volatile bool analysisAbort;    // 取消 TMDB 分析
        volatile bool analysisPause;    // 暂停 TMDB 分析
        int analysisTotal;              // 本轮标题总数
        int analysisShown;              // 日志里最后一次显示的进度
        string cwdOverride;
        Icon iconSmall;
        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Auto)]
        static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
        const int WM_SETICON = 0x0080;
        const int WM_SETREDRAW = 0x000B;
        const int ICON_SMALL = 0;
        const int ICON_BIG = 1;

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            // WinForms 只会把 32x32 塞给窗口，小图标（任务栏 / 任务管理器）是它缩出来的，会糊。
            // 这里把 16x16 那张直接交给窗口，跟资源管理器里看到的一致。
            try
            {
                IntPtr small = iconSmall != null ? iconSmall.Handle : IntPtr.Zero;
                if (small != IntPtr.Zero) SendMessage(Handle, WM_SETICON, (IntPtr)ICON_SMALL, small);
                if (Icon != null) SendMessage(Handle, WM_SETICON, (IntPtr)ICON_BIG, Icon.Handle);
            }
            catch { }
        }

        public RenameForm()
        {
            cwdOverride = SelfTestSafeWorkingDir();
            Text = AppInfo.Title + " v" + AppInfo.Version;
            // 标题栏 / 任务栏 / 任务管理器用嵌入的图标
            try
            {
                System.IO.Stream st = typeof(RenameForm).Assembly.GetManifestResourceStream("app.ico");
                if (st != null)
                {
                    using (st)
                    {
                        Icon = new Icon(st);
                        iconSmall = new Icon(st, 16, 16);
                    }
                }
            }
            catch { }
            Font = new Font("Microsoft YaHei UI", 9f);
            ClientSize = new Size(1180, 700);
            MinimumSize = new Size(960, 560);
            StartPosition = FormStartPosition.CenterScreen;
            // 这个隐藏窗体从不显示，不需要拖放；OLE 拖放已在 WPF 侧改成 WM_DROPFILES
            DoubleBuffered = true;

            ResolveConfigPath();
            cfg = Settings.Load(cfgPath);
            tmdb = new TmdbService(cfg.TmdbKey);
            TmdbService.PreferSimplified = cfg.Simplified;
            TmdbService.NeedSeasonNames = cfg.SeasonByName;
            TmdbService.SetHosts(cfg.TmdbApi);          // 空=用内置两个域名
            try { OfflineDb.Load(OfflineDbPath); } catch { }

            BuildUi();
            WireEvents();
            LoadSettingsToUi();

            if (!string.IsNullOrEmpty(cfg.Folder) && !AppInfo.Selftest)   // 不在 UI 线程对 SMB 做 Directory.Exists；自检时不自动扫描真实目录
            {
                txtPath.Text = cfg.Folder;
                var backendHandle = Handle;
                AsyncRefresh();
            }
            else
            {
                Info("请先选择包含视频文件的文件夹（也可以把文件夹直接拖进窗口）");
            }
        }

        // ------------------------------------------------------------ 配置位置

        void ResolveConfigPath()
        {
            string dir = null;
            try
            {
                string exeDir = Path.GetDirectoryName(Application.ExecutablePath);
                if (!string.IsNullOrEmpty(exeDir) && DirWritable(exeDir)) dir = exeDir;
            }
            catch { }
            if (dir == null)
            {
                string appData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AnimeRenamerModern");
                try { Directory.CreateDirectory(appData); } catch { }
                dir = appData;
            }
            cfgPath = Path.Combine(dir, "settings.ini");
        }

        string DataDir { get { return Path.GetDirectoryName(cfgPath); } }
        string HistoryPath { get { return Path.Combine(DataDir, "重命名历史.log"); } }
        string TitleMapPath { get { return Path.Combine(DataDir, "片名对照表.ini"); } }
        string TmdbLogPath { get { return Path.Combine(DataDir, "tmdb日志.txt"); } }
        string OfflineDbPath { get { return Path.Combine(DataDir, "tmdb离线库.txt"); } }
        string AnalysisCachePath { get { return Path.Combine(DataDir, "分析结果缓存.txt"); } }

        static bool DirWritable(string dir)
        {
            try
            {
                string probe = Path.Combine(dir, "__w_" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".tmp");
                File.WriteAllText(probe, "x");
                File.Delete(probe);
                return true;
            }
            catch { return false; }
        }

        // ------------------------------------------------------------ 界面

        void BuildUi()
        {
            tabs = new TabControl();
            tabs.Dock = DockStyle.Fill;
            tabFiles = new TabPage("文件重命名");
            tabText = new TabPage("文本批量转换");
            tabs.TabPages.Add(tabFiles);
            tabs.TabPages.Add(tabText);
            Controls.Add(tabs);

            BuildFilesTab();
            BuildTextTab();

            status = new Label();
            status.Dock = DockStyle.Bottom;
            status.Height = 26;
            status.TextAlign = ContentAlignment.MiddleLeft;
            status.Padding = new Padding(8, 0, 8, 0);
            status.BackColor = SystemColors.Control;
            Controls.Add(status);
        }

        Button NewBtn(Control parent, string text, int x, int y, int w)
        {
            Button b = new Button();
            b.Text = text;
            b.SetBounds(x, y, w, 28);
            b.UseVisualStyleBackColor = true;
            parent.Controls.Add(b);
            return b;
        }

        void BuildFilesTab()
        {
            int y = 10;

            Label l1 = new Label(); l1.Text = "文件夹"; l1.SetBounds(10, y + 4, 52, 20); tabFiles.Controls.Add(l1);
            txtPath = new TextBox(); txtPath.SetBounds(66, y, 640, 26); tabFiles.Controls.Add(txtPath);
            btnPick = NewBtn(tabFiles, "选择文件夹", 712, y - 1, 92);
            btnRefresh = NewBtn(tabFiles, "刷新预览", 810, y - 1, 92);
            btnOpen = NewBtn(tabFiles, "打开目录", 908, y - 1, 86);
            y += 36;

            Label l2 = new Label(); l2.Text = "命名模板"; l2.SetBounds(10, y + 4, 62, 20); tabFiles.Controls.Add(l2);
            txtTpl = new TextBox(); txtTpl.SetBounds(76, y, 420, 26); tabFiles.Controls.Add(txtTpl);
            btnTplDefault = NewBtn(tabFiles, "恢复默认", 502, y - 1, 80);

            Label l3 = new Label(); l3.Text = "默认季号"; l3.SetBounds(596, y + 4, 62, 20); tabFiles.Controls.Add(l3);
            numSeason = new NumericUpDown(); numSeason.SetBounds(662, y, 52, 26);
            numSeason.Minimum = 0; numSeason.Maximum = 99; tabFiles.Controls.Add(numSeason);

            Label l4 = new Label(); l4.Text = "集数位数"; l4.SetBounds(724, y + 4, 62, 20); tabFiles.Controls.Add(l4);
            numEpW = new NumericUpDown(); numEpW.SetBounds(790, y, 46, 26);
            numEpW.Minimum = 1; numEpW.Maximum = 4; tabFiles.Controls.Add(numEpW);
            y += 34;

            chkReorder = NewChk("按标准顺序重排规格", 10, y);
            chkDropContainer = NewChk("省略与扩展名重复的容器", 190, y);
            chkUseFolder = NewChk("文件名没中文时用文件夹名补", 370, y);
            chkSubDirs = NewChk("包含子文件夹", 600, y);
            chkSimp = NewChk("中文名优先简体（不勾=优先繁体，都不转）", 700, y);

            y += 30;

            chkTmdbSeason = NewChk("TMDB 分析", 10, y);
            chkTmdbTitle = NewChk("用 TMDB 中文名", 160, y);
            chkTmdbAuto = NewChk("载入后自动分析", 300, y);
            Label l5 = new Label(); l5.Text = "TMDB Key"; l5.SetBounds(452, y + 3, 70, 20); tabFiles.Controls.Add(l5);
            txtKey = new TextBox(); txtKey.SetBounds(524, y, 320, 26); txtKey.UseSystemPasswordChar = false;
            tabFiles.Controls.Add(txtKey);
            btnExportDb = NewBtn(tabFiles, "导出库", 852, y - 1, 78);
            btnImportDb = NewBtn(tabFiles, "导入库", 936, y - 1, 78);
            y += 36;

            // 每三个一组，组内间距 6，组间 30
            int bx = 10;
            const int gapIn = 6, gapGroup = 30;
            btnCheckAll = NewBtn(tabFiles, "全选", bx, y, 72); bx += 72 + gapIn;
            btnCheckTodo = NewBtn(tabFiles, "全选（除已符合）", bx, y, 140); bx += 140 + gapIn;
            btnUncheckAll = NewBtn(tabFiles, "取消全选", bx, y, 90); bx += 90 + gapGroup;
            btnTmdb = NewBtn(tabFiles, "TMDB 分析", bx, y, 96); bx += 96 + gapIn;
            btnManual = NewBtn(tabFiles, "手动改选中项", bx, y, 116); bx += 116 + gapIn;
            btnApplyTitle = NewBtn(tabFiles, "统一标题：套用到勾选", bx, y, 176); bx += 176 + gapGroup;
            btnRename = NewBtn(tabFiles, "开始重命名", bx, y, 110); bx += 110 + gapIn;
            btnUndo = NewBtn(tabFiles, "撤销上次", bx, y, 96); bx += 96 + gapIn;
            btnHistory = NewBtn(tabFiles, "重命名历史", bx, y, 100);
            y += 34;

            grid = new DataGridView();
            grid.SetBounds(10, y, 1088, 0);
            grid.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;
            grid.AllowUserToAddRows = false;
            grid.AllowUserToDeleteRows = false;
            grid.AllowUserToResizeRows = false;
            grid.AllowUserToOrderColumns = false;
            grid.RowHeadersVisible = false;
            grid.MultiSelect = true;
            grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            grid.BackgroundColor = Color.White;
            grid.BorderStyle = BorderStyle.FixedSingle;
            grid.EnableHeadersVisualStyles = false;
            grid.ColumnHeadersHeight = 28;
            grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
            grid.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(232, 238, 247);
            grid.ColumnHeadersDefaultCellStyle.ForeColor = Color.FromArgb(32, 48, 72);
            grid.ColumnHeadersDefaultCellStyle.Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold);
            grid.ColumnHeadersDefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleLeft;
            grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single;
            // 表格线自己画：系统的 1px 边框在高 DPI 下会细到看不见
            grid.CellBorderStyle = DataGridViewCellBorderStyle.None;
            grid.CellPainting += GridCellPainting;
            grid.GridColor = Color.FromArgb(146, 158, 178);
            grid.RowTemplate.Height = 25;
            grid.DefaultCellStyle.BackColor = Color.White;
            grid.DefaultCellStyle.SelectionBackColor = Color.FromArgb(198, 220, 246);
            grid.DefaultCellStyle.SelectionForeColor = Color.FromArgb(20, 20, 20);
            grid.DefaultCellStyle.Padding = new Padding(2, 0, 2, 0);
            // 每隔一行一块浅蓝底，便于横向对齐
            grid.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(228, 238, 250);
            grid.AlternatingRowsDefaultCellStyle.SelectionBackColor = Color.FromArgb(188, 212, 242);
            grid.EditMode = DataGridViewEditMode.EditOnEnter;
            // 开双缓冲，排序/刷新时不闪
            try
            {
                System.Reflection.PropertyInfo db = typeof(DataGridView).GetProperty("DoubleBuffered",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                if (db != null) db.SetValue(grid, true, null);
            }
            catch { }

            DataGridViewCheckBoxColumn c0 = new DataGridViewCheckBoxColumn();
            c0.HeaderText = "";
            c0.Width = 30;
            c0.Resizable = DataGridViewTriState.False;
            c0.SortMode = DataGridViewColumnSortMode.NotSortable;
            grid.Columns.Add(c0);

            grid.Columns.Add(MakeCol("原文件名", 30, ""));
            grid.Columns.Add(MakeCol("新文件名", 34, ""));
            {
                // 状态列：默认给够宽 + 允许拖动 + 只按内容自适应，避免「跳过：没识别出集数」被截成半截
                DataGridViewTextBoxColumn cStatus = new DataGridViewTextBoxColumn();
                cStatus.HeaderText = "状态";
                cStatus.ReadOnly = true;
                cStatus.SortMode = DataGridViewColumnSortMode.NotSortable;
                cStatus.AutoSizeMode = DataGridViewAutoSizeColumnMode.None;
                cStatus.Width = 170;
                cStatus.MinimumWidth = 110;
                cStatus.Resizable = DataGridViewTriState.True;
                cStatus.MinimumWidth = 110;
                grid.Columns.Add(cStatus);
            }
            grid.Columns.Add(MakeCol("详情（季集 · 季号来源 · 改）", 36, ""));
            for (int i = 1; i < grid.Columns.Count; i++)
            {
                grid.Columns[i].ReadOnly = true;
                grid.Columns[i].SortMode = DataGridViewColumnSortMode.Programmatic;
            }
            grid.ColumnHeaderMouseClick += new DataGridViewCellMouseEventHandler(Grid_HeaderClick);
            tabFiles.Controls.Add(grid);
            tabFiles.Resize += delegate { LayoutList(y); };
            LayoutList(y);
            UpdateSortGlyphs();
        }

        int listTop;
        void LayoutList(int top)
        {
            listTop = top;
            grid.SetBounds(10, top, Math.Max(200, tabFiles.ClientSize.Width - 24),
                Math.Max(80, tabFiles.ClientSize.Height - top - 10));
        }

        static readonly Color StripeColor = Color.FromArgb(228, 238, 250);
        static readonly Color LineColor = Color.FromArgb(146, 158, 178);
        static readonly Color SelectedBg = Color.FromArgb(196, 219, 246);

        /// <summary>自绘单元格：隔行色块 + 横竖表格线（线宽随 DPI 缩放）。</summary>
        void GridCellPainting(object sender, DataGridViewCellPaintingEventArgs e)
        {
            if (e.RowIndex < 0 || e.ColumnIndex < 0) return;
            DataGridView g = (DataGridView)sender;
            Rectangle b = e.CellBounds;
            bool selected = (e.State & DataGridViewElementStates.Selected) != 0;
            Color bg = selected ? SelectedBg : (e.RowIndex % 2 == 1 ? StripeColor : Color.White);

            using (SolidBrush brush = new SolidBrush(bg))
                e.Graphics.FillRectangle(brush, b);

            e.Paint(b, DataGridViewPaintParts.ContentForeground);

            int th = 1;
            try { th = Math.Max(1, (int)Math.Round(e.Graphics.DpiX / 96.0)); } catch { }
            using (Pen pen = new Pen(LineColor, th))
            {
                int right = b.Right - th;
                int bottom = b.Bottom - th;
                e.Graphics.DrawLine(pen, right, b.Top, right, b.Bottom);
                e.Graphics.DrawLine(pen, b.Left, bottom, b.Right, bottom);
                if (e.ColumnIndex == 0) e.Graphics.DrawLine(pen, b.Left, b.Top, b.Left, b.Bottom);
                if (e.RowIndex == 0) e.Graphics.DrawLine(pen, b.Left, b.Top, b.Right, b.Top);
            }
            e.Handled = true;
        }

        DataGridViewTextBoxColumn MakeCol(string header, int fillWeight, string fixedWidth)
        {
            DataGridViewTextBoxColumn c = new DataGridViewTextBoxColumn();
            c.HeaderText = header;
            c.ReadOnly = true;
            c.SortMode = DataGridViewColumnSortMode.NotSortable;
            if (fillWeight > 0)
            {
                c.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
                c.FillWeight = fillWeight;
            }
            else
            {
                c.AutoSizeMode = DataGridViewAutoSizeColumnMode.None;
                c.Width = int.Parse(fixedWidth);
                c.Resizable = DataGridViewTriState.False;
            }
            return c;
        }

        CheckBox NewChk(string text, int x, int y)
        {
            CheckBox c = new CheckBox();
            c.Text = text;
            c.SetBounds(x, y, 180, 24);
            c.AutoSize = true;
            tabFiles.Controls.Add(c);
            return c;
        }

        void BuildTextTab()
        {
            Label l = new Label();
            l.Text = "把原始标题整列粘贴到左边（每行一条），点「转换」得到新名字。";
            l.SetBounds(10, 10, 700, 22);
            tabText.Controls.Add(l);

            txtIn = new TextBox();
            txtIn.Multiline = true; txtIn.ScrollBars = ScrollBars.Both; txtIn.WordWrap = false;
            txtIn.Font = new Font("Consolas", 9f);
            txtIn.SetBounds(10, 38, 520, 400);
            txtIn.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Bottom;
            txtIn.AcceptsReturn = true;
            tabText.Controls.Add(txtIn);

            txtOut = new TextBox();
            txtOut.Multiline = true; txtOut.ScrollBars = ScrollBars.Both; txtOut.WordWrap = false;
            txtOut.Font = new Font("Consolas", 9f);
            txtOut.SetBounds(620, 38, 520, 400);
            txtOut.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;
            tabText.Controls.Add(txtOut);

            btnConvert = NewBtn(tabText, "转换", 540, 38, 72);
            btnConvert.Anchor = AnchorStyles.Top;
            btnCopyOut = NewBtn(tabText, "复制结果", 540, 72, 72);
            btnCopyOut.Anchor = AnchorStyles.Top;
            btnClearText = NewBtn(tabText, "清空", 540, 106, 72);
            btnClearText.Anchor = AnchorStyles.Top;
        }

        void WireEvents()
        {
            btnPick.Click += delegate { PickFolder(); };
            btnRefresh.Click += delegate { AsyncRefresh(); };
            btnOpen.Click += delegate { OpenFolder(); };
            btnTplDefault.Click += delegate { txtTpl.Text = "{title}.{se}{tags}.{group}"; ApplyOptions(); };
            btnRename.Click += delegate { DoRename(); };
            btnUndo.Click += delegate { DoUndo(); };
            btnHistory.Click += delegate { ShowHistory(); };
            btnCheckAll.Click += delegate { SetAllChecked(true, false); };
            btnCheckTodo.Click += delegate { SetAllChecked(true, true); };
            btnUncheckAll.Click += delegate { SetAllChecked(false, false); };
            btnTmdb.Click += delegate { DesktopTmdbClick(); };
            btnManual.Click += delegate { ManualEdit(); };
            btnExportDb.Click += delegate
            {
                SaveFileDialog sd = new SaveFileDialog();
                sd.Filter = "离线库 (*.txt)|*.txt|所有文件 (*.*)|*.*";
                sd.FileName = "tmdb离线库.txt";
                if (sd.ShowDialog(DesktopOwner ?? this) != DialogResult.OK) return;
                if (OfflineDb.Export(sd.FileName)) Info("已导出离线库：" + OfflineDb.Count + " 条");
                else Info("导出失败（可能还没有任何记录）");
            };
            btnImportDb.Click += delegate
            {
                OpenFileDialog od = new OpenFileDialog();
                od.Filter = "离线库 (*.txt)|*.txt|所有文件 (*.*)|*.*";
                if (od.ShowDialog(DesktopOwner ?? this) != DialogResult.OK) return;
                int added = OfflineDb.Import(od.FileName);
                Info("已导入离线库：新增 " + added + " 条，现有 " + OfflineDb.Count + " 条");
            };
            btnApplyTitle.Click += delegate { ApplyTitleToChecked(); };
            btnConvert.Click += delegate { ConvertText(); };
            btnCopyOut.Click += delegate { CopyOut(); };
            btnClearText.Click += delegate { txtIn.Text = ""; txtOut.Text = ""; };

            txtPath.TextChanged += delegate { if (!loading) ApplyOptions(); };
            txtTpl.TextChanged += delegate { if (!loading) ApplyOptions(); };
            numSeason.ValueChanged += delegate { if (!loading) ApplyOptions(); };
            numEpW.ValueChanged += delegate { if (!loading) ApplyOptions(); };
            chkReorder.CheckedChanged += delegate { if (!loading) ApplyOptions(); };
            chkDropContainer.CheckedChanged += delegate { if (!loading) ApplyOptions(); };
            chkUseFolder.CheckedChanged += delegate { if (!loading) ApplyOptions(); };
            chkSubDirs.CheckedChanged += delegate { if (!loading) { ApplyOptions(); AsyncRefresh(); } };
            chkSimp.CheckedChanged += delegate
            {
                if (loading) return;
                TmdbService.PreferSimplified = chkSimp.Checked;
                ApplyOptions();
            };
            chkTmdbSeason.CheckedChanged += delegate { if (!loading) ApplyOptions(); };
            chkTmdbTitle.CheckedChanged += delegate { if (!loading) ApplyOptions(); };

            grid.CurrentCellDirtyStateChanged += delegate
            {
                if (grid.IsCurrentCellDirty) grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
            };
            grid.CellValueChanged += delegate(object s, DataGridViewCellEventArgs e)
            {
                if (loading || e.RowIndex < 0 || e.ColumnIndex != 0) return;
                DataGridViewRow gr = grid.Rows[e.RowIndex];
                Row r = gr.Tag as Row;
                if (r == null) return;


                object v = gr.Cells[0].Value;
                r.Checked = v != null && v != DBNull.Value && Convert.ToBoolean(v);
                r.CheckedManual = true;   // 用户手动改过，自动勾选逻辑不再覆盖
            };
            grid.CellDoubleClick += delegate(object s, DataGridViewCellEventArgs e)
            {
                if (e.RowIndex < 0 || e.ColumnIndex < 1) return;   // 点在列头/勾选列上不算
                ManualEdit();
            };

            DragEnter += delegate(object s, DragEventArgs e)
            {
                if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy;
            };
            DragDrop += delegate(object s, DragEventArgs e)
            {
                string[] files = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (files == null || files.Length == 0) return;
                string p = files[0];
                if (File.Exists(p)) p = Path.GetDirectoryName(p);
                if (Directory.Exists(p)) { txtPath.Text = p; AsyncRefresh(); }
            };

            FormClosing += delegate { CancelDesktopScan(false); SaveSettingsFromUi(); };
        }

        void LoadSettingsToUi()
        {
            loading = true;
            txtPath.Text = cfg.Folder;
            txtTpl.Text = cfg.Template;
            numSeason.Value = Clamp(cfg.Season, 0, 99);
            numEpW.Value = Clamp(cfg.EpWidth, 1, 4);
            chkReorder.Checked = cfg.Reorder;
            chkDropContainer.Checked = cfg.DropContainer;
            chkUseFolder.Checked = cfg.UseFolder;
            chkSubDirs.Checked = cfg.SubDirs;
            chkSimp.Checked = cfg.Simplified;
            chkTmdbSeason.Checked = cfg.TmdbSeason;
            chkTmdbTitle.Checked = cfg.TmdbTitle;
            chkTmdbAuto.Checked = cfg.TmdbAuto;
            txtKey.Text = cfg.TmdbKey;
            if (!string.IsNullOrEmpty(cfg.WinSize))
            {
                string[] p = cfg.WinSize.Split('x');
                int w, h;
                if (p.Length == 2 && int.TryParse(p[0], out w) && int.TryParse(p[1], out h) && w > 400 && h > 300)
                    ClientSize = new Size(w, h);
            }
            if (!string.IsNullOrEmpty(cfg.WinPos))
            {
                string[] p = cfg.WinPos.Split(',');
                int x, yy;
                if (p.Length == 2 && int.TryParse(p[0], out x) && int.TryParse(p[1], out yy) && x > -10000 && yy > -10000)
                    Location = new Point(x, yy);
            }
            loading = false;
        }

        void SaveSettingsFromUi()
        {
            cfg.Folder = txtPath.Text.Trim();
            cfg.Template = string.IsNullOrEmpty(txtTpl.Text.Trim()) ? "{title}.{se}{tags}.{group}" : txtTpl.Text.Trim();
            cfg.Season = (int)numSeason.Value;
            cfg.EpWidth = (int)numEpW.Value;
            cfg.Reorder = chkReorder.Checked;
            cfg.DropContainer = chkDropContainer.Checked;
            cfg.UseFolder = chkUseFolder.Checked;
            cfg.SubDirs = chkSubDirs.Checked;
            cfg.Simplified = chkSimp.Checked;
            cfg.TmdbSeason = chkTmdbSeason.Checked;
            cfg.TmdbTitle = chkTmdbTitle.Checked;
            cfg.TmdbAuto = chkTmdbAuto.Checked;
            cfg.TmdbKey = txtKey.Text.Trim();
            cfg.TmdbApi = cfg.TmdbApi ?? "";
            cfg.WinSize = ClientSize.Width + "x" + ClientSize.Height;
            cfg.WinPos = Location.X + "," + Location.Y;
            cfg.Save(cfgPath);
        }

        static int Clamp(int v, int lo, int hi)
        {
            return v < lo ? lo : (v > hi ? hi : v);
        }

        // ------------------------------------------------------------ 预览

        NameOptions CurrentOptions(Row r)
        {
            NameOptions o = new NameOptions();
            o.Template = string.IsNullOrEmpty(txtTpl.Text.Trim()) ? "{title}.{se}{tags}.{group}" : txtTpl.Text.Trim();
            o.DefaultSeason = (int)numSeason.Value;
            o.EpWidth = (int)numEpW.Value;
            o.ReorderTags = chkReorder.Checked;
            o.DropContainerTag = chkDropContainer.Checked;
            if (r != null)
            {
                o.ExtOverride = Path.GetExtension(r.OldName);
                if (chkUseFolder.Checked)
                {
                    string dir = Path.GetDirectoryName(r.OldFull);
                    if (!string.IsNullOrEmpty(dir))
                    {
                        o.FolderTitle = NamingEngine.PrepareTitle(Path.GetFileName(dir));
                        o.FolderGroup = "";
                    }
                }
                if (r.TmdbTitle.Length > 0 && chkTmdbTitle.Checked) o.TitleOverride = r.TmdbTitle;
                if (r.TmdbSeason > 0 && chkTmdbSeason.Checked) o.SeasonOverride = r.TmdbSeason;
            }
            return o;
        }

        internal sealed class RecomputeSnap
        {
            public string Tpl;
            public int Season;
            public int EpWidth;
            public bool Reorder;
            public bool Drop;
            public bool UseFolder;
            public bool TmdbTitle;
            public bool TmdbSeason;
        }

        RecomputeSnap SnapshotRecompute()
        {
            RecomputeSnap s = new RecomputeSnap();
            s.Tpl = string.IsNullOrEmpty(txtTpl.Text.Trim()) ? "{title}.{se}{tags}.{group}" : txtTpl.Text.Trim();
            s.Season = (int)numSeason.Value;
            s.EpWidth = (int)numEpW.Value;
            s.Reorder = chkReorder.Checked;
            s.Drop = chkDropContainer.Checked;
            s.UseFolder = chkUseFolder.Checked;
            s.TmdbTitle = chkTmdbTitle.Checked;
            s.TmdbSeason = chkTmdbSeason.Checked;
            return s;
        }

        /// <summary>用一份选项快照重算一行（纯计算，可在后台线程/并行调用）。</summary>
        void RecomposeWith(Row r, RecomputeSnap s)
        {
            NameOptions o = new NameOptions();
            o.Template = s.Tpl; o.DefaultSeason = s.Season; o.EpWidth = s.EpWidth;
            o.ReorderTags = s.Reorder; o.DropContainerTag = s.Drop;
            o.ExtOverride = Path.GetExtension(r.OldName);
            if (s.UseFolder)
            {
                string dir = Path.GetDirectoryName(r.OldFull);
                if (!string.IsNullOrEmpty(dir))
                {
                    o.FolderTitle = NamingEngine.PrepareTitle(Path.GetFileName(dir));
                    o.FolderGroup = "";
                }
            }
            if (r.TmdbTitle.Length > 0 && s.TmdbTitle) o.TitleOverride = r.TmdbTitle;
            if (r.TmdbSeason > 0 && s.TmdbSeason) o.SeasonOverride = r.TmdbSeason;
            if (r.IsMovie) { o.ForceMovie = true; o.MovieYearOverride = r.MovieYear; }
            NameResult res = NamingEngine.Convert(r.OldName, o);
            if (res.Ok && r.TmdbEpisode > 0 && s.TmdbSeason)
            {
                o.SeasonOverride = r.TmdbSeason > 0 ? r.TmdbSeason : 0;
                o.EpisodeOverride = r.TmdbEpisode;
                res = NamingEngine.Convert(r.OldName, o);
            }
            r.Info = res;
            r.NewName = res.Ok ? res.NewName : "";
            if (!r.CheckedManual) r.Checked = r.NewName.Length > 0 && !NamingEngine.SameNameIgnoringOrder(r.OldName, r.NewName);
        }

        void ApplyOptions() { ApplyOptions(true); }

        void ApplyOptions(bool updateRows)
        {
            RecomputeSnap snap = SnapshotRecompute();
            Row[] arr = rows.ToArray();
            try
            {
                System.Threading.Tasks.Parallel.For(0, arr.Length, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = 6 }, delegate(int i)
                {
                    RecomposeWith(arr[i], snap);
                });
            }
            catch (Exception) { for (int i = 0; i < arr.Length; i++) RecomposeWith(arr[i], snap); }
            if (!updateRows) return;
            loading = true;
            grid.SuspendLayout();
            SetRedraw(false);
            try
            {
                foreach (Row r in rows) UpdateRow(r);
            }
            finally
            {
                SetRedraw(true);
                grid.ResumeLayout();
                loading = false;
            }
            UpdateSummary();
        }

        void Recompose(Row r)
        {
            RecomposeWith(r, SnapshotRecompute());
        }
        void UpdateRow(Row r)
        {
            DataGridViewRow gr = FindItem(r);
            if (gr == null) return;
            // 只改真正变了的单元格：几千行时逐个赋值/改样式/改 ToolTip 会非常慢
            SetCell(gr, 1, r.OldName);
            SetCell(gr, 2, r.NewName.Length > 0 ? r.NewName : "（" + r.Info.Reason + "）");
            SetCell(gr, 3, StatusOf(r));
            SetCell(gr, 4, DetailOf(r));
            bool old = loading;
            loading = true;
            if (!(gr.Cells[0].Value is bool) || (bool)gr.Cells[0].Value != r.Checked) gr.Cells[0].Value = r.Checked;
            loading = old;
            Color col = ColorOf(r);
            if (r.UiColorArgb != col.ToArgb())
            {
                gr.DefaultCellStyle.ForeColor = col;
                r.UiColorArgb = col.ToArgb();
            }
            string tip = TipOf(r);
            if (r.UiTip != tip)
            {
                gr.Cells[2].ToolTipText = tip;
                gr.Cells[4].ToolTipText = tip;
                r.UiTip = tip;
            }
            DataVersion++;
        }

        /// <summary>旧版的颜色习惯：季号来自 TMDB 用蓝色，来自文件名/默认用绿色。</summary>
        static Color ColorOf(Row r)
        {
            if (r.Info == null || !r.Info.Ok) return SystemColors.ControlText;
            if (r.NewName.Length > 0 && r.NewName == r.OldName) return SystemColors.ControlText;
            return r.TmdbSeason > 0 ? Color.FromArgb(0, 90, 170) : Color.FromArgb(26, 127, 55);
        }

        DataGridViewRow FindItem(Row r)
        {
            if (r.GridRow != null && r.GridRow.Index >= 0) return r.GridRow;
            foreach (DataGridViewRow gr in grid.Rows)
                if (gr.Tag == r) { r.GridRow = gr; return gr; }
            return null;
        }

        /// <summary>按状态列最长文本自动调宽（上限 300，免得一列吃掉半个表格）。</summary>
        /// <summary>状态列宽度：按行数据量一下，夹在 110~320 之间。</summary>
        void FitStatusColumn()
        {
            if (grid == null || grid.Columns.Count < 5) return;
            try
            {
                int maxW = 110;
                if (rows != null)
                {
                    foreach (Row rr in rows)
                    {
                        string s = StatusOf(rr);
                        if (string.IsNullOrEmpty(s)) continue;
                        int w = TextRenderer.MeasureText(s, grid.Font).Width + 30;
                        if (w > maxW) maxW = w;
                    }
                }
                if (maxW > 320) maxW = 320;
                grid.Columns[3].Width = maxW;
            }
            catch (Exception) { }
        }
        string StatusOf(Row r)
        {
            if (r.NewName.Length == 0) return "跳过：" + r.Info.Reason;
            if (NamingEngine.SameNameIgnoringOrder(r.OldName, r.NewName)) return "已符合规则";
            return "待改名";
        }

        /// <summary>旧版"状态"列的内容：S01E06 · 默认季号 · 改：老段→新段</summary>
        string DetailOf(Row r)
        {
            if (r.Info == null || !r.Info.Ok) return "";
            // 电影没有季集，别显示 S00E00
            if (r.IsMovie)
            {
                string head = "电影";
                if (r.MovieYear > 0) head += " " + r.MovieYear;
                if (!string.IsNullOrEmpty(r.TmdbTitle)) head += " · TMDB";
                // 和番剧一样报「改了什么」，只是不带 SxxExx
                string mdiff = NamingEngine.SameNameIgnoringOrder(r.OldName, r.NewName) ? "" : ShortDiff(r.OldName, r.NewName);
                if (mdiff.Length > 0) head += " · 改：" + mdiff;
                return head;
            }
            int w = (int)numEpW.Value;
            if (w < 1) w = 1;
            string se = "S" + r.Info.Season.ToString("D2") + "E" + r.Info.Episode.ToString().PadLeft(w, '0');

            string src = "";
            bool tmdbSeason = r.TmdbSeason > 0 && chkTmdbSeason.Checked && r.Info.Season == r.TmdbSeason;
            if (tmdbSeason) src = " · TMDB";
            else if (r.Info.SeasonFromDefault) src = " · 默认季号";

            // 只是标签顺序/大小写不同 → 不算改动，别显示「改：A 改成 V」误导
            string diff = NamingEngine.SameNameIgnoringOrder(r.OldName, r.NewName) ? "" : ShortDiff(r.OldName, r.NewName);
            return se + src + (diff.Length > 0 ? " · 改：" + diff : "");
        }

        /// <summary>只报第一处不同的「段」，并且只显示这一段里真正变掉的部分。</summary>
        static string ShortDiff(string oldName, string newName)
        {
            if (string.IsNullOrEmpty(oldName) || string.IsNullOrEmpty(newName)) return "";
            if (string.Equals(oldName, newName, StringComparison.OrdinalIgnoreCase)) return "";

            string s1, e1, s2, e2;
            NamingEngine.SplitName(oldName, out s1, out e1);
            NamingEngine.SplitName(newName, out s2, out e2);

            string[] a = s1.Split('.');
            string[] b = s2.Split('.');
            int i = 0;
            while (i < a.Length && i < b.Length && string.Equals(a[i], b[i], StringComparison.OrdinalIgnoreCase)) i++;

            if (i < a.Length && i < b.Length) return ShortenSegment(a[i], b[i]);
            if (a.Length != b.Length) return "段数 " + a.Length + " → " + b.Length;
            if (!string.Equals(e1, e2, StringComparison.OrdinalIgnoreCase)) return "后缀 " + e1 + " → " + e2;
            return "仅大小写不同";
        }

        /// <summary>把两段文字掐头去尾，只留下中间真正不同的部分。</summary>
        static string ShortenSegment(string oldSeg, string newSeg)
        {
            // 一段完整包含另一段：是被截断/加长了，只报多出来或少掉的部分
            if (newSeg.Length > 0)
            {
                int at = oldSeg.IndexOf(newSeg, StringComparison.OrdinalIgnoreCase);
                if (at >= 0)
                {
                    string before = oldSeg.Substring(0, at).Trim(' ', '.', '-', '_');
                    string after = oldSeg.Substring(at + newSeg.Length).Trim(' ', '.', '-', '_');
                    return "去掉 " + JoinQuoted(before, after);
                }
            }
            if (oldSeg.Length > 0)
            {
                int at2 = newSeg.IndexOf(oldSeg, StringComparison.OrdinalIgnoreCase);
                if (at2 >= 0)
                {
                    string before2 = newSeg.Substring(0, at2).Trim(' ', '.', '-', '_');
                    string after2 = newSeg.Substring(at2 + oldSeg.Length).Trim(' ', '.', '-', '_');
                    return "加了 " + JoinQuoted(before2, after2);
                }
            }

            int p = 0;
            while (p < oldSeg.Length && p < newSeg.Length &&
                   char.ToLowerInvariant(oldSeg[p]) == char.ToLowerInvariant(newSeg[p])) p++;

            int s = 0;
            while (s < oldSeg.Length - p && s < newSeg.Length - p &&
                   char.ToLowerInvariant(oldSeg[oldSeg.Length - 1 - s]) == char.ToLowerInvariant(newSeg[newSeg.Length - 1 - s])) s++;

            string om = oldSeg.Substring(p, oldSeg.Length - p - s);
            string nm = newSeg.Substring(p, newSeg.Length - p - s);

            if (om.Length == 0 && nm.Length == 0) return "仅大小写不同";
            string left = Ellipsis(om, 18);
            string right = Ellipsis(nm, 18);
            if (left.Length == 0) return "加了 " + Quote(right);
            if (right.Length == 0) return "去掉 " + Quote(left);
            return Quote(left) + " 改成 " + Quote(right);
        }

        static string JoinQuoted(string a, string b)
        {
            if (a.Length == 0 && b.Length == 0) return "（无）";
            if (a.Length == 0) return Quote(Ellipsis(b, 22));
            if (b.Length == 0) return Quote(Ellipsis(a, 22));
            return Quote(Ellipsis(a, 16)) + " " + Quote(Ellipsis(b, 16));
        }

        static string Quote(string s)
        {
            return "「" + s + "」";
        }

        static string Ellipsis(string s, int max)
        {
            if (s == null) return "";
            if (s.Length <= max) return s;
            return s.Substring(0, max) + "…";
        }

        string TipOf(Row r)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("原名：").AppendLine(r.OldName);
            sb.Append("新名：").AppendLine(r.NewName);
            if (r.TmdbNote.Length > 0) sb.Append("TMDB：").AppendLine(r.TmdbNote);
            if (r.Info != null && r.Info.Tags != null && r.Info.Tags.Count > 0)
                sb.Append("标签：").AppendLine(string.Join(" / ", r.Info.Tags.ToArray()));
            return sb.ToString();
        }

        /// <summary>按当前的排序方式重排列表；quiet=true 时不覆盖状态栏文字。</summary>
        DateTime analyzeWindowStart = DateTime.MinValue;
        int analyzeClicks = 0;

        /// <summary>连点「TMDB 分析」三次 = 强制联网刷新（忽略离线库 + 清内存缓存）。</summary>
        DateTime analyzeDoneAt = DateTime.MinValue;

        internal bool RegisterAnalyzeClick(DateTime now)
        {

            if ((now - analyzeWindowStart).TotalSeconds > 4)
            {
                analyzeWindowStart = now;
                analyzeClicks = 1;
                return false;
            }
            analyzeClicks++;
            if (analyzeClicks >= 3)
            {
                analyzeClicks = 0;
                analyzeWindowStart = DateTime.MinValue;
                return true;
            }
            return false;
        }

        internal void SortRows(bool quiet)
        {
            if (rows == null || rows.Count == 0) return;
            CommitPendingEdit();
            int mode = ColumnMode(sortColumn);
            if (mode < 0) mode = 0;
            Comparison<Row> cmp = delegate(Row a, Row b)
            {
                int r = CompareRows(a, b, mode);
                return sortAsc ? r : -r;
            };
            // 记下滚动位置和当前行，排序后原样恢复
            int firstRow = -1;
            Row curRow = null;
            try
            {
                if (grid.FirstDisplayedScrollingRowIndex >= 0) firstRow = grid.FirstDisplayedScrollingRowIndex;
                if (grid.CurrentRow != null) curRow = grid.CurrentRow.Tag as Row;
            }
            catch { }

            rows.Sort(cmp);
            RebuildList();

            try
            {
                if (firstRow >= 0 && firstRow < grid.Rows.Count)
                    grid.FirstDisplayedScrollingRowIndex = firstRow;
                if (curRow != null)
                {
                    int idx = rows.IndexOf(curRow);
                    if (idx >= 0)
                    {
                        int col = grid.CurrentCell != null ? Math.Max(1, grid.CurrentCell.ColumnIndex) : 1;
                        grid.CurrentCell = grid.Rows[idx].Cells[Math.Min(col, grid.Columns.Count - 1)];
                    }
                }
            }
            catch { }
            FitStatusColumn();
            if (!quiet) Info("已按「" + grid.Columns[sortColumn].HeaderText + "」"
                + (sortAsc ? "升序" : "降序") + "排列，共 " + rows.Count + " 行");
        }

        /// <summary>点列头时先收尾，否则单元格还在编辑态，提交会把勾选改掉。</summary>
        void CommitPendingEdit()
        {
            try
            {
                if (grid != null && grid.IsCurrentCellInEditMode) grid.CancelEdit();
            }
            catch { }
        }

        /// <summary>把表格里的勾选读回 rows（只在改名前调用，排序时不需要）。</summary>
        /// <summary>文件名里的标题和 TMDB 剧名不一样（繁简差异也算），就可能带着季名。</summary>
        internal static bool TitleDiffers(string fileTitle, string showName)
        {
            if (string.IsNullOrEmpty(fileTitle) || string.IsNullOrEmpty(showName)) return false;
            string a = TmdbService.NormNameForCompare(fileTitle);
            string b = TmdbService.NormNameForCompare(showName);
            if (a.Length == 0 || b.Length == 0) return false;
            return !string.Equals(a, b, StringComparison.Ordinal);
        }

        void ReadChecksFromGrid()
        {
            if (grid == null) return;
            foreach (DataGridViewRow gr in grid.Rows)
            {
                Row r = gr.Tag as Row;
                if (r == null) continue;
                object v = gr.Cells[0].Value;
                r.Checked = v != null && v != DBNull.Value && Convert.ToBoolean(v);
            }
        }

        /// <summary>状态列排序：待改名 → 已符合规则 → 跳过（比按字符串排更符合直觉）。</summary>
        /// <summary>状态分组：0=待改名，1=已符合规则（含未改），2=跳过（识别失败）。</summary>
        static int RankOf(Row r)
        {
            if (r == null) return 3;
            if (string.IsNullOrEmpty(r.NewName)) return 2;
            if (r.OldName == r.NewName) return 1;
            return 0;
        }

        static int StatusRank(string s)
        {
            if (string.IsNullOrEmpty(s)) return 3;
            if (s.StartsWith("待改名")) return 0;
            if (s.StartsWith("已符合")) return 1;
            if (s.StartsWith("跳过")) return 2;
            return 3;
        }

        static int ColumnMode(int col)
        {
            if (col == 1) return 0;    // 原文件名
            if (col == 2) return 1;    // 新文件名
            if (col == 3) return 3;    // 状态
            if (col == 4) return 2;    // 详情（季集）
            return -1;
        }

        void Grid_HeaderClick(object sender, DataGridViewCellMouseEventArgs e)
        {
            if (e.ColumnIndex < 1 || e.ColumnIndex >= grid.Columns.Count) return;
            CommitPendingEdit();
            int mode = ColumnMode(e.ColumnIndex);
            if (mode < 0) return;
            if (e.ColumnIndex == sortColumn) sortAsc = !sortAsc;
            else { sortColumn = e.ColumnIndex; sortAsc = true; }

            SortRows(true);
            UpdateSortGlyphs();
            Info("已按「" + grid.Columns[sortColumn].HeaderText + "」" + (sortAsc ? "升序" : "降序") + "排列");
        }

        void UpdateSortGlyphs()
        {
            for (int i = 1; i < grid.Columns.Count; i++)
            {
                DataGridViewColumn c = grid.Columns[i];
                if (c.SortMode == DataGridViewColumnSortMode.NotSortable) continue;
                c.HeaderCell.SortGlyphDirection = (i == sortColumn)
                    ? (sortAsc ? SortOrder.Ascending : SortOrder.Descending)
                    : SortOrder.None;
            }
        }

        /// <summary>分组的番名：优先用 TMDB 中文名，其次文件名解析出的标题；去符号小写。</summary>
        static string SeriesKey(Row r)
        {
            string s = !string.IsNullOrEmpty(r.TmdbTitle) ? r.TmdbTitle
                     : (r.Info != null ? r.Info.Title : "");
            if (string.IsNullOrEmpty(s)) return "";
            s = s.Replace(".", "").Replace(" ", "").Replace("/", "").Replace("　", "");
            return s.ToLowerInvariant();
        }
        /// <summary>排序比较：mode 0=原文件名 1=新文件名 2=季·集 3=状态（升序结果，降序在外层取反）。</summary>
        public static int CompareRows(Row a, Row b, int mode)
        {
            // 状态优先：待改名全部在一块，已符合规则全部在一块，跳过的放最后
            int ra = RankOf(a), rb = RankOf(b);
            if (ra != rb) return ra.CompareTo(rb);

            // 同一状态里再把同一部番收在一起（番名 → 季集 → 文件名）
            string ka = SeriesKey(a), kb = SeriesKey(b);
            if (ka != kb) return string.Compare(ka, kb, StringComparison.OrdinalIgnoreCase);

            if (mode == 3) return 0;          // 状态列：分组已经排完，组内按原文件名
            if (mode == 1)
                return string.Compare(a.NewName ?? "", b.NewName ?? "", StringComparison.OrdinalIgnoreCase);

            if (mode == 2)
            {
                int sa = a.TmdbSeason > 0 ? a.TmdbSeason : (a.Info != null ? a.Info.Season : 0);
                int sb = b.TmdbSeason > 0 ? b.TmdbSeason : (b.Info != null ? b.Info.Season : 0);
                int r = sa.CompareTo(sb);
                if (r != 0) return r;
                int ea = a.TmdbEpisode > 0 ? a.TmdbEpisode : (a.Info != null ? a.Info.Episode : 0);
                int eb = b.TmdbEpisode > 0 ? b.TmdbEpisode : (b.Info != null ? b.Info.Episode : 0);
                r = ea.CompareTo(eb);
                if (r != 0) return r;
            }

            return string.Compare(a.OldName ?? "", b.OldName ?? "", StringComparison.OrdinalIgnoreCase);
        }

        internal void RebuildList()
        {
            loading = true;
            grid.SuspendLayout();
            SetRedraw(false);
            try
            {
                // 行数没变就只"搬行"：同一个 DataGridViewRow 跟着它的 Row 走，
                // 勾选状态、编辑状态都留在行上，绝不改写单元格的值。
                Dictionary<Row, DataGridViewRow> map = new Dictionary<Row, DataGridViewRow>();
                foreach (DataGridViewRow gr0 in grid.Rows)
                {
                    Row rr = gr0.Tag as Row;
                    if (rr != null && !map.ContainsKey(rr)) map[rr] = gr0;
                }

                // 只有"每一行都能在 map 里找到"才允许搬行；重新扫描后对象全换了，必须重建
                bool canMove = rows.Count > 0;
                DataGridViewRow[] ordered = new DataGridViewRow[rows.Count];
                if (canMove)
                {
                    for (int i = 0; i < rows.Count; i++)
                    {
                        DataGridViewRow hit0;
                        if (!map.TryGetValue(rows[i], out hit0)) { canMove = false; break; }
                        ordered[i] = hit0;
                    }
                }
                if (canMove)
                {
                    grid.Rows.Clear();
                    grid.Rows.AddRange(ordered);
                }
                else
                {
                    grid.Rows.Clear();
                    for (int i = 0; i < rows.Count; i++) grid.Rows.Add();
                }

                for (int i = 0; i < rows.Count; i++)
                {
                    Row r = rows[i];
                    DataGridViewRow gr = grid.Rows[i];
                    gr.Tag = r;
                r.GridRow = gr;

                    // 勾选格必须跟着数据走（排序时两者本来就一致，不会触发任何事件；
                    // 全选/取消全选时才会真的写入，这正是它们生效的地方）
                    object cv = gr.Cells[0].Value;
                    bool gridChecked = cv != null && cv != DBNull.Value && Convert.ToBoolean(cv);
                    if (gridChecked != r.Checked) gr.Cells[0].Value = r.Checked;

                    string name = r.NewName.Length > 0 ? r.NewName : "（" + r.Info.Reason + "）";
                    SetCell(gr, 1, r.OldName);
                    SetCell(gr, 2, name);
                    SetCell(gr, 3, StatusOf(r));
                    SetCell(gr, 4, DetailOf(r));

                    Color rc = ColorOf(r);
                    if (r.UiColorArgb != rc.ToArgb()) { gr.DefaultCellStyle.ForeColor = rc; r.UiColorArgb = rc.ToArgb(); }
                    string rtip = TipOf(r);
                    if (r.UiTip != rtip)
                    {
                        gr.Cells[2].ToolTipText = rtip;
                        gr.Cells[4].ToolTipText = rtip;
                        r.UiTip = rtip;
                    }
                }
            }
            finally
            {
                SetRedraw(true);
                grid.ResumeLayout();
                loading = false;
                try { grid.Invalidate(true); grid.Update(); } catch { }   // 冻结重绘后必须强制重画
            }
            DataVersion++;
            UpdateSummary();
        }

        /// <summary>批量改表格时先冻结重绘，避免逐行刷新造成的闪动。</summary>
        void SetRedraw(bool on)
        {
            try
            {
                if (grid != null && grid.IsHandleCreated)
                    SendMessage(grid.Handle, WM_SETREDRAW, on ? new IntPtr(1) : IntPtr.Zero, IntPtr.Zero);
            }
            catch { }
        }

        static void SetCell(DataGridViewRow gr, int col, string text)
        {
            object cur = gr.Cells[col].Value;
            if (cur != null && text != null && cur.ToString() == text) return;
            gr.Cells[col].Value = text;
        }
        void UpdateSummary()
        {
            int can = 0, changed = 0, skipped = 0;
            foreach (Row r in rows)
            {
                if (r.NewName.Length == 0) skipped++;
                else if (r.NewName != r.OldName) can++;
                else changed++;
            }
            Info("共 " + rows.Count + " 个视频文件 ｜ 可改名 " + can + " 个 ｜ 已符合 " + changed + " 个 ｜ 跳过 " + skipped + " 个");
        }

        void Info(string text)
        {
            if (status != null) status.Text = "  " + text;
            if (DesktopMessage != null) DesktopMessage(text);
        }

        // ------------------------------------------------------------ 扫描

        void PickFolder()
        {
            string selected;
            try { selected = WindowsFolderPicker.Show((DesktopOwner ?? this).Handle, txtPath.Text.Trim()); }
            catch (System.Runtime.InteropServices.COMException ex)
            {
                Info("打开文件夹选择窗口失败：" + ex.Message);
                return;
            }
            if (string.IsNullOrEmpty(selected)) return;
            txtPath.Text = selected;
            AsyncRefresh();
        }

        DirectoryScan activeScan;
        internal Action DesktopScanChanged;
        internal bool DesktopIsScanning { get { return activeScan != null; } }
        /// <summary>0=自动 1=番剧 2=电影（界面上的模式选择）</summary>
        internal int DesktopMode = 0;
        internal bool DesktopIsAnalyzing { get { return analyzing; } }
        internal bool DesktopAnalyzePaused { get { return analysisPause; } }
        internal bool DesktopScanPaused { get { return activeScan != null && activeScan.Paused; } }

        internal sealed class FileMeta
        {
            public string Full;
            public DateTime Time;
        }

        sealed class DirectoryScan
        {
            readonly object gate = new object();
            readonly System.Diagnostics.Stopwatch elapsed = System.Diagnostics.Stopwatch.StartNew();
            bool cancelled;
            bool paused;
            internal Action Complete;
            internal int FoundCount;
            internal bool Building;
            internal System.Windows.Forms.Timer ProgressTimer;

            internal bool Paused { get { lock (gate) return paused; } }

            internal void Pause(bool value)
            {
                lock (gate)
                {
                    paused = value;
                    if (paused) elapsed.Stop();
                    else { elapsed.Start(); Monitor.PulseAll(gate); }
                }
            }

            internal void Cancel()
            {
                lock (gate)
                {
                    cancelled = true;
                    Monitor.PulseAll(gate);
                }
                Complete = null;
            }

            internal void Checkpoint()
            {
                lock (gate)
                {
                    while (paused && !cancelled) Monitor.Wait(gate);
                    if (cancelled) throw new OperationCanceledException();
                    if (elapsed.Elapsed.TotalSeconds > 900) throw new TimeoutException("枚举超时");
                }
            }
        }

        internal void ToggleDesktopScanPause()
        {
            var scan = activeScan;
            if (scan == null)
            {
                // 目录扫描没在跑，但 TMDB 分析在跑 → 暂停/继续分析
                if (analyzing)
                {
                    analysisPause = !analysisPause;
                    if (analysisPause) Info("TMDB 分析已暂停（" + analysisShown + "/" + analysisTotal + "，已发出的请求会跑完）");
                    else Info("继续 TMDB 分析（从 " + analysisShown + "/" + analysisTotal + " 继续）");
                    NotifyScanChanged();
                }
                return;
            }
            bool pause = !scan.Paused;
            scan.Pause(pause);
            Info(pause ? "目录扫描已暂停" : "继续扫描目录");
            NotifyScanChanged();
            if (!pause && scan.Complete != null) scan.Complete();
        }

        internal void CancelDesktopScan(bool report)
        {
            if (activeScan == null)
            {
                if (analyzing) { analysisAbort = true; analysisPause = false; if (report) Info("已取消 TMDB 分析（正在收尾）"); }
                return;
            }
            try { if (activeScan.ProgressTimer != null) { activeScan.ProgressTimer.Stop(); activeScan.ProgressTimer.Dispose(); activeScan.ProgressTimer = null; } } catch { }
            activeScan.Cancel();
            activeScan = null;
            if (report) Info("已取消目录扫描，保留上一次预览");
            NotifyScanChanged();
        }

        void NotifyScanChanged()
        {
            if (DesktopScanChanged != null) DesktopScanChanged();
        }

        void AsyncRefresh()
        {
            string dir = txtPath.Text.Trim();
            if (dir.Length == 0) { Info("请先选择有效的文件夹"); return; }
            // 注意：不要在这里做 Directory.Exists —— SMB 冷连接时这一下就要好几秒，会把界面卡住
            CancelDesktopScan(false);
            var scan = new DirectoryScan();
            activeScan = scan;
            bool sub = chkSubDirs.Checked;
            RecomputeSnap scanSnap = SnapshotRecompute();
            var swClick = System.Diagnostics.Stopwatch.StartNew();
            Info("正在扫描（实时枚举目录）：" + dir + " ...");
            NotifyScanChanged();
            // 扫描进度（每秒一条，不刷列表）：让用户看出在动
            System.Windows.Forms.Timer scanTick = new System.Windows.Forms.Timer();
            scanTick.Interval = 1000;
            scanTick.Tick += delegate
            {
                try
                {
                    if (activeScan != scan) { scanTick.Stop(); return; }
                    if (scan.Building) Info("正在建表… 已找到 " + scan.FoundCount + " 个视频文件");
                    else if (scan.FoundCount > 0) Info("正在扫描… 已找到 " + scan.FoundCount + " 个视频文件");
                }
                catch (Exception) { }
            };
            scan.ProgressTimer = scanTick;
            scanTick.Start();
            Thread t = new Thread(delegate ()
            {
                List<FileMeta> files = new List<FileMeta>();
                Exception error = null;
                LoadAnalysisCache();   // 后台读缓存文件（可能放在 NAS 上，不占 UI 线程）
                var swWalk = System.Diagnostics.Stopwatch.StartNew();
                try
                {
                    if (!Directory.Exists(dir)) { error = new DirectoryNotFoundException("目录不存在或无法访问：" + dir); throw error; }
                    Walk(dir, files, 0, sub ? 8 : 0, scan);
                }
                catch (OperationCanceledException) { return; }
                catch (AggregateException ex)
                {
                    OperationCanceledException oce = ex.Flatten().InnerException as OperationCanceledException;
                    if (oce != null) return;
                    error = ex.Flatten().InnerException ?? ex;
                }
                catch (Exception ex) { error = ex; }
                List<Row> built = null;
                if (error == null && files.Count > 0)
                {
                    scan.Building = true;
                    try
                    {
                        built = BuildRows(files, scanSnap);     // 后台线程并行建表，界面不卡
                        ApplyCachedToRows(built, scanSnap);     // 套用上次分析结果也在后台做（不再占 UI 线程）
                    }
                    catch (Exception ex) { error = ex; }
                }
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        if (activeScan != scan) return;
                        scan.Complete = delegate
                        {
                            scan.Complete = null;
                            try { if (scan.ProgressTimer != null) { scan.ProgressTimer.Stop(); scan.ProgressTimer.Dispose(); scan.ProgressTimer = null; } } catch { }
                            activeScan = null;
                            NotifyScanChanged();
                            if (error != null) { Info("扫描失败：" + RenameOps.Describe(error) + "（目录：" + dir + "）"); return; }
                            var swFill = System.Diagnostics.Stopwatch.StartNew();
                            if (built != null) {
                                rows = built;
                                RebuildList();
                                SortRows(true);
                                Info("扫描完成：" + rows.Count + " 个视频文件 ｜ 勾选 " + CountChecked() + " 个（本程序 v" + AppInfo.Version + "）");
                            } else if (files.Count == 0) {
                                FillRows(files);
                            }
                            Info("枚举 " + swWalk.Elapsed.TotalSeconds.ToString("0.0") + " 秒 ｜ 建表 " + swFill.Elapsed.TotalSeconds.ToString("0.0") + " 秒");
                            // 让用户看出这次结果是从缓存来的还是要实时查
                            {
                                int need = CountRowsNeedingTmdb();
                                string src = "分析结果来源：缓存命中 " + lastRestoredCount + " 个文件";
                                if (need > 0) src += "，还需实时分析 " + need + " 个";
                                else if (rows.Count > 0) src += "，全部来自上次缓存（不重新查 TMDB）";
                                Info(src);
                            }
                            if (chkTmdbAuto.Checked && tmdb.Ready && NeedTmdbAnalysis()) AsyncTmdb();
                        };
                        if (!scan.Paused) scan.Complete();
                    });
                }
                catch (InvalidOperationException) { }
            });
            t.IsBackground = true;
            t.Start();
            Info("界面准备耗时 " + swClick.Elapsed.TotalMilliseconds.ToString("0") + " ms（这段时间界面是卡着的）");
        }

        static void Walk(string dir, List<FileMeta> into, int depth, int maxDepth, DirectoryScan scan)
        {
            // 按层并行枚举（SMB 上每个目录一次往返，串行很慢）；结果最后仍按完整路径排序，顺序与以前一致
            List<string> current = new List<string>();
            current.Add(dir);
            int d = depth;
            object lk = new object();
            while (current.Count > 0 && d <= maxDepth)
            {
                List<string> next = new List<string>();
                try
                {
                    System.Threading.Tasks.Parallel.ForEach(current, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = 4 }, delegate(string curDir)
                    {
                        scan.Checkpoint();
                        DirectoryInfo di;
                        try { di = new DirectoryInfo(curDir); } catch { return; }
                        FileInfo[] fs;
                        try { fs = di.GetFiles(); } catch { fs = new FileInfo[0]; }
                        List<FileMeta> local = new List<FileMeta>();
                        foreach (FileInfo fi in fs)
                        {
                            if (!NamingEngine.IsVideoFile(fi.Name)) continue;
                            FileMeta m = new FileMeta();
                            m.Full = fi.FullName;
                            try { m.Time = fi.LastWriteTime; } catch { }
                            local.Add(m);
                        }
                        if (local.Count > 0)
                        {
                            lock (lk)
                            {
                                into.AddRange(local);
                                scan.FoundCount = into.Count;
                            }
                        }
                        scan.Checkpoint();
                        if (d < maxDepth)
                        {
                            string[] subs;
                            try { subs = Directory.GetDirectories(curDir); } catch { subs = new string[0]; }
                            if (subs.Length > 0) lock (lk) next.AddRange(subs);
                        }
                    });
                }
                catch (AggregateException ex)
                {
                    OperationCanceledException oce = ex.Flatten().InnerException as OperationCanceledException;
                    if (oce != null) throw oce;
                    throw ex.Flatten().InnerException ?? ex;
                }
                current = next;
                d++;
            }
        }
        // 兼容自检/旧调用：给一串路径就行（会补文件时间）
        internal void FillRows(List<string> files)
        {
            List<FileMeta> metas = new List<FileMeta>(files.Count);
            foreach (string f in files)
            {
                FileMeta m = new FileMeta();
                m.Full = f;
                try { m.Time = File.GetLastWriteTime(f); } catch { }
                metas.Add(m);
            }
            FillRows(metas);
        }
        /// <summary>纯数据构造，不碰 UI，可以在后台线程跑（SMB 上建表要 3~4 秒，别卡界面）。</summary>
        internal List<Row> BuildRows(List<FileMeta> files)
        {
            return BuildRows(files, SnapshotRecompute());
        }

        internal List<Row> BuildRows(List<FileMeta> files, RecomputeSnap snap)
        {
            files.Sort(delegate(FileMeta a, FileMeta b) { return string.Compare(a.Full, b.Full, StringComparison.OrdinalIgnoreCase); });
            Dictionary<string, string> tmap = TitleMap.Load(TitleMapPath);
            int mode = DesktopMode;
            Row[] arr = new Row[files.Count];
            Action<int> one = delegate(int i)
            {
                FileMeta fm = files[i];
                Row r = new Row();
                r.OldFull = fm.Full;
                r.OldName = Path.GetFileName(fm.Full);
                r.FileTime = fm.Time;
                RecomposeWith(r, snap);
                if (r.Info != null && r.Info.Ok)
                {
                    string key2 = r.Info.Title;
                    string mapped;
                    if (tmap.TryGetValue(key2, out mapped) && mapped.Length > 0)
                    {
                        r.TmdbTitle = mapped;
                        r.TitleFromMap = true;
                        r.TmdbNote = "片名对照表";
                        RecomposeWith(r, snap);
                    }
                }
                if (r.Info != null && r.Info.Ok)
                {
                    r.OrigTitle = r.Info.Title;
                    r.OrigSeason = r.Info.FileSeason;
                    r.OrigEpisode = r.Info.FileEpisode;
                    r.OrigExplicitSE = r.Info.ExplicitSE;
                }
                r.Checked = r.NewName.Length > 0 && !NamingEngine.SameNameIgnoringOrder(r.OldName, r.NewName);
                // 电影候选：模式=电影就全部按电影；模式=番剧就绝不当电影；自动才看文件名
                {
                    bool explicitEp = Regex.IsMatch(r.OldName,
                        @"(?i)(?<![A-Za-z0-9])S\d{1,2}E\d{1,4}(?![0-9])|第\s*\d{1,3}\s*[集话話]|\bEP?\s?\d{1,3}\b|(?<![\dA-Za-z])-\s*\d{1,3}(?=$|[\s\.\[\(])|\[\s*\d{1,3}(?:v\d)?\s*\]");
                    bool wantMovie = mode == 2 || (mode == 0 && !explicitEp);
                    if (mode == 1) wantMovie = false;
                    if (wantMovie)
                    {
                        MovieNaming.Tokens mt = MovieNaming.Parse(r.OldName);
                        // 以前必须有年份才建候选，导致无年份电影（1917、Titanic…）进不了识别流程。
                        // 现在只看“能不能解析出一个像片名的东西”——纯规格（1080p/x265）不算。
                        string mtTitle = (mt.Title ?? "").Trim();
                        bool plausible = mtTitle.Length >= 2
                            && Regex.IsMatch(mtTitle, @"[\w\u4e00-\u9fff]")
                            && !Regex.IsMatch(mtTitle, @"^(?i)(\d{3,4}p|\d{3,4}i|x26[45]|h\.?26[45]|hevc|avc|aac|ac3|dts|ddp|flac|web|webrip|bluray|bdrip|hdr\d*|10bit|8bit|remux|uhd)$")
                            && !Regex.IsMatch(mtTitle, @"^[\d\s\.\-_]+$");
                        if (plausible)
                        {
                            r.MovieCandidate = true;
                            int myy = 0;
                            if (!string.IsNullOrEmpty(mt.Year)) int.TryParse(mt.Year, out myy);
                            r.MovieYear = myy;
                            r.OrigTitle = mtTitle;
                        }
                    }
                    // 没确认成电影之前，绝不按番剧名去改（防止 12 Years→S01E12 这种）
                    if (r.MovieCandidate && !r.IsMovie)
                    {
                        r.NewName = "";
                        if (r.Info == null) r.Info = new NameResult();
                        r.Info.Ok = false;
                        r.Info.Reason = "待识别电影";
                        r.Checked = false;
                    }
                }
                arr[i] = r;
            };
            try
            {
                System.Threading.Tasks.Parallel.For(0, files.Count, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = 6 }, one);
            }
            catch (Exception)
            {
                for (int i = 0; i < files.Count; i++) one(i);
            }
            List<Row> rows = new List<Row>(files.Count);
            for (int i = 0; i < arr.Length; i++) if (arr[i] != null) rows.Add(arr[i]);
            // 重名检测（保持原顺序）
            Dictionary<string, Row> seen = new Dictionary<string, Row>(StringComparer.OrdinalIgnoreCase);
            foreach (Row r in rows)
            {
                if (r.NewName.Length == 0) continue;
                string target = Path.Combine(Path.GetDirectoryName(r.OldFull), r.NewName);
                if (seen.ContainsKey(target)) { r.NewName = ""; r.Info.Reason = "目标重名"; r.Checked = false; }
                else seen[target] = r;
            }
            return rows;
        }
        internal int CountChecked()
        {
            int n = 0;
            foreach (Row r in rows) if (r.Checked) n++;
            return n;
        }
        internal void FillRows(List<FileMeta> files)
        {
            rows = BuildRows(files);
            RebuildList();
            SortRows(true);
            FitStatusColumn();
            Info("扫描完成：" + rows.Count + " 个视频文件 ｜ 勾选 " + CountChecked() + " 个（本程序 v" + AppInfo.Version + "）");
        }

        // ------------------------------------------------------------ TMDB

        bool pendingTmdbRefresh;

        /// <summary>设置里的「删除离线库」：删 tmdb离线库.txt（含 .bak），并清空内存里的离线库与 TMDB 记忆缓存。</summary>
        void DeleteOfflineLibrary()
        {
            if (analyzing) { Info("正在分析中，等这轮结束或取消后再删除离线库"); return; }
            int count = OfflineDb.Count;
            string msg = "确定要删除离线库吗？\n\n"
                + "将删除 tmdb离线库.txt（当前 " + count + " 条）和它的 .bak 备份，\n"
                + "并清空内存中的离线库与 TMDB 记忆缓存。\n\n"
                + "不会删除：分析结果缓存、片名对照表、改名历史、视频文件（分析结果缓存请用另一个「删除分析缓存」按钮）。\n"
                + "删除后下次 TMDB 分析需要重新联网；如果分析结果缓存还在，已有缓存的片仍会直接复用。\n\n"
                + "此操作不可撤销。";
            bool ok;
            if (DesktopConfirm != null) ok = DesktopConfirm("删除离线库", msg, "删除", "取消", false);
            else ok = MessageBox.Show(msg, "删除离线库", MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2) == DialogResult.Yes;
            if (!ok) { Info("已取消删除离线库"); return; }
            try
            {
                OfflineDb.Clear();
                tmdb.ClearCache();
                if (File.Exists(OfflineDbPath)) File.Delete(OfflineDbPath);
                if (File.Exists(OfflineDbPath + ".bak")) File.Delete(OfflineDbPath + ".bak");
                Info("已删除离线库（" + count + " 条），并清空 TMDB 记忆缓存；下次分析会重新联网查询");
            }
            catch (Exception ex) { Info("删除离线库失败：" + RenameOps.Describe(ex)); }
        }

        /// <summary>设置里的「删除分析缓存」：删 分析结果缓存.txt 并清空内存里的按文件分析缓存（不动离线库）。</summary>
        void DeleteAnalysisCache()
        {
            if (analyzing) { Info("正在分析中，等这轮结束或取消后再删除分析缓存"); return; }
            int count;
            lock (analysisCacheLock) count = analysisCache.Count;
            string msg = "确定要删除分析结果缓存吗？\n\n"
                + "将删除 分析结果缓存.txt（当前 " + count + " 条）并清空内存里的分析结果缓存。\n\n"
                + "不会删除：离线库、片名对照表、改名历史、视频文件。\n"
                + "删除后下次点「TMDB 分析」（或开启自动分析）会重新查询所有文件；离线库/内存缓存还在时仍会先命中它们，不一定联网。\n\n"
                + "此操作不可撤销。";
            bool ok;
            if (DesktopConfirm != null) ok = DesktopConfirm("删除分析缓存", msg, "删除", "取消", false);
            else ok = MessageBox.Show(msg, "删除分析缓存", MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2) == DialogResult.Yes;
            if (!ok) { Info("已取消删除分析缓存"); return; }
            try
            {
                lock (analysisCacheLock) analysisCache.Clear();
                lastRestoredCount = 0;
                if (File.Exists(AnalysisCachePath)) File.Delete(AnalysisCachePath);
                if (File.Exists(AnalysisCachePath + ".bak")) File.Delete(AnalysisCachePath + ".bak");
                Info("已删除分析结果缓存（" + count + " 条）；下次分析会重新查询所有文件");
            }
            catch (Exception ex) { Info("删除分析缓存失败：" + RenameOps.Describe(ex)); }
        }

        void DesktopTmdbClick()
        {
            bool force = RegisterAnalyzeClick(DateTime.Now);
            if (force)
            {
                // 连点三次 = 要强制联网刷新：先问一句，同意才扫
                string msg = "连点三次 = 强制联网刷新 TMDB。\n\n"
                    + "「是」：忽略离线库，逐条重新联网查询（较慢）\n"
                    + "「否」：取消，这次不扫描";
                Info("连点三次：弹出强制刷新确认");
                bool ok;
                if (DesktopConfirm != null) ok = DesktopConfirm("强制联网刷新 TMDB", msg, "是", "否", false);
                else ok = MessageBox.Show(msg, "强制联网刷新 TMDB", MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
                if (!ok) { Info("已取消强制刷新，没有扫描"); return; }
                Info("已确认：开始强制联网刷新");
            }
            if (analyzing && force)
            {
                pendingTmdbRefresh = true;
                Info("本轮分析完成后将强制联网刷新");
                return;
            }
            AsyncTmdb(force);
        }

        /// <summary>
        /// 同一组文件里如果已经有本季的「季内编号」（如 Season 2 - 12，集号没有超过前面各季合计），
        /// 说明这一季是按本季第 N 集编号的；该季整组都不能再按「整部累计编号」折算。
        /// </summary>
        internal static HashSet<int> GetSeasonLocalHints(List<Row> group, List<SeasonInfo> seasons)
        {
            HashSet<int> local = new HashSet<int>();
            if (group == null || seasons == null) return local;
            foreach (Row r0 in group)
            {
                if (r0.OrigExplicitSE || r0.OrigSeason <= 1 || r0.OrigEpisode < 1) continue;
                int before = 0;
                for (int k = 0; k < seasons.Count; k++)
                {
                    SeasonInfo si = seasons[k];
                    if (si.Number > 0 && si.Episodes > 0 && si.Number < r0.OrigSeason) before += si.Episodes;
                }
                if (before > 0 && r0.OrigEpisode <= before) local.Add(r0.OrigSeason);
            }
            return local;
        }

        void AsyncTmdb(bool forceRefresh = false)
        {
            if (analyzing) { Info("正在分析中，等这次跑完再点"); return; }
            if (!tmdb.Ready && txtKey.Text.Trim().Length == 0) { Info("请先填入 TMDB API Key"); return; }
            tmdb.Key = txtKey.Text.Trim();
            // 分析范围 = 所有能解析出标题的行，不看勾选
            // （勾选只决定"要不要改名"；已符合规则的行也要拿中文名，否则会出现"一部分改了、一部分没改"）
            List<Row> target = new List<Row>();
            foreach (Row r in rows)
            {
                if (r.IsMovie) continue;                    // 电影只走电影通道，别第二次当番剧查一遍
                if (r.MovieCandidate) continue;
                if (r.Info == null || !r.Info.Ok) continue;
                if (string.IsNullOrEmpty(r.OrigTitle)) continue;
                if (!forceRefresh && HasAnalysisCache(r)) continue;   // 上次已有分析结果：直接沿用，不再走一遍
                target.Add(r);
            }
            TmdbService.IgnoreOffline = forceRefresh;   // 必须在线程启动前设好，否则强刷会被缓存吃掉
            TmdbService.OfflineHits = 0;
            TmdbService.MemHits = 0;
            TmdbService.NetQueries = 0;
            TmdbService.MovieNetErrors = 0;
            TmdbService.MovieNoCandidate = 0;
            TmdbService.MovieAmbiguous = 0;
            // 电影：后台并行查 search/movie（别卡界面），查到再回主线程改行
            List<Row> movieRows = new List<Row>();
            foreach (Row all in rows)
            {
                if (all.MovieCandidate && !all.IsMovie)
                {
                    if (forceRefresh || !HasAnalysisCache(all)) movieRows.Add(all);
                }
                else if (forceRefresh && all.IsMovie) movieRows.Add(all);   // 强刷要覆盖上一轮已识别的电影
            }
            if (movieRows.Count > 0)
            {
                for (int i = target.Count - 1; i >= 0; i--)
                    if (movieRows.Contains(target[i])) target.RemoveAt(i);
                bool movieOnly = target.Count == 0;

                List<Row> mvList = movieRows;
                int mvTotal = mvList.Count;
                DateTime mvT0 = DateTime.Now;
                int mvOff0 = TmdbService.OfflineHits;
                int mvNet0 = TmdbService.NetQueries;
                try
                {
                    BeginInvoke((MethodInvoker)delegate ()
                    {
                        Info("正在查询 TMDB： 0/" + mvTotal + "（6 路并行）...");
                    });
                }
                catch (Exception) { }
                int[] mvStat = new int[2];      // 0=完成数 1=成功数
                Thread mt = new Thread(delegate ()
                {
                    int mvLanes = Math.Min(6, Math.Max(1, mvTotal));
                    try
                    {
                        Parallel.For(0, mvTotal, new ParallelOptions { MaxDegreeOfParallelism = mvLanes }, delegate (int k)
                        {
                            Row mr = mvList[k];
                            if (mr.IsMovie)
                            {
                                if (!forceRefresh) { Interlocked.Increment(ref mvStat[0]); return; }
                                mr.IsMovie = false; mr.TmdbTitle = ""; mr.TmdbNote = "";
                            }
                            string guess = MovieNaming.Parse(mr.OldName).Title;   // 电影要用解析后的片名（原文件名带组名/规格，查不到）
                            TmdbMovie mv = null;
                            if (!string.IsNullOrEmpty(guess)) { try { mv = tmdb.LookupMovie(guess, mr.MovieYear); } catch (Exception ex) { if (k < 10) LogDbg("异常 " + ex.Message); } }
                            if (mv != null)
                            {
                                mr.IsMovie = true;
                                mr.MovieCandidate = false;
                                mr.TmdbTitle = mv.Name;
                                if (mv.Year > 0) mr.MovieYear = mv.Year;
                                mr.TmdbNote = "TMDB 电影";
                                Interlocked.Increment(ref mvStat[1]);
                            }
                            int nowDone = Interlocked.Increment(ref mvStat[0]);
                            try
                            {
                                BeginInvoke((MethodInvoker)delegate ()
                                {
                                    try { Recompose(mr); UpdateRow(mr); } catch (Exception) { }
                                });
                            }
                            catch (Exception) { }
                            if (nowDone % 25 == 0)
                            {
                                int nd = nowDone;
                                try
                                {
                                    BeginInvoke((MethodInvoker)delegate ()
                                    {
                                        Info("正在查询 TMDB： " + nd + "/" + mvTotal + "（6 路并行，已用 " + (int)(DateTime.Now - mvT0).TotalSeconds + " 秒）");
                                    });
                                }
                                catch (Exception) { }
                            }
                        });
                    }
                    catch (Exception) { }

                    try
                    {
                        BeginInvoke((MethodInvoker)delegate ()
                        {
                            // 在工作线程里 Recompose 会碰到 WinForms 控件的跨线程检查（异常被吞掉，名字就一直是英文）
                            // 所以统一回到 UI 线程再算名字
                            SetRedraw(false);
                            try
                            {
                                for (int k = 0; k < mvList.Count; k++)
                                {
                                    try { Recompose(mvList[k]); UpdateRow(mvList[k]); } catch (Exception) { }
                                }
                            }
                            finally { SetRedraw(true); }
                            string mvSummary = "电影识别完成：" + mvStat[1] + "/" + mvTotal + " 部 ｜ 电影阶段 离线命中 "
                                + (TmdbService.OfflineHits - mvOff0) + " 次 / 联网 " + (TmdbService.NetQueries - mvNet0) + " 次"
                                + " ｜ 网络失败 " + TmdbService.MovieNetErrors + " / 无候选 " + TmdbService.MovieNoCandidate
                                + " / 多个候选 " + TmdbService.MovieAmbiguous;
                            if (movieOnly)
                            {
                                // 整目录都是电影时，没有剧集要分析：直接收尾，别让"暂停"按钮一直挂着
                                analyzeDoneAt = DateTime.Now;
            analyzing = false;

                                UpdateSummary();
                                NotifyScanChanged();
                                RebuildList();
                                SortRows(false);
                            }
                            else NotifyScanChanged();
                            Info(mvSummary);       // 放最后，底部状态栏停在这条
                            SaveAnalysisCacheInBackground();
                        });
                    }
                    catch (InvalidOperationException) { }
                });
                mt.IsBackground = true;
                mt.Start();
            }            if (target.Count == 0)
            {
                if (movieRows.Count > 0) Info("本轮只分析 " + movieRows.Count + " 部待识别电影");
                else if (rows.Count > 0) Info("全部文件都已有分析缓存，本次无需查询 TMDB（要重查请连点三次强制刷新）");
                else Info("没有可分析的文件（都解析不出片名）");
                return;
            }

            // 按标题归组
            Dictionary<string, List<Row>> byTitle = new Dictionary<string, List<Row>>(StringComparer.OrdinalIgnoreCase);
            foreach (Row r in target)
            {
                if (r.Info == null || !r.Info.Ok) continue;
                if (string.IsNullOrEmpty(r.OrigTitle)) continue;
                // 每次分析都从干净的 TMDB 状态开始（对照表给的标题要留着）
                if (!r.TitleFromMap) r.TmdbTitle = "";
                r.TmdbSeason = -1;
                r.TmdbEpisode = -1;
                if (!r.TitleFromMap) r.TmdbNote = "";
                string key2 = r.OrigTitle;
                if (!byTitle.ContainsKey(key2)) byTitle[key2] = new List<Row>();
                byTitle[key2].Add(r);
            }
            string[] keys = new string[byTitle.Count];
            byTitle.Keys.CopyTo(keys, 0);
            // 每个标题对应的"文件名里的年份"，查 TMDB 时当提示（Charlotte.2015 这种）
            Dictionary<string, int> titleYear = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (KeyValuePair<string, List<Row>> kv in byTitle)
            {
                int yv = 0;
                Match ym = Regex.Match(kv.Value[0].OldName, @"(?<![0-9])((?:19|20)\d{2})(?![0-9])");
                if (ym.Success) int.TryParse(ym.Groups[1].Value, out yv);
                titleYear[kv.Key] = yv;
            }
            if (keys.Length == 0) { Info("勾选的行都解析不出片名"); return; }
            {
                int cachedRows = 0;
                foreach (Row trow in rows)
                {
                    lock (analysisCacheLock) { if (analysisCache.ContainsKey(CacheKeyOf(trow))) cachedRows++; }
                }
                Info("开始分析 TMDB：沿用本地缓存 " + cachedRows + " 个文件，实时查询 " + Math.Max(0, rows.Count - cachedRows) + " 个文件");
            }

            int total = keys.Length;
            analysisTotal = total;
            analysisShown = 0;
            int doneCount = 0, gotName = 0, fail = 0;
            DateTime t0 = DateTime.Now;
            int lanes = Math.Min(6, Math.Max(1, total));

            // 进度：状态栏显示 "已查 x/total"
            int shownCount = -1, shownSec = -1;
            System.Windows.Forms.Timer tick = new System.Windows.Forms.Timer();
            tick.Interval = 150;
            tick.Tick += delegate
            {
                try
                {
                    int d = System.Threading.Volatile.Read(ref doneCount);
                    if (d > total) d = total;
                    analysisShown = d;
                    int sec = (int)(DateTime.Now - t0).TotalSeconds;
                    // 暂停时只在数字真的变了时记一行；正常跑时保持每秒心跳
                    if (d == shownCount && (analysisPause || sec == shownSec)) return;
                    shownCount = d; shownSec = sec;
                    Info("正在查询 TMDB： " + d + "/" + total + "（" + lanes + " 路并行，已用 " + sec + " 秒）");
                }
                catch { }
            };
            analyzing = true;
            analysisAbort = false;
            analysisPause = false;
            NotifyScanChanged();     // 让"暂停/取消"按钮在分析期间也显示

            Info("开始分析：" + (forceRefresh ? "强制联网（忽略离线库）" : "允许用离线库") + " ｜ 离线库 " + OfflineDb.Count + " 条");
            if (forceRefresh)
            {
                try { tmdb.ClearCache(); } catch { }
                Info("连点三次：这次强制联网，忽略离线缓存重新查");
            }
            try { txtKey.Enabled = false; } catch { }     // 分析中不让改 Key，避免半途换 key
            tick.Start();
            Info("正在查询 TMDB： 0/" + total + "（" + lanes + " 路并行）...");

            Thread worker0 = new Thread(delegate ()
            {
                int next = 0;
                int netFail = 0;          // 连续网络失败次数
                bool netDead = false;     // 判定为连不上 TMDB
                Thread[] ts = new Thread[lanes];
                for (int i = 0; i < lanes; i++)
                {
                    ts[i] = new Thread(delegate ()
                    {
                        while (true)
                        {
                            while (analysisPause && !analysisAbort) Thread.Sleep(80);
                            if (analysisAbort) return;      // 取消：线程直接退出，不能 continue（否则会空转刷计数）
                            int idx = Interlocked.Increment(ref next) - 1;
                            if (idx >= keys.Length) return;
                            string title = keys[idx];
                            if (netDead)
                            {
                                Interlocked.Increment(ref fail);
                                Interlocked.Increment(ref doneCount);
                                LogTmdb(title, null, "已放弃：连不上 TMDB");
                                continue;
                            }

                            TmdbShow show = null;
                            // 文件名里的年份（Charlotte.2015）当提示，TMDB 才会给出正确的那部
                            int fileYear = 0;
                            titleYear.TryGetValue(title, out fileYear);
                            try { show = tmdb.Lookup(title, fileYear); }
                            catch (Exception ex)
                            {
                                Interlocked.Increment(ref fail);
                                Interlocked.Increment(ref doneCount);
                                LogTmdb(title, null, ex.Message);

                                // 连续 3 次网络类失败 → 判定连不上，剩下的不再逐个等超时
                                string m = ex.Message ?? "";
                                if (m.IndexOf("未响应", StringComparison.Ordinal) >= 0 ||
                                    m.IndexOf("超时", StringComparison.Ordinal) >= 0 ||
                                    m.IndexOf("timed out", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                    m.IndexOf("连接", StringComparison.Ordinal) >= 0 ||
                                    m.IndexOf("解析", StringComparison.Ordinal) >= 0)
                                {
                                    if (Interlocked.Increment(ref netFail) >= 3) netDead = true;
                                }
                                else netFail = 0;
                                continue;
                            }
                            netFail = 0;
                            if (show == null)
                            {
                                LogTmdb(title, null, "没查到");
                                Interlocked.Increment(ref doneCount);
                                continue;
                            }
                            LogTmdb(title, show, "");

                            List<Row> group = byTitle[title];
                            // 需不需要取季名：文件名没季号，或标题里比剧名多出文字（可能是季名）
                            bool needNames = false;
                            foreach (Row r0 in group)
                            {
                                if (r0.OrigSeason <= 0) { needNames = true; break; }
                                if (TitleDiffers(r0.OrigTitle, show.Name)) { needNames = true; break; }
                            }
                            if (needNames) tmdb.EnsureSeasonNames(show);

                            HashSet<int> seasonLocalHints = GetSeasonLocalHints(group, show.Seasons);
                            foreach (Row r in group)
                            {
                                if (!r.TitleFromMap) r.TmdbTitle = show.Name;

                                // 用文件名里的"季名"认季；季名对上的优先级高于文件名里写的 SxxExx
                                int hintSeason = r.OrigSeason;
                                string byNameHow = "";
                                int ns = show.SeasonByName(r.OldName);
                                if (ns > 0 && ns != hintSeason)
                                {
                                    byNameHow = "文件名的季名对上了第 " + ns + " 季"
                                        + (hintSeason > 0 ? "（文件名写的第 " + hintSeason + " 季不对，以季名为准）" : "")
                                        + " ｜ ";
                                    hintSeason = ns;
                                }
                                else if (ns <= 0)
                                {
                                    byNameHow = "";
                                }

                                int season, episode;
                                string how;
                                TmdbService.MapSeason(show.Seasons, tmdb.GetPartStarts(show),
                                    hintSeason, r.OrigEpisode, r.OrigExplicitSE, tmdb.GetEpisodePartStarts(show),
                                    out season, out episode, out how, seasonLocalHints.Contains(hintSeason));
                                if (byNameHow.Length > 0) how = byNameHow + how;
                                r.TmdbSeason = season;
                                r.TmdbEpisode = episode;
                                r.TmdbNote = show.Name + " · " + how + " · id " + show.Id;
                            }
                            try { tmdb.SaveExtra(show); } catch (Exception) { }   // 季名/分部起点写回离线库
                            if (show.Name.Length > 0 && show.Name != title) Interlocked.Increment(ref gotName);
                            Interlocked.Increment(ref doneCount);
                        }
                    });
                    ts[i].IsBackground = true;
                    ts[i].Start();
                }
                for (int i = 0; i < lanes; i++) ts[i].Join();

                try { tick.Stop(); } catch { }
                MethodInvoker finish = delegate
                {
                    bool aborted = analysisAbort;
                    analyzeDoneAt = DateTime.Now;
            analyzing = false;
                    analysisAbort = false;
                    analysisPause = false;
                    NotifyScanChanged();
                    TmdbService.IgnoreOffline = false;
                    try { txtKey.Enabled = true; } catch { }
                    try { tick.Dispose(); } catch { }
                    var swList = System.Diagnostics.Stopwatch.StartNew();
                    ApplyOptions(false);     // 只重算数据；表格由下面的 SortRows→RebuildList 一次性重建
                    try { SortRows(false); } catch (Exception ex) { Info("重排失败：" + ex.Message); }     // 分析后按番分组重排
                    Info("列表收尾耗时 " + swList.Elapsed.TotalSeconds.ToString("0.0") + " 秒（" + rows.Count + " 行）");
                    // 离线库 / 分析缓存 / TMDB 日志都写到 SMB 上，放后台线程写，别把界面卡住
                    {
                        Thread saveThread = new Thread(delegate ()
                        {
                            try { OfflineDb.Save(); } catch { }     // 成功的查询存进离线库，下次不用联网
                            try { SaveAnalysisCache(); } catch { }
                            try { FlushTmdbLog(); } catch { }
                        });
                        saveThread.IsBackground = true;
                        saveThread.Start();
                    }
                    if (netDead && gotName == 0)
                        Info("TMDB 连不上（网络/代理问题），已停止逐个重试：" + fail + "/" + total + " 个失败");
                    else
                    Info("TMDB 分析完成：" + total + "/" + total + " ｜ 取到中文名 " + gotName + " 部 ｜ 失败 " + fail
                        + " 次 ｜ 耗时 " + (DateTime.Now - t0).TotalSeconds.ToString("0.0") + " 秒"
                        + " ｜ 勾选 " + CountChecked() + " 个（共 " + rows.Count + " 个文件）"
                        + " ｜ 内存命中 " + TmdbService.MemHits + " 次 / 离线库命中 " + TmdbService.OfflineHits + " 次 / 联网 " + TmdbService.NetQueries + " 次 ｜ 离线库 " + OfflineDb.Count + " 条（" + TmdbService.CurrentHost + "）");
                    if (pendingTmdbRefresh)
                    {
                        pendingTmdbRefresh = false;
                        AsyncTmdb(true);
                    }
                };
                try
                {
                    if (IsHandleCreated) BeginInvoke(finish);
                }
                catch { }
            });
            worker0.IsBackground = true;
            worker0.Start();
        }
        readonly System.Text.StringBuilder tmdbLogBuf = new System.Text.StringBuilder();

        void LogDbg(string text)
        {
            try { LogFile.AppendCapped(Path.Combine(Path.GetDirectoryName(TmdbLogPath), "mvdbg.txt"), DateTime.Now.ToString("HH:mm:ss") + " " + text + "\r\n", 0); } catch (Exception) { }
        }

        // ------------------------------------------------------------ 分析结果缓存
        // 同一个文件（完整路径 + 修改时间不变）上次分析过的结果存下来，
        // 下次打开同一文件夹直接套用，不用再走一遍 TMDB。

        readonly Dictionary<string, string> analysisCache = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        readonly object analysisCacheLock = new object();

        void SaveAnalysisCacheInBackground()
        {
            Thread th = new Thread(delegate ()
            {
                try { SaveAnalysisCache(); } catch (Exception) { }
            });
            th.IsBackground = true;
            th.Start();
        }

        static string CacheKeyOf(Row r)
        {
            return (r.OldFull ?? r.OldName ?? "") + "|" + r.FileTime.Ticks;
        }

        void LoadAnalysisCache()
        {
            Dictionary<string, string> tmp = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (File.Exists(AnalysisCachePath))
                {
                    foreach (string line in File.ReadAllLines(AnalysisCachePath, Encoding.UTF8))
                    {
                        if (string.IsNullOrEmpty(line) || line[0] == '#') continue;
                        int tab = line.IndexOf('\t');
                        if (tab <= 0) continue;
                        tmp[line.Substring(0, tab)] = line.Substring(tab + 1);
                    }
                }
            }
            catch (Exception) { }
            lock (analysisCacheLock)
            {
                analysisCache.Clear();
                foreach (KeyValuePair<string, string> kv in tmp) analysisCache[kv.Key] = kv.Value;
            }
        }

        string PackRow(Row r)
        {
            return (r.IsMovie ? "1" : "0") + "\u001F" + (r.MovieCandidate ? "1" : "0") + "\u001F" + r.MovieYear
                + "\u001F" + (r.TmdbTitle ?? "") + "\u001F" + r.TmdbSeason + "\u001F" + r.TmdbEpisode
                + "\u001F" + (r.TmdbNote ?? "") + "\u001F" + (r.OrigTitle ?? "")
                + "\u001F" + r.OrigSeason + "\u001F" + r.OrigEpisode + "\u001F" + (r.OrigExplicitSE ? "1" : "0");
        }

        bool UnpackRow(Row r, string data)
        {
            string[] p = data.Split('\u001F');
            if (p.Length >= 11)
            {
                r.IsMovie = p[0] == "1";
                r.MovieCandidate = p[1] == "1";
                int my; int.TryParse(p[2], out my); r.MovieYear = my;
                r.TmdbTitle = p[3] ?? "";
                int s, e; int.TryParse(p[4], out s); int.TryParse(p[5], out e);
                r.TmdbSeason = s; r.TmdbEpisode = e;
                r.TmdbNote = p[6] ?? "";
                r.OrigTitle = p[7] ?? "";
                int os, oe; int.TryParse(p[8], out os); int.TryParse(p[9], out oe);
                r.OrigSeason = os; r.OrigEpisode = oe;
                r.OrigExplicitSE = p[10] == "1";
                return true;
            }
            if (p.Length >= 7)
            {
                // 正式版旧格式（8 段，没有电影字段）：共用 分析结果缓存.txt 时要能读
                r.IsMovie = false;
                r.MovieCandidate = false;
                r.MovieYear = 0;
                r.TmdbTitle = p[0] ?? "";
                int s, e; int.TryParse(p[1], out s); int.TryParse(p[2], out e);
                r.TmdbSeason = s; r.TmdbEpisode = e;
                r.TmdbNote = p[3] ?? "";
                r.OrigTitle = p[4] ?? "";
                int os, oe; int.TryParse(p[5], out os); int.TryParse(p[6], out oe);
                r.OrigSeason = os; r.OrigEpisode = oe;
                r.OrigExplicitSE = p.Length > 7 && p[7] == "1";
                return true;
            }
            return false;
        }

        /// <summary>把上次的结果套到这次扫描出来的行上（同一文件内容没变才用）。</summary>
        int lastRestoredCount = 0;

        void ApplyCachedToRows(List<Row> list, RecomputeSnap s)
        {
            lastRestoredCount = 0;
            foreach (Row r in list)
            {
                string data;
                lock (analysisCacheLock) { if (!analysisCache.TryGetValue(CacheKeyOf(r), out data)) continue; }
                if (!UnpackRow(r, data)) continue;
                r.Manual = false;
                RecomposeWith(r, s);
                lastRestoredCount++;
            }
        }

        /// <summary>还需要实时去 TMDB 查的行数（同 NeedTmdbAnalysis 的判定）。</summary>
        bool HasAnalysisCache(Row r)
        {
            lock (analysisCacheLock) return analysisCache.ContainsKey(CacheKeyOf(r));
        }

        int CountRowsNeedingTmdb()
        {
            int n = 0;
            foreach (Row r in rows)
            {
                if (HasAnalysisCache(r)) continue;          // 已有上次结果：不用再查
                if (r.IsMovie) continue;
                if (r.MovieCandidate) { n++; continue; }
                if (r.Info == null || !r.Info.Ok) continue;
                if (string.IsNullOrEmpty(r.OrigTitle)) continue;
                n++;
            }
            return n;
        }

        /// <summary>重新打开同一目录时，如果每个文件都有上次的结果，就不再自动跑 TMDB。</summary>
        bool NeedTmdbAnalysis()
        {
            foreach (Row r in rows)
            {
                if (HasAnalysisCache(r)) continue;             // 上次分析过（包括查不到/失败）就不再重跑
                if (r.IsMovie) continue;
                if (r.MovieCandidate) return true;             // 还没识别的电影候选
                if (r.Info == null || !r.Info.Ok) continue;
                if (string.IsNullOrEmpty(r.OrigTitle)) continue;
                return true;
            }
            return false;
        }

        void SaveAnalysisCache()
        {
            try
            {
                lock (analysisCacheLock)
                {
                foreach (Row r in rows)
                {
                    // 只要参与过分析就记下来（查不到/待识别电影也记），否则下次打开会因为"有未缓存文件"而整批重跑
                    bool analyzed = (r.Info != null && r.Info.Ok && !string.IsNullOrEmpty(r.OrigTitle)) || r.MovieCandidate || r.IsMovie;
                    if (!analyzed) continue;
                    analysisCache[CacheKeyOf(r)] = PackRow(r);
                }
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("# 每个文件上次的 TMDB 分析结果（文件没变就直接复用，不用重查）");
                foreach (KeyValuePair<string, string> kv in analysisCache) sb.AppendLine(kv.Key + "\t" + kv.Value);
                File.WriteAllText(AnalysisCachePath, sb.ToString(), new UTF8Encoding(false));
                }
            }
            catch (Exception) { }
        }
        void LogTmdb(string query, TmdbShow show, string err)
        {
            // 逐条写盘太慢（500 条要几十秒，杀软每次扫描），先攒着，分析结束一次性写
            try
            {
                if (show == null) tmdbLogBuf.AppendLine("  查询：" + query + "  → 失败：" + err);
                else tmdbLogBuf.AppendLine("  查询：" + query + "  →  " + show.Name + "   [id " + show.Id + " · "
                    + show.Seasons.Count + " 季 · 名字来源 " + show.NameSource + "]");
            }
            catch { }
        }

        void FlushTmdbLog()
        {
            try
            {
                if (tmdbLogBuf.Length == 0) return;
                string text = tmdbLogBuf.ToString();
                tmdbLogBuf.Length = 0;
                LogFile.AppendCapped(TmdbLogPath, text, 1024 * 1024);
            }
            catch { }
        }

        // ------------------------------------------------------------ 改名

        void DoRename()
        {
            ReadChecksFromGrid();   // 用户是直接点表格的，改名前以表格为准
            List<Row> todo = new List<Row>();
            foreach (Row r in rows) if (r.Checked && r.NewName.Length > 0 && r.NewName != r.OldName) todo.Add(r);
            if (todo.Count == 0) { Info("没有勾选需要重命名的文件"); return; }

            // 视频 + 旁边的字幕（.ass/.srt 等）一起改
            List<string[]> pairs = new List<string[]>();
            int subCount = 0;
            foreach (Row r in todo)
            {
                pairs.Add(new string[] { r.OldFull, Path.Combine(Path.GetDirectoryName(r.OldFull), r.NewName) });
                foreach (string[] sp in Sidecars.Pairs(r.OldFull, r.NewName))
                {
                    pairs.Add(sp);
                    subCount++;
                }
            }

            string q = "确定重命名勾选的 " + todo.Count + " 个文件吗？";
            if (subCount > 0) q += "\n（另有 " + subCount + " 个字幕会跟着一起改名）";
            if (MessageBox.Show(DesktopOwner ?? this, q, "确认", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;

            int fail;
            List<string> errors;
            List<string[]> done = RenameOps.Apply(pairs, out fail, out errors);
            if (done.Count > 0) History.Append(HistoryPath, done, txtPath.Text.Trim());
            if (done.Count > 0)
            {
                // 改名后把分析缓存挂到新文件名上：下次打开不用再分析
                try
                {
                    foreach (Row r in todo)
                    {
                        string nf = Path.Combine(Path.GetDirectoryName(r.OldFull), r.NewName);
                        analysisCache[nf + "|" + r.FileTime.Ticks] = PackRow(r);
                    }
                    SaveAnalysisCacheInBackground();
                }
                catch (Exception) { }
            }

            StringBuilder msg = new StringBuilder();
            msg.Append("成功 ").Append(done.Count).Append(" 个，失败 ").Append(fail).Append(" 个。\n");
            if (subCount > 0) msg.Append("其中包含 ").Append(subCount).Append(" 个字幕文件。\n");
            if (errors.Count > 0)
            {
                msg.Append("\n失败原因：\n");
                int n = Math.Min(5, errors.Count);
                for (int i = 0; i < n; i++) msg.Append("· ").AppendLine(errors[i]);
                if (errors.Count > n) msg.Append("……（其余同理，共 ").Append(errors.Count).Append(" 条）\n");
            }
            if (done.Count > 0) msg.Append("\n（「撤销上次」可恢复；每次记录都存进了重命名历史，关掉程序也不会丢）");
            MessageBox.Show(DesktopOwner ?? this, msg.ToString(), "重命名结果", MessageBoxButtons.OK, MessageBoxIcon.Information);
            AsyncRefresh();
        }

        /// <summary>把一批历史记录回退；历史里如果只记了文件名，用批次目录补全后再改。</summary>
        List<string[]> UndoBatch(HistoryBatch b, out int fail, out List<string> errors)
        {
            List<string[]> back = new List<string[]>();
            foreach (string[] f in b.Files)
            {
                string newPath = History.FullPath(b.Folder, f[1]);
                string oldPath = History.FullPath(b.Folder, f[0]);
                back.Add(new string[] { newPath, oldPath });
            }
            return RenameOps.Apply(back, out fail, out errors);
        }

        void DoUndo()
        {
            List<HistoryBatch> h = History.Load(HistoryPath);
            int idx = -1;
            for (int i = h.Count - 1; i >= 0; i--) if (!h[i].Undone && h[i].Files.Count > 0) { idx = i; break; }
            if (idx < 0) { Info("没有可撤销的重命名记录"); return; }
            HistoryBatch b = h[idx];
            if (MessageBox.Show(DesktopOwner ?? this, "把 " + b.Files.Count + " 个文件改回这批重命名之前的样子？\n批次：" + b.Time,
                "撤销", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;

            int fail;
            List<string> errors;
            List<string[]> done = UndoBatch(b, out fail, out errors);
            if (fail == 0 && done.Count == b.Files.Count) History.MarkUndone(HistoryPath, b);
            if (errors.Count > 0)
            {
                StringBuilder sb = new StringBuilder();
                sb.Append("已恢复 ").Append(done.Count).Append(" 个，失败 ").Append(fail).Append(" 个。\n\n失败原因：\n");
                int n = Math.Min(5, errors.Count);
                for (int i = 0; i < n; i++) sb.Append("· ").AppendLine(errors[i]);
                if (errors.Count > n) sb.Append("……（其余同理，共 ").Append(errors.Count).Append(" 条）");
                MessageBox.Show(DesktopOwner ?? this, sb.ToString(), "撤销结果", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            Info("已恢复 " + done.Count + " 个文件" + (fail > 0 ? "，失败 " + fail + " 个" : ""));
            AsyncRefresh();
        }

        void ShowHistory()
        {
            List<HistoryBatch> h = History.Load(HistoryPath);
            Form f = new Form();
            f.Text = "重命名历史";
            f.ClientSize = new Size(760, 420);
            f.StartPosition = FormStartPosition.CenterParent;
            f.Font = Font;

            ListView lv = new ListView();
            lv.View = View.Details;
            lv.FullRowSelect = true;
            lv.SetBounds(10, 10, 740, 340);
            lv.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;
            lv.Columns.Add("时间", 150);
            lv.Columns.Add("文件数", 70);
            lv.Columns.Add("状态", 80);
            lv.Columns.Add("目录", 430);
            for (int i = h.Count - 1; i >= 0; i--)
            {
                ListViewItem it = new ListViewItem(h[i].Time);
                it.SubItems.Add(h[i].Files.Count.ToString());
                it.SubItems.Add(h[i].Undone ? "已回退" : "未回退");
                it.SubItems.Add(h[i].Folder);
                it.Tag = h[i];
                lv.Items.Add(it);
            }
            f.Controls.Add(lv);

            Button undo = new Button();
            undo.Text = "回退选中的批次";
            undo.SetBounds(10, 358, 140, 30);
            undo.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            undo.Click += delegate
            {
                if (lv.SelectedItems.Count == 0) { MessageBox.Show(f, "请先选一批。"); return; }
                HistoryBatch b = lv.SelectedItems[0].Tag as HistoryBatch;
                if (b.Undone) { MessageBox.Show(f, "这批已经回退过了。"); return; }
                int fail; List<string> errs;
                List<string[]> done = UndoBatch(b, out fail, out errs);
                bool allOk = fail == 0 && done.Count == b.Files.Count;
                if (allOk) { History.MarkUndone(HistoryPath, b); lv.SelectedItems[0].SubItems[2].Text = "已回退"; }
                string msg = "已恢复 " + done.Count + " 个文件。";
                if (errs.Count > 0) msg += "\n失败 " + fail + " 个：\n· " + errs[0];
                MessageBox.Show(f, msg);
            };
            f.Controls.Add(undo);

            Button close = new Button();
            close.Text = "关闭";
            close.SetBounds(160, 358, 90, 30);
            close.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            close.Click += delegate { f.Close(); };
            f.Controls.Add(close);
            f.ShowDialog(DesktopOwner ?? this);
        }

        // ------------------------------------------------------------ 其它

        internal void SetAllChecked(bool v, bool onlyTodo)
        {
            foreach (Row r in rows)
            {
                // 已符合规则（新名 == 原名）的不勾选，全选也一样
                r.Checked = v && r.NewName.Length > 0 && r.NewName != r.OldName;
            }
            RebuildList();
        }

        void SelectRow(Row want)
        {
            foreach (DataGridViewRow gr in grid.Rows)
                if (gr.Tag == want) { gr.Selected = true; grid.CurrentCell = gr.Cells[1]; return; }
        }

        Row FirstChecked()
        {
            foreach (Row r in rows) if (r.Checked) return r;
            return null;
        }

        void ManualEdit()
        {
            Row r = null;
            if (grid.CurrentRow != null) r = grid.CurrentRow.Tag as Row;
            if (r == null) r = FirstChecked();
            if (r == null) { Info("先选一行（或先勾选要改的文件）"); return; }
            string cur = r.NewName;
            string input = DesktopPrompt != null
                ? DesktopPrompt("手动指定新文件名（留空=恢复自动）", "原名：" + r.OldName, cur)
                : Prompt("手动指定新文件名（留空=恢复自动）", "原名：" + r.OldName, cur);
            if (input == null) return;
            input = input.Trim();
            if (input.Length == 0) { r.Manual = false; Recompose(r); }
            else
            {
                r.Manual = true;
                r.NewName = NamingEngine.Sanitize(input);
                r.Info = new NameResult();
                r.Info.Ok = true;
            }
            UpdateRow(r);
            UpdateSummary();
        }

        static GraphicsPath RoundRect(Rectangle r, int radius)
        {
            GraphicsPath path = new GraphicsPath();
            int d = radius * 2;
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        static void StyleButton(Button b, bool primary)
        {
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderSize = 0;
            b.BackColor = primary ? Color.FromArgb(197, 223, 248) : Color.FromArgb(248, 250, 254);
            b.ForeColor = Color.FromArgb(32, 36, 53);
            b.Font = new Font("Microsoft YaHei UI", 9.5F);
            b.Cursor = Cursors.Hand;
            using (GraphicsPath path = RoundRect(new Rectangle(0, 0, b.Width, b.Height), 6)) b.Region = new Region(path);
        }

        /// <summary>跟主界面同款样式的输入框（圆角卡片 + 细线 + 玻璃按钮）。</summary>
        string Prompt(string caption, string label, string def)
        {
            const int W = 680, H = 218;
            Form f = new Form();
            f.Text = caption;
            f.FormBorderStyle = FormBorderStyle.None;
            f.StartPosition = FormStartPosition.CenterParent;
            f.ClientSize = new Size(W, H);
            f.BackColor = Color.FromArgb(248, 249, 254);
            f.Font = new Font("Microsoft YaHei UI", 9.5F);
            f.ShowInTaskbar = false;
            using (GraphicsPath path = RoundRect(new Rectangle(0, 0, W, H), 12)) f.Region = new Region(path);
            f.Paint += delegate (object s, PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using (GraphicsPath path = RoundRect(new Rectangle(0, 0, W - 1, H - 1), 12))
                using (Pen pen = new Pen(Color.FromArgb(212, 220, 234), 1f))
                    e.Graphics.DrawPath(pen, path);
            };

            Label title = new Label();
            title.Text = caption;
            title.Font = new Font("Microsoft YaHei UI", 12f, FontStyle.Bold);
            title.ForeColor = Color.FromArgb(32, 36, 53);
            title.SetBounds(20, 14, W - 70, 26);
            f.Controls.Add(title);

            Button close = new Button();
            close.Text = "✕";
            close.SetBounds(W - 44, 12, 30, 26);
            StyleButton(close, false);
            close.Click += delegate { f.DialogResult = DialogResult.Cancel; f.Close(); };
            f.Controls.Add(close);

            Label l = new Label();
            l.Text = label;
            l.ForeColor = Color.FromArgb(74, 90, 114);
            l.AutoEllipsis = true;
            l.SetBounds(20, 48, W - 40, 38);
            f.Controls.Add(l);

            Panel box = new Panel();
            box.BackColor = Color.White;
            box.SetBounds(20, 92, W - 40, 36);
            box.Paint += delegate (object s, PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using (GraphicsPath path = RoundRect(new Rectangle(0, 0, box.Width - 1, box.Height - 1), 6))
                using (Pen pen = new Pen(Color.FromArgb(180, 195, 214), 1f))
                    e.Graphics.DrawPath(pen, path);
            };
            f.Controls.Add(box);

            TextBox t = new TextBox();
            t.BorderStyle = BorderStyle.None;
            t.Text = def ?? "";
            t.Font = new Font("Microsoft YaHei UI", 9.5F);
            t.SetBounds(10, 9, box.Width - 20, 20);
            t.SelectAll();
            box.Controls.Add(t);

            Button ok = new Button();
            ok.Text = "确定";
            ok.SetBounds(W - 196, H - 56, 84, 34);
            StyleButton(ok, true);
            ok.DialogResult = DialogResult.OK;
            f.Controls.Add(ok);

            Button cancel = new Button();
            cancel.Text = "取消";
            cancel.SetBounds(W - 104, H - 56, 84, 34);
            StyleButton(cancel, false);
            cancel.DialogResult = DialogResult.Cancel;
            f.Controls.Add(cancel);

            // 拖动窗口
            Point dragFrom = Point.Empty;
            bool dragging = false;
            MouseEventHandler down = delegate (object s, MouseEventArgs e) { dragging = true; dragFrom = new Point(e.X, e.Y); };
            MouseEventHandler move = delegate (object s, MouseEventArgs e)
            {
                if (!dragging) return;
                Point p = f.PointToScreen(new Point(e.X, e.Y));
                f.Location = new Point(p.X - dragFrom.X, p.Y - dragFrom.Y);
            };
            MouseEventHandler up = delegate { dragging = false; };
            title.MouseDown += down; title.MouseMove += move; title.MouseUp += up;
            f.MouseDown += down; f.MouseMove += move; f.MouseUp += up;

            f.AcceptButton = ok;
            f.CancelButton = cancel;
            f.Shown += delegate { t.Focus(); t.SelectAll(); };
            return f.ShowDialog(DesktopOwner ?? this) == DialogResult.OK ? t.Text : null;
        }

        void ApplyTitleToChecked()
        {
            string t = DesktopPrompt != null
                ? DesktopPrompt("统一标题", "填好标题后套用到所有勾选的行", "")
                : Prompt("统一标题", "填好标题后套用到所有勾选的行", "");
            if (t == null) return;
            if (t.Trim().Length == 0) { Info("请先输入要统一使用的标题"); return; }
            int n = 0;
            Dictionary<string, string> map = TitleMap.Load(TitleMapPath);   // 记住：同一部片子以后自动用
            int remembered = 0;
            foreach (Row r in rows)
            {
                if (!r.Checked || !r.Info.Ok) continue;
                r.TmdbTitle = t.Trim();
                r.TitleFromMap = true;
                Recompose(r);
                UpdateRow(r);
                n++;
                if (!string.IsNullOrEmpty(r.OrigTitle) && !map.ContainsKey(r.OrigTitle))
                {
                    map[r.OrigTitle] = t.Trim();
                    remembered++;
                }
            }
            if (remembered > 0)
            {
                TitleMap.Save(TitleMapPath, map);
                Info("已把标题「" + t.Trim() + "」套用到 " + n + " 个文件，并记进片名对照表 "
                    + new FileInfo(TitleMapPath).Name + "（" + remembered + " 部）");
            }
            else Info("已把标题「" + t.Trim() + "」套用到 " + n + " 个文件");
            UpdateSummary();
        }

        void OpenFolder()
        {
            string dir = txtPath.Text.Trim();
            if (dir.Length == 0 || !Directory.Exists(dir)) { Info("请先选择文件夹。"); return; }
            try { System.Diagnostics.Process.Start("explorer.exe", "/e,\"" + dir + "\""); }
            catch (Exception ex) { MessageBox.Show(DesktopOwner ?? this, "打开目录失败：" + ex.Message); }
        }

        void ConvertText()
        {
            string[] lines = txtIn.Text.Replace("\r\n", "\n").Split('\n');
            StringBuilder sb = new StringBuilder();
            int ok = 0, skip = 0;
            NameOptions o = CurrentOptions(null);
            o.ExtOverride = "";
            foreach (string raw in lines)
            {
                string line = raw.Trim();
                if (line.Length == 0) { sb.AppendLine(); continue; }
                NameResult r = NamingEngine.Convert(line, o);
                if (r.Ok) { sb.AppendLine(r.NewName); ok++; }
                else { sb.AppendLine("【跳过：" + r.Reason + "】" + line); skip++; }
            }
            txtOut.Text = sb.ToString();
            Info("文本转换完成：成功 " + ok + " 行，跳过 " + skip + " 行");
        }

        void CopyOut()
        {
            if (txtOut.Text.Length == 0) { Info("还没有结果。"); return; }
            try
            {
                Clipboard.SetText(txtOut.Text);
                Info("已复制到剪贴板。");
            }
            catch (Exception ex) { Info("复制失败：" + ex.Message); }
        }

        static string SelfTestSafeWorkingDir()
        {
            try
            {
                string cwd = Environment.CurrentDirectory;
                if (!string.IsNullOrEmpty(cwd) && cwd.StartsWith("\\\\")) return "C:\\";
            }
            catch { }
            return null;
        }
    }
}
