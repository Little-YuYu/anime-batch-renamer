# 动漫批量重命名（Anime Batch Renamer）

Windows 上的番剧 / 电影批量重命名工具，单 exe 绿色运行，无第三方依赖（.NET Framework 4.0）。

- 解析文件名：片名、季集、字幕组、分辨率/编码/音频/字幕等规格
- 接入 TMDB：识别中文标题、按季集换算集号、结果写入离线库
- 分析结果缓存：同一文件夹（按文件路径 + 修改时间）再次打开不重复查询；只分析新增/变动的文件
- 离线库 / 分析缓存在分析结束时由后台线程写盘，不阻塞界面
- 支持 SMB / UNC 网络目录：扫描在后台按层并行枚举，每秒显示已找到的文件数
- WinForms 引擎 + WPF 外框界面（亚克力/磨砂、自定义右键菜单、片名搜索定位）
- 104 条自检（`--selftest`）

## 目录结构

| 路径 | 说明 |
|---|---|
| `src\` | 全部源码（C# / WPF XAML / 图标 / manifest），无 NuGet 依赖 |
| `build.ps1` | 一条命令编译 + 自检 + 存档 +（可选）同步共享目录 |
| `tools\版本号.ps1` | 版本号自动进位（四位 11 进制；`-Beta` 预发布版） |
| `tools\回退.ps1` | 按版本号回退到历史快照 |
| `版本号规则.txt` | 版本号与发版规则 |
| `版本历史.md` | 正式版发布记录 |

## 编译

需要 Windows + .NET Framework 4.0 自带的 `csc.exe`（`C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe`）。

```powershell
# 正式版：编译 → 自检 → 存档到 历史版本\ → 追加版本历史.md →（如果配置了 $nas）同步
.\build.ps1 -Note "改了什么"

# beta：exe 名为 动漫批量重命名.<版本>-beta.exe，快照放 历史版本\beta\
.\build.ps1 -Beta -Note "改了什么"

# 只编译 + 自检，不存档
.\build.ps1 -NoSnapshot -Note "调试"
```

`build.ps1` 里的 `$nas` 默认为空（不同步）。如需同步到自己的共享目录，填入路径即可。

## 首次使用

1. 运行 `动漫批量重命名.exe`（或自己 `.\build.ps1` 编译出的版本）
2. 「命名 / TMDB 设置」中填入 TMDB API Key（https://www.themoviedb.org/settings/api）
3. 选择文件夹 → 勾选「包含子文件夹」→「分析并预览」→ 按需「TMDB 分析」→ 确认后「重命名」

配置文件 `settings.ini`、离线库 `tmdb离线库.txt`、分析结果缓存 `分析结果缓存.txt` 都在 exe 同目录自动生成；本仓库不包含任何用户配置或密钥。

## 版本

- 正式版、beta 版规则见 `版本号规则.txt`
- 四个数字位每 0–10，满 11 进 1；beta 只动最后一位并带 `-beta` 后缀

## 说明

- TMDB 数据来自 https://www.themoviedb.org/ ，使用时请遵守其条款
- 本项目仅供个人整理本地媒体文件使用，请勿用于商业分发
