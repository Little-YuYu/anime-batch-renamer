<div align="center">

<img src="docs/banner.svg" alt="动漫批量重命名 · Anime Batch Renamer" width="100%" />

[![最新正式版](https://img.shields.io/github/v/release/Little-YuYu/anime-batch-renamer?label=%E6%9C%80%E6%96%B0%E6%AD%A3%E5%BC%8F%E7%89%88&color=2563eb)](https://github.com/Little-YuYu/anime-batch-renamer/releases/latest)
[![下载总量](https://img.shields.io/github/downloads/Little-YuYu/anime-batch-renamer/total?label=%E4%B8%8B%E8%BD%BD&color=2ea44f)](https://github.com/Little-YuYu/anime-batch-renamer/releases)
![平台](https://img.shields.io/badge/%E5%B9%B3%E5%8F%B0-Windows%2010%20%2F%2011-0078D6?logo=windows&logoColor=white)
![.NET](https://img.shields.io/badge/.NET%20Framework-4.0-512BD4?logo=dotnet&logoColor=white)

**一个给本地番剧 / 电影整理文件名的 Windows 小工具。**
读取文件名里的片名、季集、字幕组和规格，结合 TMDB 中文名生成干净统一的文件名；全程先预览，确认勾选后再改。

</div>

---

## ✨ 功能亮点

- 🀄 **TMDB 中文名与季集** — 自动识别番剧/电影标题，换算季集，优先使用 TMDB 中文名；中文标题不再被英文原名带歪
- 💾 **分析结果缓存** — 按「完整路径 + 修改时间」缓存每个文件的 TMDB 结果；重新打开同一文件夹只分析新增/变动的文件，不再整批重查
- ⚡ **SMB / 大目录优化** — 扫描、建表、缓存载入、写盘全部后台并行；6435 个文件秒级级进度反馈；超时放宽到 900 秒
- 🖥️ **精致界面** — WinForms 引擎 + WPF 外壳，Win11 风格圆角卡片、半透明浮层、设置面板、运行日志实时可见
- 🔍 **片名搜索定位**（beta）— 输入关键词点回车，直接跳到对应片名
- 🎬 **电影识别**（beta）— 自动判断电影/剧场版，按电影命名规则处理
- ↩️ **可撤销** — 「撤销」「更改历史」随时回看与回滚
- 🧪 **自带自检** — `--selftest` 共 108 项检查，覆盖解析、改名、撤销、界面与性能回归

## 📸 界面预览

### 主界面

<p align="center">
  <a href="docs/screenshots/main.png" title="点击查看原图">
    <img src="docs/screenshots/main.png" width="100%" alt="主界面：分析、预览、再重命名">
  </a>
</p>

> 演示样片：12 个视频文件 → 分析并预览 → TMDB 分析 12/12 → 中文片名与季集自动填入。下方运行日志会记录扫描耗时、缓存来源、实时分析数量与耗时。点击图片可查看原图。

### 命名规则和 TMDB 设置

<p align="center">
  <a href="docs/screenshots/settings.png" title="点击查看原图">
    <img src="docs/screenshots/settings.png" width="100%" alt="命名规则和 TMDB 设置">
  </a>
</p>

> 可配置命名模板、默认季号、集数位数；重排规格 / 省略重复容器 / 用文件夹名补标题 / 包含子文件夹；中文名优先简体 / 使用 TMDB 中文名 / 采用 TMDB 季集 / 载入后自动分析；以及 TMDB API Key 与离线库导入/导出/删除等。点击图片可查看原图。（截图为 9.2.7.10-beta，当时按钮叫「删除离线库」；9.2.3.5 / 9.2.8.1-beta 起合成一个「清空缓存」按钮；9.2.3.7 起「恢复默认模板」按钮移到输入框右侧，9.2.3.8 起「保存」也在 API Key 框右侧）

## 🚀 快速开始

1. **下载**：打开 [Releases](https://github.com/Little-YuYu/anime-batch-renamer/releases)，最新正式版是 [`v9.2.3.8`](https://github.com/Little-YuYu/anime-batch-renamer/releases/latest)（资产名 `AnimeBatchRenamer.9.2.3.8.exe`）；想试用电影识别、搜索定位等新功能可下 [`v9.2.8.4-beta`](https://github.com/Little-YuYu/anime-batch-renamer/releases/tag/v9.2.8.4-beta)
2. **运行**：双击 exe 即可，单文件绿色版；需要 .NET Framework 4.0+（Windows 10/11 自带）
3. **填 Key**：`命名 / TMDB 设置` → `TMDB API Key` → `保存`（首次使用 TMDB 分析才需要）
4. **扫描**：选「源文件夹」→ 需要时打开「包含子文件夹」→「分析并预览」
5. **确认**：检查「新文件名」「状态」「季集和更改详情」；可 `手动编辑`、`统一标题`、`全选` / `选中待改` / `取消全选`
6. **改名**：「重命名勾选项」→ 确认；结果不对可「撤销」

```text
选择文件夹 ──▶ 分析并预览 ──▶ 有缺失？点 TMDB 分析 ──▶ 确认勾选 ──▶ 重命名勾选项
                   │                    │
             文件名解析 + 套用缓存     只查没有缓存的文件
```

> 提示：设置面板的「保存」只保存设置，列表不会立刻变动；点「分析并预览」后才按新设置重算。

## 🧩 命名模板

默认模板：`{title}.{se}{tags}.{group}`

| 占位符 | 含义 |
|---|---|
| `{title}` | 片名（TMDB 中文名优先；可在设置里关掉） |
| `{se}` | 季集，如 `S01E05`（TMDB 季集可覆盖） |
| `{season}` | 季号，两位补零（如 `01`） |
| `{episode}` | 集号，不补零（如 `5`；要 `05` 请用 `{se}`） |
| `{tags}` | 规格标签（分辨率 / 编码 / 音频 / 字幕等；可重排、可省略重复容器） |
| `{group}` | 字幕组（为空时自动省略） |
| `{ext}` | 扩展名 |

常用选项：

- **中文名优先简体** / **使用 TMDB 中文名** / **采用 TMDB 季集**
- **重排规格** / **省略重复容器** / **用文件夹名补标题**
- **默认季号**（0–99）、**集数位数**（1–4）
- **包含子文件夹**、**载入后自动分析**

## 🧠 TMDB 识别与缓存

- **离线库** `tmdb离线库.txt`：只保存识别成功的标题与季集；再次查询先查内存、再查离线库，最后才联网
- **清空缓存**：设置里的「清空缓存」按钮；二次确认后一次删除 `tmdb离线库.txt` 与 `.bak`、`分析结果缓存.txt` 与 `.bak`，清空内存离线库、TMDB 记忆缓存与按文件的分析缓存。下次 TMDB 分析会重新联网查询所有文件；不动片名对照表、改名历史、视频文件、`settings.ini`，分析中不能清
- **分析结果缓存** `分析结果缓存.txt`：保存每个文件上次的分析结果（**查不到的空结果也保存**），缓存键是「完整路径 + 修改时间」；文件改名后会挂到新路径/新名字
- 扫描完成后日志会告诉你结果来源，例如：

  ```text
  分析结果来源：缓存命中 6431 个文件，还需实时分析 4 个
  开始分析 TMDB：沿用本地缓存 6431 个文件，实时查询 4 个文件
  正在查询 TMDB： 0/4（6 路并行）...
  TMDB 分析完成：4/4 ｜ ...
  ```

- **只分析缓存缺失的文件**：缓存命中的文件不再进入这一轮查询；全部命中时自动分析不会触发，手动点「TMDB 分析」也不会白跑
- **强制刷新**：4 秒内连点三次「TMDB 分析」= 跳过离线库与分析缓存，全量重新查（确认框会提示）
- 电影候选（beta）也会进缓存，失败/「待识别电影」的结果不会再让每次打开都重跑
- 缓存与离线库保存在 exe 同目录；该目录不可写时自动放到 `%APPDATA%`

## ⚡ 大目录 / SMB 网络目录

对局域网 SMB（如 `\\NAS\影视\动漫`）6435 个文件实测过的优化：

- **扫描枚举**：按层 4 路并行 — 54.1 秒 → **46.9 秒**
- **建表**：`BuildRows` 6 路并行 — 37.5 秒 → **23.3 秒**
- **扫描进度**：每秒打印「已找到 N 个视频文件 / 正在建表…」，不再像卡住
- **超时**：120 秒 → 900 秒，大目录不再被误判超时
- **列表刷新**：WPF 列表改为 `DataVersion` 版本门控 —— 日志刷屏不再触发整表重建
- **收尾**：只重建一次表格；只写变化的单元格；缓存行颜色与 ToolTip；日志输出「列表收尾耗时 X 秒」
- **分析**：只查没有缓存的缺失文件 — 6431 命中 + 4 缺失 → 只查 4 个
- **写盘**：离线库、分析缓存、TMDB 日志全部后台线程写，不阻塞界面

## 📦 下载与版本

- [最新正式版](https://github.com/Little-YuYu/anime-batch-renamer/releases/latest) **v9.2.3.8** — 稳定，推荐普通用户使用
- [最新测试版](https://github.com/Little-YuYu/anime-batch-renamer/releases/tag/v9.2.8.4-beta) **v9.2.8.4-beta** — 额外的电影识别/电影命名、搜索定位等实验功能；可能不稳定
- [全部 Releases](https://github.com/Little-YuYu/anime-batch-renamer/releases) — 已发布的版本

**近期有较大改动的正式版**（均有独立 Release 可直接下载）：

- [v9.2.3.8](https://github.com/Little-YuYu/anime-batch-renamer/releases/tag/v9.2.3.8) — 「保存」按钮移到 API Key 输入框右侧同排（浅蓝高亮加粗不变）；底部只剩导入/导出/清空缓存/取消；两行输入框与按钮用共享列宽对齐
- [v9.2.3.7](https://github.com/Little-YuYu/anime-batch-renamer/releases/tag/v9.2.3.7) — 「恢复默认模板」按钮移到命名模板输入框右侧同排，浅蓝底同下面按钮；API Key 框仍与模板框等宽（396）
- [v9.2.3.6](https://github.com/Little-YuYu/anime-batch-renamer/releases/tag/v9.2.3.6) — 设置输入框对齐：API Key 框补右边距 15，与命名模板框同宽（494）
- [v9.2.3.5](https://github.com/Little-YuYu/anime-batch-renamer/releases/tag/v9.2.3.5) — 两个缓存按钮合成一个「清空缓存」：一次删离线库 + 分析结果缓存（含 .bak）并清对应内存缓存
- [v9.2.3.4](https://github.com/Little-YuYu/anime-batch-renamer/releases/tag/v9.2.3.4) — 设置拆成两个按钮：**删除离线库** / **删除分析缓存**，各自二次确认
- [v9.2.3.3](https://github.com/Little-YuYu/anime-batch-renamer/releases/tag/v9.2.3.3) — 设置面板新增「删除离线库」按钮（与导入/导出同款样式），二次确认后删除离线库与 .bak 并清空内存缓存
- [v9.2.3.2](https://github.com/Little-YuYu/anime-batch-renamer/releases/tag/v9.2.3.2) — 修「Season 2 - 13」被误折成 S02E01 的集号错误；修与 beta 共用分析缓存时片名变「0」
- [v9.2.3.0](https://github.com/Little-YuYu/anime-batch-renamer/releases/tag/v9.2.3.0) — 合入流畅性改动：列表按数据版本刷新、收尾单次重建、并行建表/枚举、只查缓存缺失文件
- [v9.2.2.0](https://github.com/Little-YuYu/anime-batch-renamer/releases/tag/v9.2.2.0) — SMB 卡顿与缓存重跑修复；写盘移后台；失败结果也缓存
- [v9.2.1.0](https://github.com/Little-YuYu/anime-batch-renamer/releases/tag/v9.2.1.0) — 番剧 TMDB 匹配修复：年份提示、中文保底、新版离线库
- [v9.2.0.0](https://github.com/Little-YuYu/anime-batch-renamer/releases/tag/v9.2.0.0) — 新增分析结果缓存
- [v9.1.9.0](https://github.com/Little-YuYu/anime-batch-renamer/releases/tag/v9.1.9.0) — 合入界面改进：独立小窗、自绘 Win11 右键菜单
- [v9.1.8.0](https://github.com/Little-YuYu/anime-batch-renamer/releases/tag/v9.1.8.0) — 修无意义改名：标签顺序/大小写等价判定
- [v9.1.7.0](https://github.com/Little-YuYu/anime-batch-renamer/releases/tag/v9.1.7.0) — SMB 卡顿根治：UI 线程不再做目录检查
- [v9.1.6.0](https://github.com/Little-YuYu/anime-batch-renamer/releases/tag/v9.1.6.0) — 固定设置浮层与确认框样式
- [v9.1.5.0](https://github.com/Little-YuYu/anime-batch-renamer/releases/tag/v9.1.5.0) — 最大化不再盖住任务栏
- [v9.1.4.0](https://github.com/Little-YuYu/anime-batch-renamer/releases/tag/v9.1.4.0) — 标题括号别名处理修复

> 每个 Release 资产统一命名为 `AnimeBatchRenamer.<版本号>.exe`，正文里带完整 SHA-256 与更新说明。

## 🗂️ 版本号规则

四段式 `M.m.b.p`，每一位 0–10，满 11 往左进 1：

| 改动大小 | 动哪一位 | 例子 |
|---|---|---|
| 小改（细节 / 小 bug） | 第 4 位 +1 | `9.2.3.0` → `9.2.3.1` |
| 稍大（功能内部调整、一批修复） | 第 3 位 +1，第 4 位归零 | `9.2.0.0` → `9.2.1.0` |
| 中等（加一个功能） | 第 2 位 +1，后两位归零 | `9.1.9.0` → `9.2.0.0` |
| 大改（换架构 / 重写） | 第 1 位 +1，后三位归零 | `8.10.1.3` → `9.0.0.0` |

- `beta` 版在版本号后加 `-beta`，每次只把最后一位 +1（满 11 进位），如 `9.2.7.9-beta`
- 自动进位脚本：`tools\版本号.ps1 -Bump p|b|m|M`（或 `-Beta`）

## 🏗️ 从源码构建

需要 Windows + .NET Framework 4.0 自带的 `csc.exe`（不需要 Visual Studio 或 NuGet）。

```powershell
# 正式版：编译 → 自检 → 存档到 历史版本\ → 追加版本历史.md
.\build.ps1 -Note "这一版改了什么"

# beta：exe 名字带 -beta，快照放 历史版本\beta\
.\build.ps1 -Beta -Note "这一版改了什么"

# 只编译 + 自检，不存档
.\build.ps1 -NoSnapshot -Note "调试"
```

- `build.ps1` 里的 `$nas` 默认为空（不同步）；想同步到自己的共享目录就在副本里填上路径
- 自检：`.\build\动漫批量重命名.exe --selftest`，会生成 `selftest.log`
- 回退到旧版本：`.\tools\回退.ps1 -Ver 9.2.0`（需要本地有对应的历史版本快照）

## 📁 项目结构

| 路径 | 说明 |
|---|---|
| `src\NamingEngine.cs` | 文件名解析、模板渲染、等价判定 |
| `src\MovieNaming.cs` | 电影文件名解析（beta） |
| `src\Tmdb.cs` / `src\Store.cs` | TMDB 查询与匹配；离线库、改名/撤销、设置与历史存储 |
| `src\Ui.cs` | WinForms 引擎：扫描、分析、列表、改名/撤销 |
| `src\RenameDesktop.cs` / `.xaml` | WPF 外壳：窗口、列表、设置浮层、日志、菜单 |
| `src\SelfTest.cs` | 108 条自检 |
| `docs\` | README 用截图与 banner |
| `build.ps1` | 一键编译 + 自检 + 存档 |
| `tools\` | 版本号进位、回退脚本 |
| `版本号规则.txt` / `版本历史.md` | 版本规则与发布记录 |

## ❓ 常见问题

**Q：为什么扫描完了没有自动分析？**
设置里的「载入后自动分析」没开、或还没填 TMDB API Key。打开它并保存后重新「分析并预览」即可；也可以直接点「TMDB 分析」。

**Q：明明有缓存，为什么日志里还有「正在查询 TMDB 0/N」？**
现在 N 只统计**没有缓存的缺失文件**。如果日志显示 460 而不是 4，说明是旧版本；请更新到 v9.2.3.8 或 v9.2.8.4-beta 之后。

**Q：怎样强制重新识别？**
4 秒内在「TMDB 分析」上连点三次，确认后跳过离线库与分析缓存全量重查。

**Q：会不会重复改名 / 改乱了怎么办？**
所有结果先显示在列表里，只有勾选的才会改名；改完可「撤销」或查看「更改历史」。

**Q：支持哪些视频扩展名？**
mkv、mp4、avi、mov、m4v、ts、m2ts、wmv、flv、rmvb、rm、mpg、mpeg、webm、mts、m2t、tp、trp、f4v、mpe、mpv、vob、iso、asf、divx、ogm、3g2、mxf、wtv、dvr-ms、dat、amv、m1v、m2v、3gp、ogv、mka 等。

**Q：截图里是什么文件夹？**
演示用的临时样片目录，仅用于展示界面；仓库不含任何真实的用户文件、路径或 API Key。

## 🔐 隐私

- 工具完全本地运行；只有执行 TMDB 分析（手动点击，或开启「载入后自动分析」）时才把**片名/年份**发给 TMDB API
- TMDB API Key 只保存在本机 exe 目录的 `settings.ini` 中，仓库、Release 均不含任何 Key
- 仓库源码已清理本机路径、内网地址与配置；请勿把 `settings.ini`、`tmdb离线库.txt`、`分析结果缓存.txt`、`tmdb日志.txt` 等本机数据提交回来

## ⚠️ 声明

- TMDB 数据来自 [The Movie Database (TMDB)](https://www.themoviedb.org/)，使用请遵守其条款
- 本项目仅供个人整理本地媒体文件使用，请自行备份并确认改名结果后再执行
