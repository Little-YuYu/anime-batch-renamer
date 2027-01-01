using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Shell;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace AnimeRenamer
{
    public partial class RenameForm
    {
        internal Forms.IWin32Window DesktopOwner;
        internal Action<string> DesktopMessage;
        internal Func<string, string, string, string, bool, bool> DesktopConfirm;   // 标题、正文、是、否、默认是
        internal Func<string, string, string, string> DesktopPrompt;   // 标题、说明、默认值 → 输入结果
        internal string DesktopPath { get { return txtPath.Text; } set { txtPath.Text = value; } }
        internal string DesktopTemplate { get { return txtTpl.Text; } set { if (txtTpl.Text != value) txtTpl.Text = value; } }
        internal bool DesktopSubfolders { get { return chkSubDirs.Checked; } set { chkSubDirs.Checked = value; } }
        internal string DesktopStatus { get { return status.Text.Trim(); } }

        internal void DesktopAction(string action, Row current)
        {
            if (current != null)
            {
                var item = FindItem(current);
                if (item != null) grid.CurrentCell = item.Cells[1];
            }
            else if (action == "Manual") grid.CurrentCell = null;

            switch (action)
            {
                case "Browse": PickFolder(); break;
                case "OpenFolder": OpenFolder(); break;
                case "Scan": AsyncRefresh(); break;
                case "Rename": DoRename(); break;
                case "Match": DesktopTmdbClick(); break;
                case "Manual": ManualEdit(); break;
                case "ApplyTitle": ApplyTitleToChecked(); break;
                case "CheckAll": SetAllChecked(true, false); break;
                case "CheckTodo": SetAllChecked(true, true); break;
                case "Uncheck": SetAllChecked(false, false); break;
                case "Undo": DoUndo(); break;
                case "History": ShowHistory(); break;
                case "Import": ClickForTest(btnImportDb); break;
                case "Export": ClickForTest(btnExportDb); break;
                case "ClearCaches": ClearAllCaches(); break;
            }
        }

        internal void DesktopSort(int column)
        {
            Grid_HeaderClick(grid, new Forms.DataGridViewCellMouseEventArgs(column, -1, 0, 0,
                new Forms.MouseEventArgs(Forms.MouseButtons.Left, 1, 0, 0, 0)));
        }

        internal string DesktopConvert(string input)
        {
            txtIn.Text = input;
            ConvertText();
            return txtOut.Text;
        }

        internal PreviewEntry[] DesktopEntries()
        {
            return grid.Rows.Cast<Forms.DataGridViewRow>().Where(item => item.Tag is Row)
                .Select(item => new PreviewEntry((Row)item.Tag, item)).ToArray();
        }

        internal void DesktopCheck(Row row, bool value)
        {
            var item = FindItem(row);
            if (item != null) item.Cells[0].Value = value;
        }

        internal void DesktopSave(Rect bounds)
        {
            Location = new System.Drawing.Point((int)bounds.X, (int)bounds.Y);
            ClientSize = new System.Drawing.Size((int)bounds.Width, (int)bounds.Height);
            SaveSettingsFromUi();
        }

        internal void DesktopOptions(Window owner)
        {
            var dialog = RenameDesktop.Dialog(owner, "命名规则和 TMDB", 590, 520);
            var content = new StackPanel { Margin = new Thickness(20) };
            RenameDesktop.SetDialogContent(dialog, new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            var templateField = new StackPanel { Margin = new Thickness(0, 0, 15, 5) };
            content.Children.Add(templateField);
            templateField.Children.Add(new TextBlock { Text = "命名模板", Margin = new Thickness(0, 0, 0, 4) });
            System.Windows.Controls.Grid.SetIsSharedSizeScope(content, true);
            var templateRow = new Grid();
            templateRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            templateRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, SharedSizeGroup = "SettingsRowButtons" });
            templateField.Children.Add(templateRow);
            var template = new TextBox { Text = txtTpl.Text, MinHeight = 31, VerticalContentAlignment = VerticalAlignment.Center };
            RenameDesktop.AttachWin11TextMenu(template);
            var reset = new Button { Content = "恢复默认模板", Margin = new Thickness(8, 0, 0, 0), MinHeight = 33, VerticalAlignment = VerticalAlignment.Center };
            reset.Click += delegate { template.Text = "{title}.{se}{tags}.{group}"; };
            reset.Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(210, 220, 232, 247));
            System.Windows.Controls.Grid.SetColumn(reset, 1);
            templateRow.Children.Add(reset);
            System.Windows.Controls.Grid.SetColumn(template, 0);
            templateRow.Children.Add(template);

            var numbers = new StackPanel { Orientation = Orientation.Horizontal };
            content.Children.Add(numbers);
            var season = RenameDesktop.Field(numbers, "默认季号（0–99）", numSeason.Value.ToString(CultureInfo.InvariantCulture));
            var width = RenameDesktop.Field(numbers, "集数位数（1–4）", numEpW.Value.ToString(CultureInfo.InvariantCulture));
            season.Width = width.Width = 160;

            var flags = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2, Margin = new Thickness(0, 10, 0, 6) };
            content.Children.Add(flags);
            var source = new[] { chkReorder, chkDropContainer, chkUseFolder, chkSubDirs, chkSimp, chkTmdbSeason, chkTmdbTitle, chkTmdbAuto };
            var labels = new[] { "重排规格", "省略重复容器", "用文件夹名补标题", "包含子文件夹", "中文名优先简体", "采用 TMDB 季集", "使用 TMDB 中文名", "载入后自动分析" };
            var checks = source.Select((field, index) =>
            {
                var check = new CheckBox { Content = labels[index], IsChecked = field.Checked, Margin = new Thickness(0, 0, 18, 8), Style = (Style)owner.FindResource("OptionSwitch") };
                flags.Children.Add(check);
                return check;
            }).ToArray();
            content.Children.Add(new TextBlock { Text = "TMDB API Key", Margin = new Thickness(0, 5, 0, 5) });
            var keyRow = new Grid { Margin = new Thickness(0, 0, 15, 5) };
            keyRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            keyRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, SharedSizeGroup = "SettingsRowButtons" });
            content.Children.Add(keyRow);
            var key = new PasswordBox { Password = txtKey.Text, MinHeight = 31, Padding = new Thickness(8, 0, 8, 0), VerticalContentAlignment = VerticalAlignment.Center,
                Style = (Style)owner.FindResource(typeof(PasswordBox)) };
            RenameDesktop.AttachWin11PasswordMenu(key);
            System.Windows.Controls.Grid.SetColumn(key, 0);
            keyRow.Children.Add(key);
            var saveButton = new Button { Content = "保存", Margin = new Thickness(8, 0, 0, 0), MinHeight = 33, VerticalAlignment = VerticalAlignment.Center };
            saveButton.Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(220, 176, 213, 252));
            saveButton.FontWeight = FontWeights.SemiBold;
            saveButton.Click += delegate
            {
                int parsedSeason, parsedWidth;
                if (!int.TryParse(season.Text, out parsedSeason) || parsedSeason < 0 || parsedSeason > 99
                    || !int.TryParse(width.Text, out parsedWidth) || parsedWidth < 1 || parsedWidth > 4)
                {
                    MessageBox.Show(owner, "默认季号应为 0–99，集数位数应为 1–4。");
                    return;
                }
                bool rescan = chkSubDirs.Checked != (checks[3].IsChecked == true);
                loading = true;
                try
                {
                    txtTpl.Text = template.Text;
                    numSeason.Value = parsedSeason;
                    numEpW.Value = parsedWidth;
                    txtKey.Text = key.Password;
                    for (int i = 0; i < source.Length; i++) source[i].Checked = checks[i].IsChecked == true;
                }
                finally { loading = false; }
                TmdbService.PreferSimplified = chkSimp.Checked;
                SaveSettingsFromUi();          // 保存设置即可，列表先不动
                RenameDesktop.CloseSettings(dialog);
                Info("设置已保存（列表未更新，点「分析并预览」后按新设置重算）");
            };
            System.Windows.Controls.Grid.SetColumn(saveButton, 1);
            keyRow.Children.Add(saveButton);
            var commands = new WrapPanel { Margin = new Thickness(0, 13, 0, 0) };
            content.Children.Add(commands);
            RenameDesktop.AddButton(commands, "导入离线库", delegate { DesktopAction("Import", null); });
            RenameDesktop.AddButton(commands, "导出离线库", delegate { DesktopAction("Export", null); });
            RenameDesktop.AddButton(commands, "清空缓存", delegate { DesktopAction("ClearCaches", null); });
            RenameDesktop.AddButton(commands, "取消", delegate { RenameDesktop.CloseSettings(dialog); });
            foreach (Button button in commands.Children)
            {
                button.Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(210, 220, 232, 247));
                button.MinHeight = 33;
            }
            RenameDesktop.ShowSettingsOverlay(dialog);
        }
    }

    internal sealed class DesktopOwnerHandle : Forms.IWin32Window
    {
        public DesktopOwnerHandle(IntPtr handle) { Handle = handle; }
        public IntPtr Handle { get; private set; }
    }

    public sealed class PreviewEntry : System.ComponentModel.INotifyPropertyChanged
    {
        internal readonly Row Row;
        internal Action<Row, bool> OnCheck;
        bool displayedCheck;
        public event System.ComponentModel.PropertyChangedEventHandler PropertyChanged;
        internal void RefreshCheck()
        {
            if (displayedCheck == Row.Checked) return;
            displayedCheck = Row.Checked;
            var changed = PropertyChanged;
            if (changed != null) changed(this, new System.ComponentModel.PropertyChangedEventArgs("Checked"));
        }
        internal PreviewEntry(Row row, Forms.DataGridViewRow item)
        {
            Row = row;
            displayedCheck = row.Checked;
            Original = Convert.ToString(item.Cells[1].Value);
            Proposed = Convert.ToString(item.Cells[2].Value);
            Status = Convert.ToString(item.Cells[3].Value);
            Detail = Convert.ToString(item.Cells[4].Value);
        }
        public bool Checked
        {
            get { return Row.Checked; }
            set
            {
                if (OnCheck == null || Row.Checked == value) return;
                OnCheck(Row, value);
                RefreshCheck();
            }
        }
        public string Original { get; private set; }
        public string Proposed { get; private set; }
        public string Status { get; private set; }
        public string Detail { get; private set; }
    }

    public sealed class ActivityEntry
    {
        public string Time { get; set; }
        public string Message { get; set; }
        public string Level { get; set; }
        public System.Windows.Media.Brush LevelBrush { get; set; }
    }

    internal sealed class RenameDesktop
    {
        readonly RenameForm engine;
        readonly DataGrid entries;
        readonly TextBox path;
        readonly TextBox templateField;
        readonly CheckBox subfolders;
        bool updatingControls;
        readonly ListView activity;
        readonly TextBlock summary;
        bool refreshQueued;

        bool closing;
        bool acrylicActive;

        const int SystemBackdropType = 38;
        const int TransientWindowBackdrop = 3;
        const int WindowCornerPreference = 33;
        const int RoundWindowCorners = 2;

        // ---- WM_DROPFILES：不依赖 OLE 的拖放（分层窗口也能用） ----
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern void DragAcceptFiles(IntPtr hwnd, bool accept);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern uint DragQueryFile(IntPtr hDrop, uint iFile, System.Text.StringBuilder lpszFile, uint cch);
        [DllImport("shell32.dll")] static extern void DragFinish(IntPtr hDrop);

        IntPtr DropFilesHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            const int WM_DROPFILES = 0x0233;
            if (msg != WM_DROPFILES) return IntPtr.Zero;
            handled = true;
            try
            {
                uint count = DragQueryFile(wParam, 0xFFFFFFFF, null, 0);
                if (count > 0)
                {
                    var sb = new System.Text.StringBuilder(1024);
                    DragQueryFile(wParam, 0, sb, (uint)sb.Capacity);
                    string first = sb.ToString();
                    string folder = File.Exists(first) ? Path.GetDirectoryName(first) : first;
                    if (Directory.Exists(folder))
                    {
                        path.Text = folder;
                        Run("Scan");
                    }
                }
            }
            catch (Exception ex) { try { ShowMessage("拖放失败：" + ex.Message); } catch { } }
            finally { try { DragFinish(wParam); } catch { } }
            return IntPtr.Zero;
        }
        // 最大化时把窗口限制在"工作区"里，别盖住任务栏
        [StructLayout(LayoutKind.Sequential)] struct MMPOINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] struct MMRECT { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] struct MINMAXINFO
        { public MMPOINT ptReserved, ptMaxSize, ptMaxPosition, ptMinTrackSize, ptMaxTrackSize; }
        [StructLayout(LayoutKind.Sequential)] struct MONITORINFO
        { public int cbSize; public MMRECT rcMonitor; public MMRECT rcWork; public uint dwFlags; }
        [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr hwnd, int flags);
        [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO mi);

        static IntPtr FitToWorkArea(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            const int WM_GETMINMAXINFO = 0x0024;
            if (msg != WM_GETMINMAXINFO) return IntPtr.Zero;
            IntPtr mon = MonitorFromWindow(hwnd, 2 /*MONITOR_DEFAULTTONEAREST*/);
            if (mon == IntPtr.Zero) return IntPtr.Zero;
            MONITORINFO mi = new MONITORINFO();
            mi.cbSize = Marshal.SizeOf(typeof(MONITORINFO));
            if (!GetMonitorInfo(mon, ref mi)) return IntPtr.Zero;
            MINMAXINFO mmi = (MINMAXINFO)Marshal.PtrToStructure(lParam, typeof(MINMAXINFO));
            mmi.ptMaxPosition.X = mi.rcWork.Left - mi.rcMonitor.Left;
            mmi.ptMaxPosition.Y = mi.rcWork.Top - mi.rcMonitor.Top;
            mmi.ptMaxSize.X = mi.rcWork.Right - mi.rcWork.Left;
            mmi.ptMaxSize.Y = mi.rcWork.Bottom - mi.rcWork.Top;
            Marshal.StructureToPtr(mmi, lParam, true);
            handled = true;
            return IntPtr.Zero;
        }
        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
        double expandedHeight = 241;
        string lastActivity = "";
        string textInput = "";
        string textOutput = "";

        internal Window Window { get; private set; }

        internal RenameDesktop()
        {
            using (var stream = typeof(RenameDesktop).Assembly.GetManifestResourceStream("RenameDesktop.xaml"))
                Window = (Window)XamlReader.Load(stream);
            Window.Title = AppInfo.Title + " " + AppInfo.Version;
            Control<TextBlock>("AppTitle").Inlines.Add(new System.Windows.Documents.Run("  " + AppInfo.Version)
                { FontSize = 13, BaselineAlignment = BaselineAlignment.Bottom });
            using (var stream = typeof(RenameDesktop).Assembly.GetManifestResourceStream("app.ico"))
            {
                var icons = new IconBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                Window.Icon = icons.Frames.OrderByDescending(frame => frame.PixelWidth).First();
                Control<Image>("OriginalLogo").Source = icons.Frames
                    .OrderBy(frame => Math.Abs(frame.PixelWidth - 32)).First();

            }

            entries = Control<DataGrid>("Entries");
            {
                var searchBox = Control<TextBox>("SearchBox");
                if (searchBox != null)
                {
                    AttachWin11TextMenu(searchBox);
                    searchBox.KeyDown += delegate(object s, KeyEventArgs e)
                    {
                        if (e.Key == Key.Enter) { e.Handled = true; JumpToSearch(searchBox.Text); }
                    };
                    searchBox.TextChanged += delegate { if (!string.IsNullOrWhiteSpace(searchBox.Text)) JumpToSearch(searchBox.Text); };
                }
            }
            RoundContent(entries, 7);
            RoundContent(Control<Border>("LogContent"), 6);
            RoundContent(Control<Border>("ActivityCard"), 10);
            Window.SizeChanged += delegate { LimitActivityHeight(); };
            Window.ContentRendered += delegate { LimitActivityHeight(); };
            path = Control<TextBox>("Folder");
            AttachWin11TextMenu(path);
            activity = Control<ListView>("Activity");
            activity.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(KeepActivityViewportBottomOnResize));

            summary = Control<TextBlock>("Summary");
            engine = new RenameForm();
            var backendHandle = engine.Handle;
            path.Text = engine.DesktopPath;
            templateField = Control<TextBox>("NamingTemplate");
            AttachWin11TextMenu(templateField);
            subfolders = Control<CheckBox>("IncludeSubfolders");
            SynchronizeOptions();
            bool useAcrylic = SupportsAcrylic();
            if (useAcrylic)
            {
                Window.AllowsTransparency = false;
                Window.Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(241, 240, 249));
                var chrome = WindowChrome.GetWindowChrome(Window);
                chrome.CaptionHeight = 42;
                chrome.ResizeBorderThickness = new Thickness(7);
                chrome.GlassFrameThickness = new Thickness(-1);
            }
            Window.SourceInitialized += delegate
            {
                var source = (HwndSource)PresentationSource.FromVisual(Window);
                engine.DesktopOwner = new DesktopOwnerHandle(source.Handle);
                if (useAcrylic) EnableAcrylic(source);
                source.AddHook(FitToWorkArea);   // 最大化不盖任务栏
                source.AddHook(CaptionMenuHook);   // 标题栏右键：自绘菜单
                try
                {
                    DragAcceptFiles(source.Handle, true);
                    source.AddHook(DropFilesHook);
                    ShowMessage("已启用拖放：把文件夹拖进窗口即可扫描");
                }
                catch (Exception ex) { try { ShowMessage("拖放不可用（" + ex.Message + "）"); } catch { } }
            };
            engine.DesktopMessage = ShowMessage;
            engine.DesktopConfirm = ConfirmOnUi;
            engine.DesktopPrompt = PromptOnUi;
            // 影片类型：自动 / 电影 / 电视剧（切了之后重新扫一遍，避免沿用旧的判定）
            {
                ComboBox modeBox = Control<ComboBox>("ModeBox");
                if (modeBox != null)
                {
                    bool modeInit = true;
                    modeBox.SelectedIndex = 0;
                    modeBox.SelectionChanged += delegate
                    {
                        if (modeInit) return;
                        engine.DesktopMode = modeBox.SelectedIndex == 1 ? 2 : (modeBox.SelectedIndex == 2 ? 1 : 0);
                        engine.DesktopAction("Scan", null);
                    };
                    modeInit = false;
                }
            }
            engine.DesktopScanChanged = UpdateScanControls;
            UpdateScanControls();
            Click("ToggleScanPause", engine.ToggleDesktopScanPause);
            Click("CancelScan", delegate { engine.CancelDesktopScan(true); });
            ShowMessage(engine.DesktopStatus);

            foreach (string name in new[] { "Browse", "OpenFolder", "Scan", "Rename", "Match", "Manual", "ApplyTitle",
                "CheckAll", "CheckTodo", "Uncheck", "Undo", "History" })
            {
                string action = name;
                Click(action, delegate { Run(action); });
            }
            templateField.LostKeyboardFocus += delegate { engine.DesktopTemplate = templateField.Text; };
            templateField.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key == Key.Enter) { engine.DesktopTemplate = templateField.Text; e.Handled = true; }
            };
            Click("ResetTemplate", delegate
            {
                engine.DesktopTemplate = "{title}.{se}{tags}.{group}";
                SynchronizeOptions();
            });
            RoutedEventHandler changeSubfolders = delegate
            {
                if (updatingControls) return;
                engine.DesktopPath = path.Text;
                engine.DesktopSubfolders = subfolders.IsChecked == true;
            };
            subfolders.Checked += changeSubfolders;
            subfolders.Unchecked += changeSubfolders;
            path.KeyDown += delegate(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) { Run("Scan"); e.Handled = true; } };
            // 不用 WPF 的 OLE 拖放：这个窗口是 AllowsTransparency + WindowChrome 的分层窗口，
            // 注册 OLE 拖放会抛 "DragDrop 注册失败"（.NET 还会弹错误框）。改用 Win32 的 WM_DROPFILES。
            UpdateSortArrows();
            entries.Sorting += delegate(object sender, DataGridSortingEventArgs e)
            {
                e.Handled = true;
                engine.DesktopSort(entries.Columns.IndexOf(e.Column));
                UpdateSortArrows();
            };
            entries.MouseDoubleClick += delegate(object sender, MouseButtonEventArgs e)
            {
                var element = e.OriginalSource as DependencyObject;
                while (element is System.Windows.Media.Visual && !(element is DataGridCell))
                    element = System.Windows.Media.VisualTreeHelper.GetParent(element);
                var cell = element as DataGridCell;
                if (cell != null && cell.Column.DisplayIndex > 0) Run("Manual");
            };
            Click("Options", delegate
            {
                engine.DesktopPath = path.Text;
                engine.DesktopTemplate = templateField.Text;
                engine.DesktopOptions(Window);
                SynchronizeOptions();
                QueueRefresh();
            });
            Click("TextMode", ShowTextMode);
            Click("ClearActivity", delegate { activity.Items.Clear(); lastActivity = ""; });
            Click("ToggleActivity", ToggleActivity);
            Click("Minimize", delegate { SystemCommands.MinimizeWindow(Window); });
            Click("Maximize", delegate
            {
                if (Window.WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(Window);
                else SystemCommands.MaximizeWindow(Window);
            });
            Click("Exit", delegate { Window.Close(); });
            Window.StateChanged += delegate
            {
                bool maximized = Window.WindowState == WindowState.Maximized;
                var shell = Control<Border>("Shell");
                shell.Margin = new Thickness(maximized ? SystemParameters.WindowResizeBorderThickness.Left : (acrylicActive ? 0 : 18));
                shell.CornerRadius = new CornerRadius(maximized || acrylicActive ? 0 : 16);
                Control<System.Windows.Shapes.Path>("MaxGlyph").Data = System.Windows.Media.Geometry.Parse(
                    maximized ? "M0,3 H7 V10 H0 Z M3,3 V0 H10 V7 H7" : "M0,0 H9 V9 H0 Z");
            };
            Window.Closed += delegate
            {
                closing = true;
                engine.DesktopMessage = null;
                engine.DesktopScanChanged = null;
                engine.CancelDesktopScan(false);
                engine.DesktopPath = path.Text;
                engine.DesktopTemplate = templateField.Text;
                engine.DesktopSave(Window.RestoreBounds);
                engine.Dispose();
            };
        }

        static bool SupportsAcrylic()
        {
            if (SystemParameters.HighContrast) return false;
            try
            {
                var build = Microsoft.Win32.Registry.GetValue(
                    @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion", "CurrentBuildNumber", null);
                int number;
                return int.TryParse(Convert.ToString(build, CultureInfo.InvariantCulture), out number) && number >= 22621;
            }
            catch (System.Security.SecurityException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        const int WM_NCRBUTTONUP = 0x00A5;
        const int SC_SIZE = 0xF000;
        const int SC_MOVE = 0xF010;

        IntPtr CaptionMenuHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            // 只在标题栏上右键时接管（HTCAPTION = 2）
            if (msg == WM_NCRBUTTONUP && ((int)wParam & 0xFFFF) == 2)
            {
                try { ShowCaptionMenu(hwnd); } catch (Exception) { }
                handled = true;
                return IntPtr.Zero;
            }
            return IntPtr.Zero;
        }

        void ShowCaptionMenu(IntPtr hwnd)
        {
            var popup = new Popup();
            popup.AllowsTransparency = true;
            popup.StaysOpen = false;
            popup.PopupAnimation = PopupAnimation.None;
            popup.PlacementTarget = Window;
            popup.Placement = PlacementMode.Relative;

            var card = new Border();
            card.Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(251, 251, 253));
            card.CornerRadius = new CornerRadius(8);
            card.BorderBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(228, 228, 232));
            card.BorderThickness = new Thickness(1);
            card.Padding = new Thickness(4);
            card.MinWidth = 168;
            card.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 22, ShadowDepth = 3, Opacity = 0.18, Color = System.Windows.Media.Color.FromRgb(60, 60, 70) };
            var stack = new StackPanel();
            card.Child = stack;
            popup.Child = card;

            Action<string, string, Action> addRow = delegate (string glyph, string text, Action act)
            {
                var rowBox = new Border();
                rowBox.CornerRadius = new CornerRadius(5);
                rowBox.Padding = new Thickness(8, 6, 10, 6);
                rowBox.Background = System.Windows.Media.Brushes.Transparent;
                rowBox.Cursor = Cursors.Hand;
                var line = new StackPanel();
                line.Orientation = Orientation.Horizontal;
                var icon = new TextBlock();
                icon.Text = glyph;
                icon.FontFamily = new System.Windows.Media.FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
                icon.FontSize = 15;
                icon.Width = 22;
                icon.VerticalAlignment = VerticalAlignment.Center;
                var label = new TextBlock();
                label.Text = text;
                label.FontSize = 12.5;
                label.VerticalAlignment = VerticalAlignment.Center;
                line.Children.Add(icon);
                line.Children.Add(label);
                rowBox.Child = line;
                rowBox.MouseEnter += delegate { rowBox.Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(240, 240, 243)); };
                rowBox.MouseLeave += delegate { rowBox.Background = System.Windows.Media.Brushes.Transparent; };
                rowBox.MouseLeftButtonUp += delegate { popup.IsOpen = false; act(); };
                stack.Children.Add(rowBox);
            };
            Action addSep = delegate
            {
                var sep = new Border();
                sep.Height = 1;
                sep.Margin = new Thickness(8, 4, 8, 4);
                sep.Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(232, 232, 236));
                stack.Children.Add(sep);
            };

            addRow("\uE7A7", "还原", delegate { Window.WindowState = WindowState.Normal; });
            addRow("\uE7C2", "移动", delegate { SendMessage(hwnd, 0x0112, (IntPtr)SC_MOVE, IntPtr.Zero); });
            addRow("\uE740", "大小", delegate { SendMessage(hwnd, 0x0112, (IntPtr)SC_SIZE, IntPtr.Zero); });
            addSep();
            addRow("\uE921", "最小化", delegate { Window.WindowState = WindowState.Minimized; });
            addRow("\uE922", "最大化", delegate { Window.WindowState = WindowState.Maximized; });
            addSep();
            addRow("\uE8BB", "关闭", delegate { Window.Close(); });

            System.Drawing.Point screen = System.Windows.Forms.Cursor.Position;
            Point local = Window.PointFromScreen(new Point(screen.X, screen.Y));
            popup.HorizontalOffset = Math.Max(0, local.X - 8);
            popup.VerticalOffset = Math.Max(0, local.Y - 8);
            popup.IsOpen = true;
        }
        void EnableAcrylic(HwndSource source)
        {
            int backdrop = TransientWindowBackdrop;
            if (DwmSetWindowAttribute(source.Handle, SystemBackdropType, ref backdrop, sizeof(int)) != 0)
            {
                WindowChrome.GetWindowChrome(Window).GlassFrameThickness = new Thickness(0);
                return;
            }

            int corners = RoundWindowCorners;
            DwmSetWindowAttribute(source.Handle, WindowCornerPreference, ref corners, sizeof(int));
            acrylicActive = true;
            source.CompositionTarget.BackgroundColor = System.Windows.Media.Colors.Transparent;
            Window.Background = System.Windows.Media.Brushes.Transparent;
            var shell = Control<Border>("Shell");
            shell.Margin = new Thickness(0);
            shell.CornerRadius = new CornerRadius(0);
            shell.BorderThickness = new Thickness(0);
            shell.Effect = null;
            shell.Background = GlassBrush(46, 238, 240, 248);
            var cardGlass = GlassBrush(82, 255, 255, 255);
            foreach (string name in new[] { "DirectoryCard", "PreviewCard", "ActivityCard", "StatusCard" })
                Control<Border>(name).Background = cardGlass;
            var fieldGlass = GlassBrush(92, 255, 255, 255);
            path.Background = fieldGlass;
            templateField.Background = fieldGlass;
            Window.Resources["InnerSurface"] = GlassBrush(83, 255, 255, 255);
            Window.Resources["GlassButtonFill"] = GlassBrush(68, 248, 251, 255);
            Window.Resources["GlassPrimaryFill"] = GlassBrush(128, 157, 200, 245);
            Window.Resources["GlassCheckFill"] = GlassBrush(104, 255, 255, 255);
            Window.Resources["GlassCheckedFill"] = GlassBrush(160, 174, 216, 253);
            Window.Resources["GlassSwitchFill"] = GlassBrush(139, 162, 176, 198);
            Window.Resources["GlassTableHeader"] = GlassBrush(32, 232, 241, 255);
            entries.RowBackground = System.Windows.Media.Brushes.Transparent;
            entries.AlternatingRowBackground = GlassBrush(28, 229, 239, 255);
        }

        static void RoundContent(FrameworkElement element, double radius)
        {
            element.SizeChanged += delegate
            {
                element.Clip = new System.Windows.Media.RectangleGeometry(
                    new Rect(0, 0, element.ActualWidth, element.ActualHeight), radius, radius);
            };
        }

        static System.Windows.Media.Brush GlassBrush(byte opacity, byte red, byte green, byte blue)
        {
            var brush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(opacity, red, green, blue));
            brush.Freeze();
            return brush;
        }

        T Control<T>(string name) where T : class { return (T)Window.FindName(name); }
        void Click(string name, Action action) { Control<Button>(name).Click += delegate { action(); }; }

        void UpdateSortArrows()
        {
            foreach (var column in entries.Columns)
            {
                var title = column.Header as string;
                if (string.IsNullOrEmpty(title)) continue;
                title = title.TrimEnd(' ', '↑', '↓');
                bool active = entries.Columns.IndexOf(column) == engine.sortColumn;
                column.Header = active ? title + (engine.sortAsc ? "  ↑" : "  ↓") : title;
                column.SortDirection = active
                    ? (System.ComponentModel.ListSortDirection?)(engine.sortAsc
                        ? System.ComponentModel.ListSortDirection.Ascending : System.ComponentModel.ListSortDirection.Descending)
                    : null;
            }
        }

        void SynchronizeOptions()
        {
            updatingControls = true;
            try
            {
                templateField.Text = engine.DesktopTemplate;
                subfolders.IsChecked = engine.DesktopSubfolders;
            }
            finally { updatingControls = false; }
        }

        void UpdateScanControls()
        {
            bool analyzing = engine.DesktopIsAnalyzing;
            bool scanning = engine.DesktopIsScanning || analyzing;   // 扫描或 TMDB 分析期间都显示暂停/取消
            bool paused = engine.DesktopIsScanning ? engine.DesktopScanPaused : engine.DesktopAnalyzePaused;
            Control<Button>("Scan").Visibility = scanning ? Visibility.Collapsed : Visibility.Visible;
            Control<Grid>("ScanControls").Visibility = scanning ? Visibility.Visible : Visibility.Collapsed;
            Control<TextBlock>("ScanPauseCaption").Text = paused ? "继续" : "暂停";
            System.Windows.Automation.AutomationProperties.SetName(Control<Button>("ToggleScanPause"), paused ? "继续" : "暂停");
            Control<System.Windows.Shapes.Path>("ScanPauseGlyph").Data = System.Windows.Media.Geometry.Parse(
                paused ? "M3,2 L10,7 L3,12 Z" : "M3,2 V12 M8,2 V12");
        }

        /// <summary>搜索框：按原文件名 / 新文件名找第一行匹配，选中并滚到可见。</summary>
        void JumpToSearch(string query)
        {
            if (entries == null || string.IsNullOrWhiteSpace(query)) return;
            string q = query.Trim();
            PreviewEntry hit = null;
            foreach (object obj in entries.Items)
            {
                PreviewEntry item = obj as PreviewEntry;
                if (item == null) continue;
                if ((item.Original ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0
                    || (item.Proposed ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)
                { hit = item; break; }
            }
            if (hit == null) { ShowMessage("没找到包含「" + q + "」的片名"); return; }
            entries.SelectedItems.Clear();
            entries.SelectedItem = hit;
            entries.ScrollIntoView(hit);
            entries.UpdateLayout();
            entries.Focus();
        }
        void Run(string action)
        {
            if (action == "Scan" || action == "OpenFolder" || action == "Browse") engine.DesktopPath = path.Text;
            engine.DesktopTemplate = templateField.Text;
            var selection = entries.SelectedItem as PreviewEntry;
            engine.DesktopAction(action, selection == null ? null : selection.Row);
            if (action == "Browse") path.Text = engine.DesktopPath;
            QueueRefresh();
        }

        void ShowMessage(string message)
        {
            if (closing) return;
            summary.Text = message;
            if (!string.IsNullOrWhiteSpace(message) && message != lastActivity && !message.StartsWith("共 ", StringComparison.Ordinal))
            {
                bool warning = message.IndexOf("失败", StringComparison.Ordinal) >= 0
                    && message.IndexOf("失败 0", StringComparison.Ordinal) < 0;
                var entry = new ActivityEntry { Time = DateTime.Now.ToString("HH:mm:ss"), Message = message,
                    Level = warning ? "注意" : "信息",
                    LevelBrush = warning ? System.Windows.Media.Brushes.MistyRose
                        : new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(227, 238, 254)) };
                var scroll = ActivityScrollViewer(activity);
                bool follow = activity.IsVisible && (scroll == null || scroll.ScrollableHeight - scroll.VerticalOffset <= 1);
                activity.Items.Add(entry);
                lastActivity = message;
                if (activity.Items.Count > 500) activity.Items.RemoveAt(0);
                if (follow) activity.ScrollIntoView(entry);
            }
            QueueRefresh();
        }

        int lastEntriesVersion = -1;
        void QueueRefresh()
        {
            if (refreshQueued || closing) return;
            refreshQueued = true;
            Window.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate
            {
                refreshQueued = false;
                if (closing) return;
                // 只有引擎里的行数据变了才重建列表；纯日志/状态栏信息不再触发
                int ver = engine.DataVersion;
                if (ver == lastEntriesVersion) return;
                lastEntriesVersion = ver;
                var selected = new HashSet<Row>(entries.SelectedItems.Cast<PreviewEntry>().Select(item => item.Row));
                var next = engine.DesktopEntries();
                var previous = entries.ItemsSource as PreviewEntry[];
                if (previous != null && previous.Length == next.Length &&
                    previous.Zip(next, (a, b) => a.Row == b.Row && a.Proposed == b.Proposed && a.Status == b.Status && a.Detail == b.Detail).All(same => same))
                {
                    foreach (var item in previous) item.RefreshCheck();
                    return;
                }
                foreach (var item in next) item.OnCheck = engine.DesktopCheck;
                entries.ItemsSource = next;
                foreach (var item in next.Where(item => selected.Contains(item.Row))) entries.SelectedItems.Add(item);
            }));
        }

        void KeepActivityViewportBottomOnResize(object sender, ScrollChangedEventArgs e)
        {
            var viewer = e.OriginalSource as ScrollViewer;
            if (viewer == null || !activity.IsVisible || Math.Abs(e.ViewportHeightChange) < 0.01) return;
            double previousViewport = e.ViewportHeight - e.ViewportHeightChange;
            if (previousViewport <= 0 || e.ViewportHeight <= 0) return;
            double previousOffset = e.VerticalOffset - e.VerticalChange;
            double desiredOffset = Math.Max(0, Math.Min(viewer.ScrollableHeight,
                previousOffset + previousViewport - e.ViewportHeight));
            if (Math.Abs(desiredOffset - viewer.VerticalOffset) > 0.5)
                viewer.ScrollToVerticalOffset(desiredOffset);
        }

        static ScrollViewer ActivityScrollViewer(DependencyObject element)
        {
            var viewer = element as ScrollViewer;
            if (viewer != null) return viewer;
            int count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(element);
            for (int index = 0; index < count; index++)
            {
                viewer = ActivityScrollViewer(System.Windows.Media.VisualTreeHelper.GetChild(element, index));
                if (viewer != null) return viewer;
            }
            return null;
        }

        void LimitActivityHeight()
        {
            var workArea = Control<Grid>("WorkArea");
            var log = Control<RowDefinition>("ActivityHeight");
            double reserved = Control<RowDefinition>("PreviewHeight").MinHeight
                + workArea.RowDefinitions[0].Height.Value + workArea.RowDefinitions[1].Height.Value
                + workArea.RowDefinitions[3].Height.Value;
            var shell = Control<Border>("Shell");
            var outer = (Grid)workArea.Parent;
            double available = Window.ActualHeight - shell.Margin.Top - shell.Margin.Bottom
                - shell.BorderThickness.Top - shell.BorderThickness.Bottom
                - outer.RowDefinitions[0].Height.Value - outer.RowDefinitions[2].Height.Value;
            log.MaxHeight = Math.Max(log.MinHeight, available - reserved);
            if (log.Height.Value > log.MaxHeight) log.Height = new GridLength(log.MaxHeight);
        }

        void ToggleActivity()
        {
            var row = Control<RowDefinition>("ActivityHeight");
            bool collapse = activity.Visibility == Visibility.Visible;
            if (collapse)
            {
                expandedHeight = row.ActualHeight;
                row.MinHeight = 43;      // 收起时只留标题栏
            }
            else
            {
                row.MinHeight = 102;     // 展开时最少留一条日志
            }
            activity.Visibility = collapse ? Visibility.Collapsed : Visibility.Visible;
            Control<Border>("LogContent").Visibility = activity.Visibility;
            Control<System.Windows.Shapes.Path>("LogChevron").RenderTransform = new System.Windows.Media.RotateTransform(collapse ? -90 : 0);
            row.Height = new GridLength(collapse ? row.MinHeight : Math.Min(row.MaxHeight, Math.Max(85, expandedHeight)));
            Control<Button>("ToggleActivity").Content = collapse ? "展开" : "收起";

        }

        void ShowTextMode()
        {
            var dialog = Dialog(Window, "文本批量转换", 840, 490);
            var layout = new DockPanel { Margin = new Thickness(15) };
            SetDialogContent(dialog, layout);
            var buttons = new WrapPanel { Margin = new Thickness(0, 0, 0, 9) };
            DockPanel.SetDock(buttons, Dock.Top);
            layout.Children.Add(buttons);
            var editors = new Grid();
            editors.ColumnDefinitions.Add(new ColumnDefinition());
            editors.ColumnDefinitions.Add(new ColumnDefinition());
            layout.Children.Add(editors);
            var input = new TextBox { Text = textInput, AcceptsReturn = true, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 0, 5, 0) };
            var output = new TextBox { Text = textOutput, AcceptsReturn = true, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(5, 0, 0, 0) };
            AttachWin11TextMenu(input);
            AttachWin11TextMenu(output);
            editors.Children.Add(input);
            editors.Children.Add(output);
            System.Windows.Controls.Grid.SetColumn(output, 1);
            AddButton(buttons, "转换", delegate { engine.DesktopTemplate = templateField.Text; output.Text = engine.DesktopConvert(input.Text); });
            AddButton(buttons, "复制结果", delegate { if (output.Text.Length > 0) Clipboard.SetText(output.Text); });
            AddButton(buttons, "清空", delegate { input.Clear(); output.Clear(); });
            ShowDialogWithBackdrop(dialog);
            textInput = input.Text;
            textOutput = output.Text;
        }

        internal static Window Dialog(Window owner, string title, double width, double height)
        {
            var dialog = new Window { Title = title, Owner = owner, Width = width, Height = height,
                MinWidth = 430, MinHeight = 310, Icon = owner.Icon,
                Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(248, 249, 254)),
                FontFamily = owner.FontFamily, FontSize = owner.FontSize, WindowStartupLocation = WindowStartupLocation.CenterOwner };
            foreach (var key in new[] { typeof(Button), typeof(TextBox), typeof(System.Windows.Controls.Primitives.ScrollBar) }) dialog.Resources.Add(key, owner.FindResource(key));
            return dialog;
        }

        internal static void CloseSettings(Window dialog)
        {
            var close = dialog.Tag as Action;
            if (close != null) close();
            else dialog.Close();
        }

        internal static void ShowSettingsOverlay(Window dialog)
        {
            var owner = dialog.Owner;
            var shell = (Border)owner.FindName("Shell");
            var original = (UIElement)shell.Child;
            var settings = (FrameworkElement)dialog.Content;
            dialog.Content = null;
            foreach (var key in new[] { typeof(Button), typeof(TextBox) })
                settings.Resources[key] = dialog.Resources[key];

            var modal = new Grid();
            var backdrop = new Border { Background = GlassBrush(22, 31, 43, 66) };
            var card = new Border { Width = Math.Min(dialog.Width, shell.ActualWidth - 26),
                Height = Math.Min(dialog.Height, shell.ActualHeight - 26), Background = GlassBrush(194, 244, 247, 253),
                CornerRadius = new CornerRadius(13), Child = settings,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            KeyboardNavigation.SetTabNavigation(card, KeyboardNavigationMode.Cycle);
            modal.Children.Add(backdrop);
            modal.Children.Add(card);

            var host = new Grid();
            var frame = new DispatcherFrame();
            var focus = Keyboard.FocusedElement;
            var oldEffect = original.Effect;
            bool oldHitTest = original.IsHitTestVisible;
            bool oldAllowDrop = false; try { oldAllowDrop = owner.AllowDrop; } catch (Exception) { }
            dialog.Tag = new Action(delegate { frame.Continue = false; });
            modal.PreviewKeyDown += delegate(object sender, KeyEventArgs args)
            {
                if (args.Key == Key.Escape) { frame.Continue = false; args.Handled = true; }
            };
            System.ComponentModel.CancelEventHandler closeOwner = delegate
            {
                frame.Continue = false;
            };
            owner.Closing += closeOwner;
            try
            {
                shell.Child = null;
                host.Children.Add(original);
                host.Children.Add(modal);
                shell.Child = host;
                original.IsHitTestVisible = false;
                try { owner.AllowDrop = false; } catch (Exception) { }
                if (!SystemParameters.HighContrast)
                    original.Effect = new System.Windows.Media.Effects.BlurEffect { Radius = 6 };
                modal.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
                Dispatcher.PushFrame(frame);
            }
            finally
            {
                owner.Closing -= closeOwner;
                original.Effect = oldEffect;
                original.IsHitTestVisible = oldHitTest;
                try { owner.AllowDrop = oldAllowDrop; } catch (Exception) { }
                shell.Child = null;
                host.Children.Remove(original);
                shell.Child = original;
                card.Child = null;
                dialog.Tag = null;
                dialog.Close();
                if (focus != null && owner.IsVisible) Keyboard.Focus(focus);
            }
        }

        internal static void ShowDialogWithBackdrop(Window dialog)
        {
            var surface = (Border)dialog.Owner.FindName("Shell");
            var content = (UIElement)surface.Child;
            var previous = content.Effect;
            if (!SystemParameters.HighContrast)
                content.Effect = new System.Windows.Media.Effects.BlurEffect { Radius = 5 };
            try { dialog.ShowDialog(); }
            finally { content.Effect = previous; }
        }

        internal static void SetDialogContent(Window dialog, UIElement content)
        {
            SetDialogContent(dialog, content, true);
        }

        internal static void SetDialogContent(Window dialog, UIElement content, bool useCard)
        {
            dialog.WindowStyle = WindowStyle.None;
            WindowChrome.SetWindowChrome(dialog, new WindowChrome { CaptionHeight = 43,
                ResizeBorderThickness = new Thickness(7), GlassFrameThickness = new Thickness(0),
                UseAeroCaptionButtons = false });

            var root = new DockPanel();
            var header = new DockPanel { Height = 43, Margin = new Thickness(15, 0, 8, 0) };
            DockPanel.SetDock(header, Dock.Top);
            var close = new Button { Content = "×", Width = 38, Height = 28,
                Style = (Style)dialog.Owner.FindResource("CloseButton") };
            WindowChrome.SetIsHitTestVisibleInChrome(close, true);
            DockPanel.SetDock(close, Dock.Right);
            close.Click += delegate { CloseSettings(dialog); };
            header.Children.Add(close);
            var icon = new Image { Source = dialog.Icon, Width = 19, Margin = new Thickness(0, 0, 8, 0) };
            DockPanel.SetDock(icon, Dock.Left);
            header.Children.Add(icon);
            header.Children.Add(new TextBlock { Text = dialog.Title, FontSize = 15,
                FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
            root.Children.Add(header);
            var panel = new Border();
            if (useCard)
            {
                panel.Style = (Style)dialog.Owner.FindResource("Card");
                panel.Margin = new Thickness(12, 0, 12, 12);
            }
            else
            {
                panel.Background = System.Windows.Media.Brushes.Transparent;
                panel.Margin = new Thickness(0);
            }
            panel.Child = content;
            root.Children.Add(panel);
            var composition = new Grid { ClipToBounds = true };
            composition.Children.Add(root);
            dialog.Content = composition;
            var fieldStyle = new Style(typeof(TextBox), (Style)dialog.Owner.FindResource(typeof(TextBox)));
            fieldStyle.Setters.Add(new Setter(System.Windows.Controls.Control.BackgroundProperty, GlassBrush(80, 255, 255, 255)));
            dialog.Resources[typeof(TextBox)] = fieldStyle;

            if (dialog.Title == "命名规则和 TMDB")
            {
                panel.Background = GlassBrush(102, 255, 255, 255);
                RoundContent(panel, 10);
                return;
            }
            if (!SupportsAcrylic()) return;
            WindowChrome.GetWindowChrome(dialog).GlassFrameThickness = new Thickness(-1);
            dialog.SourceInitialized += delegate
            {
                var source = (HwndSource)PresentationSource.FromVisual(dialog);
                int backdrop = TransientWindowBackdrop;
                if (DwmSetWindowAttribute(source.Handle, SystemBackdropType, ref backdrop, sizeof(int)) != 0)
                {
                    WindowChrome.GetWindowChrome(dialog).GlassFrameThickness = new Thickness(0);
                    return;
                }
                int corners = RoundWindowCorners;
                DwmSetWindowAttribute(source.Handle, WindowCornerPreference, ref corners, sizeof(int));
                source.CompositionTarget.BackgroundColor = System.Windows.Media.Colors.Transparent;
                dialog.Background = System.Windows.Media.Brushes.Transparent;
                root.Background = GlassBrush(22, 238, 240, 248);
                panel.Background = GlassBrush(38, 255, 255, 255);
                AddOwnerBackdrop(dialog, composition);
            };
        }

        static void AddOwnerBackdrop(Window dialog, Grid composition)
        {
            var owner = dialog.Owner;
            var surface = (Border)owner.FindName("Shell");
            if (surface.ActualWidth < 1 || surface.ActualHeight < 1) return;

            var pixels = new RenderTargetBitmap((int)Math.Ceiling(surface.ActualWidth),
                (int)Math.Ceiling(surface.ActualHeight), 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
            pixels.Render(surface);
            pixels.Freeze();

            var image = new Image { Source = pixels, Stretch = System.Windows.Media.Stretch.Fill,
                Width = surface.ActualWidth, Height = surface.ActualHeight, Opacity = 0.67,
                IsHitTestVisible = false, HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                Effect = new System.Windows.Media.Effects.BlurEffect { Radius = 14 } };
            var backdrop = new Canvas { IsHitTestVisible = false };
            backdrop.Children.Add(image);
            composition.Children.Insert(0, backdrop);

            EventHandler align = delegate
            {
                Point local = composition.PointFromScreen(surface.PointToScreen(new Point(0, 0)));
                Canvas.SetLeft(image, local.X);
                Canvas.SetTop(image, local.Y);
            };
            dialog.LocationChanged += align;
            dialog.ContentRendered += align;
        }

        internal static TextBox Field(Panel parent, string label, string value)
        {
            var container = new StackPanel { Margin = new Thickness(0, 0, 15, 5) };
            parent.Children.Add(container);
            container.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 0, 0, 4) });
            var box = new TextBox { Text = value, MinHeight = 31, VerticalContentAlignment = VerticalAlignment.Center };
            AttachWin11TextMenu(box);
            container.Children.Add(box);
            return box;
        }

        /// <summary>确认框：用和设置浮层完全一样的方式（深色遮罩 + 主界面模糊 + 半透明卡片）。</summary>
        internal static bool Confirm(Window owner, string title, string message, string yesText, string noText, bool defaultYes)
        {
            var shell = (Border)owner.FindName("Shell");
            var original = (UIElement)shell.Child;

            var card = new Border
            {
                Width = 430,
                Background = GlassBrush(194, 244, 247, 253),
                CornerRadius = new CornerRadius(13),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            var body = new DockPanel { Margin = new Thickness(20, 16, 20, 16) };

            var head = new TextBlock { Text = title, FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 10) };
            DockPanel.SetDock(head, Dock.Top);
            body.Children.Add(head);

            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
            DockPanel.SetDock(row, Dock.Bottom);
            body.Children.Add(row);

            body.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, FontSize = 12.5, LineHeight = 19 });

            // 右上角 ×（叠在卡片上，不改动原有布局与间距）
            var closeBtn = new Button
            {
                Content = "×",
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 7, 7, 0),
                Style = (Style)owner.FindResource("OverlayClose")
            };
            var cardHost = new Grid();
            cardHost.Children.Add(body);
            cardHost.Children.Add(closeBtn);
            card.Child = cardHost;

            var modal = new Grid();
            modal.Children.Add(new Border { Background = GlassBrush(29, 31, 43, 66) });
            modal.Children.Add(card);

            var host = new Grid();
            var frame = new DispatcherFrame();
            bool result = false;
            var yes = new Button { Content = yesText, MinWidth = 84, Height = 30, Margin = new Thickness(0, 0, 8, 0),
                Background = (System.Windows.Media.Brush)owner.FindResource("GlassPrimaryFill"), IsDefault = defaultYes };
            var no = new Button { Content = noText, MinWidth = 84, Height = 30, IsCancel = !defaultYes };
            closeBtn.Click += delegate { result = false; frame.Continue = false; };
            yes.Click += delegate { result = true; frame.Continue = false; };
            no.Click += delegate { result = false; frame.Continue = false; };
            row.Children.Add(yes);
            row.Children.Add(no);

            modal.PreviewKeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Escape) { result = false; frame.Continue = false; e.Handled = true; }
            };

            var oldEffect = original.Effect;
            System.ComponentModel.CancelEventHandler closeOwner = delegate { frame.Continue = false; };
            owner.Closing += closeOwner;
            try
            {
                shell.Child = null;
                host.Children.Add(original);
                host.Children.Add(modal);
                shell.Child = host;
                if (!SystemParameters.HighContrast)
                    original.Effect = new System.Windows.Media.Effects.BlurEffect { Radius = 6 };
                Keyboard.Focus(defaultYes ? (IInputElement)yes : no);
                Dispatcher.PushFrame(frame);
            }
            finally
            {
                owner.Closing -= closeOwner;
                original.Effect = oldEffect;
                shell.Child = null;
                host.Children.Remove(original);
                shell.Child = original;
            }
            return result;
        }
        /// <summary>可以从任意线程调用的确认框。</summary>
        internal bool ConfirmOnUi(string title, string message, string yesText, string noText, bool defaultYes)
        {
            if (Window.Dispatcher.CheckAccess()) return Confirm(Window, title, message, yesText, noText, defaultYes);
            return (bool)Window.Dispatcher.Invoke(new Func<bool>(delegate
            {
                return Confirm(Window, title, message, yesText, noText, defaultYes);
            }));
        }
        /// <summary>跟「命名规则和 TMDB」同款的输入框（独立小窗 + 背景模糊），不用系统对话框。</summary>
        internal string PromptOnUi(string caption, string label, string defaultValue)
        {
            if (!Window.Dispatcher.CheckAccess())
            {
                return (string)Window.Dispatcher.Invoke(new Func<string>(delegate
                {
                    return PromptOnUi(caption, label, defaultValue);
                }));
            }

            Window dlg = Dialog(Window, caption, 660, 200);
            // 把主窗口的玻璃画刷（亚克力模式下调过 alpha 的）带进这个对话框，按钮才有通透感
            foreach (string brushKey in new string[] { "GlassButtonFill", "GlassPrimaryFill", "GlassCheckFill",
                "GlassCheckedFill", "GlassSwitchFill", "InnerSurface", "GlassTableHeader" })
            {
                try
                {
                    object b = Window.Resources[brushKey] ?? Application.Current.Resources[brushKey];
                    if (b != null) dlg.Resources[brushKey] = b;
                }
                catch (Exception) { }
            }
            // 按钮用真正的半透明玻璃画刷（不依赖主窗口是不是亚克力模式）
            dlg.Resources["GlassButtonFill"] = GlassBrush(120, 255, 255, 255);
            dlg.Resources["GlassPrimaryFill"] = GlassBrush(150, 157, 200, 245);
            dlg.Background = System.Windows.Media.Brushes.Transparent;


            var panel = new StackPanel();
            panel.Margin = new Thickness(18, 4, 18, 16);
            SetDialogContent(dlg, panel, false);   // 不要白色卡片框
            if (dlg.Content is Grid)
            {
                ((Grid)dlg.Content).Background = GlassBrush(200, 250, 251, 253);   // 磨砂底，别全透
            }
            dlg.MinWidth = 520;
            dlg.MinHeight = 120;                        // Dialog() 默认 MinHeight=310，会把框撑大
            dlg.Height = double.NaN;
            dlg.SizeToContent = SizeToContent.Height;   // 高度跟着内容走，别比原来大

            if (!string.IsNullOrEmpty(label))
            {
                var lab = new TextBlock();
                lab.Text = label;
                lab.Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(74, 90, 114));
                lab.TextWrapping = TextWrapping.Wrap;
                lab.Margin = new Thickness(0, 0, 0, 10);
                panel.Children.Add(lab);
            }

            var box = new TextBox();
            box.Text = defaultValue ?? "";
            box.Height = 34;
            box.Padding = new Thickness(8, 6, 8, 6);
            box.VerticalContentAlignment = VerticalAlignment.Center;
            panel.Children.Add(box);

            AttachWin11TextMenu(box);

            var row = new StackPanel();
            row.Orientation = Orientation.Horizontal;
            row.HorizontalAlignment = HorizontalAlignment.Right;
            row.Margin = new Thickness(0, 18, 0, 0);
            var ok = new Button();
            ok.Content = "确定"; ok.IsDefault = true; ok.MinWidth = 86; ok.Height = 34;
            ok.Margin = new Thickness(0, 0, 8, 0);
            var cancel = new Button();
            cancel.Content = "取消"; cancel.IsCancel = true; cancel.MinWidth = 86; cancel.Height = 34;
            row.Children.Add(ok);
            row.Children.Add(cancel);
            panel.Children.Add(row);

            ok.Click += delegate { dlg.DialogResult = true; };
            cancel.Click += delegate { dlg.DialogResult = false; };
            dlg.Loaded += delegate { box.Focus(); box.SelectAll(); };

            ShowDialogWithBackdrop(dlg);
            return dlg.DialogResult == true ? box.Text : null;
        }
        /// <summary>密码框右键菜单：同款样式，但只有「粘贴 / 全选」可用（密码框本来就不允许复制/剪切/撤销）。</summary>
        internal static void AttachWin11PasswordMenu(PasswordBox box)
        {
            if (box == null) return;
            box.ContextMenu = new ContextMenu();      // 占位，阻止 WPF 自动生成系统菜单
            box.ContextMenuOpening += delegate(object s, ContextMenuEventArgs e) { e.Handled = true; };

            var popup = new Popup();
            popup.AllowsTransparency = true;
            popup.StaysOpen = false;
            popup.PopupAnimation = PopupAnimation.None;
            popup.Placement = PlacementMode.MousePoint;
            popup.PlacementTarget = box;

            var card = new Border();
            card.Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(251, 251, 253));
            card.CornerRadius = new CornerRadius(8);
            card.BorderBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(228, 228, 232));
            card.BorderThickness = new Thickness(1);
            card.Padding = new Thickness(4);
            card.MinWidth = 131;
            card.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 22, ShadowDepth = 3, Opacity = 0.18, Color = System.Windows.Media.Color.FromRgb(60, 60, 70) };
            var stack = new StackPanel();
            card.Child = stack;
            popup.Child = card;

            Action<string, string, bool, Action> addRow = delegate (string glyph, string text, bool enabled, Action act)
            {
                var rowBox = new Border();
                rowBox.CornerRadius = new CornerRadius(5);
                rowBox.Padding = new Thickness(8, 6, 10, 6);
                rowBox.Background = System.Windows.Media.Brushes.Transparent;
                if (enabled) rowBox.Cursor = Cursors.Hand;
                var line = new StackPanel();
                line.Orientation = Orientation.Horizontal;
                var icon = new TextBlock();
                icon.Text = glyph;
                icon.FontFamily = new System.Windows.Media.FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
                icon.FontSize = 15;
                icon.Width = 22;
                icon.VerticalAlignment = VerticalAlignment.Center;
                icon.Opacity = enabled ? 1 : 0.35;
                var label2 = new TextBlock();
                label2.Text = text;
                label2.FontSize = 12.5;
                label2.VerticalAlignment = VerticalAlignment.Center;
                label2.Opacity = enabled ? 1 : 0.35;
                line.Children.Add(icon);
                line.Children.Add(label2);
                rowBox.Child = line;
                if (enabled)
                {
                    rowBox.MouseEnter += delegate { rowBox.Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(240, 240, 243)); };
                    rowBox.MouseLeave += delegate { rowBox.Background = System.Windows.Media.Brushes.Transparent; };
                    rowBox.MouseLeftButtonUp += delegate { popup.IsOpen = false; act(); };
                }
                stack.Children.Add(rowBox);
            };
            Action addSep = delegate
            {
                var sep = new Border();
                sep.Height = 1;
                sep.Margin = new Thickness(8, 4, 8, 4);
                sep.Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(232, 232, 236));
                stack.Children.Add(sep);
            };

            addRow("\uE8C6", "剪切", false, null);
            addRow("\uE8C8", "复制", false, null);
            addRow("\uE77F", "粘贴", true, delegate { box.Paste(); });
            addSep();
            addRow("\uE8B3", "全选", true, delegate { box.SelectAll(); });
            addRow("\uE7A7", "撤销", false, null);

            box.PreviewMouseRightButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                popup.Placement = PlacementMode.MousePoint;
                popup.IsOpen = false;
                popup.IsOpen = true;
                e.Handled = true;
            };
            box.PreviewKeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Apps || (e.Key == Key.F10 && (Keyboard.Modifiers & ModifierKeys.Shift) != 0))
                {
                    popup.Placement = PlacementMode.Bottom;
                    popup.IsOpen = false;
                    popup.IsOpen = true;
                    e.Handled = true;
                }
            };
        }
        /// <summary>给文本框挂自绘的 Win11 风格右键菜单（剪切/复制/粘贴 · 全选 · 撤销），全软件通用。</summary>
        internal static void AttachWin11TextMenu(System.Windows.Controls.Primitives.TextBoxBase box)
        {
            if (box == null) return;
            box.ContextMenu = new ContextMenu();      // 占位，阻止 WPF 自动生成系统菜单
            box.ContextMenuOpening += delegate(object s, ContextMenuEventArgs e) { e.Handled = true; };

            var popup = new Popup();
            popup.AllowsTransparency = true;
            popup.StaysOpen = false;
            popup.PopupAnimation = PopupAnimation.None;
            popup.Placement = PlacementMode.MousePoint;
            popup.PlacementTarget = box;

            var card = new Border();
            card.Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(251, 251, 253));
            card.CornerRadius = new CornerRadius(8);
            card.BorderBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(228, 228, 232));
            card.BorderThickness = new Thickness(1);
            card.Padding = new Thickness(4);
            card.MinWidth = 131;
            card.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 22, ShadowDepth = 3, Opacity = 0.18, Color = System.Windows.Media.Color.FromRgb(60, 60, 70) };
            var stack = new StackPanel();
            card.Child = stack;
            popup.Child = card;

            Action<string, string, Action> addRow = delegate (string glyph, string text, Action act)
            {
                var rowBox = new Border();
                rowBox.CornerRadius = new CornerRadius(5);
                rowBox.Padding = new Thickness(8, 6, 10, 6);
                rowBox.Background = System.Windows.Media.Brushes.Transparent;
                rowBox.Cursor = Cursors.Hand;
                var line = new StackPanel();
                line.Orientation = Orientation.Horizontal;
                var icon = new TextBlock();
                icon.Text = glyph;
                icon.FontFamily = new System.Windows.Media.FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
                icon.FontSize = 15;
                icon.Width = 22;
                icon.VerticalAlignment = VerticalAlignment.Center;
                var label2 = new TextBlock();
                label2.Text = text;
                label2.FontSize = 12.5;
                label2.VerticalAlignment = VerticalAlignment.Center;
                line.Children.Add(icon);
                line.Children.Add(label2);
                rowBox.Child = line;
                rowBox.MouseEnter += delegate { rowBox.Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(240, 240, 243)); };
                rowBox.MouseLeave += delegate { rowBox.Background = System.Windows.Media.Brushes.Transparent; };
                rowBox.MouseLeftButtonUp += delegate { popup.IsOpen = false; act(); };
                stack.Children.Add(rowBox);
            };
            Action addSep = delegate
            {
                var sep = new Border();
                sep.Height = 1;
                sep.Margin = new Thickness(8, 4, 8, 4);
                sep.Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(232, 232, 236));
                stack.Children.Add(sep);
            };

            addRow("\uE8C6", "剪切", delegate { box.Cut(); });
            addRow("\uE8C8", "复制", delegate { box.Copy(); });
            addRow("\uE77F", "粘贴", delegate { box.Paste(); });
            addSep();
            addRow("\uE8B3", "全选", delegate { box.SelectAll(); });
            addRow("\uE7A7", "撤销", delegate { if (box.CanUndo) box.Undo(); });

            box.PreviewMouseRightButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                popup.Placement = PlacementMode.MousePoint;
                popup.IsOpen = false;
                popup.IsOpen = true;
                e.Handled = true;
            };
            box.PreviewKeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Apps || (e.Key == Key.F10 && (Keyboard.Modifiers & ModifierKeys.Shift) != 0))
                {
                    popup.Placement = PlacementMode.Bottom;
                    popup.IsOpen = false;
                    popup.IsOpen = true;
                    e.Handled = true;
                }
            };
        }
        internal static void AddButton(Panel parent, string title, Action action)
        {
            var button = new Button { Content = title, Margin = new Thickness(0, 0, 8, 4) };
            button.Click += delegate { action(); };
            parent.Children.Add(button);
        }
    }
}
