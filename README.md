# LyricBridge · 潮汐歌词

> **本仓库是本地修改版 fork**：基于上游 [0ran/LyricBridge](https://github.com/0ran/LyricBridge) 2.0.1（`94c6dc8`），新增了 **foobar2000 同目录同名 LRC 优先读取**。修改说明见下方「foobar2000 本地同名 LRC（本 fork 新增）」一节。

独立的 Windows 托盘歌词桥：读取系统媒体会话，匹配歌词，并通过本地 HTTP / WebSocket 服务提供播放状态和歌词。

2.0.1 优先监听 127.0.0.1 的 8765 端口，冲突时依次尝试 18765、28765、38765、48765。再次双击会打开实际监听的页面。启动程序后，壁纸自动连接本机歌词服务。如用 `--port` 指定单个端口，壁纸只会自动发现上面列出的五个端口。默认端口可用时可直接打开 `http://127.0.0.1:8765/`，也可从托盘的「网页预览测试」打开，无需密钥或配对。程序仅监听本机，保留 Host 和网页来源校验。

此目录可单独复制到其他位置或作为 GitHub 仓库根目录。只包含 LyricBridge，不包含壁纸场景、3D 模型、特效、Three.js、字体资产或 Node.js 工程。

## 说人话

此项目完全由AI编写 
针对Wallpaper engine独立网页壁纸歌词显示开发的软件
出现任何修复和和优化 可自行提交给AI处理 我单纯是负责底层逻辑

适配壁纸：
壁纸名：麻匪 CD光盘磁带四合一 媒体识别 4-in-1 CD optical disc tape Media Player
壁纸名链接：暂未发布 暂时留空

目前适配开源播放器推荐
- 澜音CeruMusic：https://github.com/timeshiftsauce/CeruMusic
- SPlayer：https://github.com/imsyy/SPlayer
- HyPlayer：https://github.com/HyPlayer/HyPlayer

### foobar2000 本地同名 LRC（本 fork 新增）

针对“foobar2000 曲库里的歌曲同目录已有同名 `.lrc`，LyricBridge 却仍去在线匹配或匹配不到”的情况，本 fork 做了以下修改：

- **定位当前播放文件**：播放器为 `foobar2000` 时，通过 Windows 句柄枚举（`NtQuerySystemInformation` + `GetFinalPathNameByHandle`）找到 foobar2000 当前打开的音频文件。同时打开多个音频文件时，会按文件名与歌名、版本标记（Off Vocal / Instrumental / Live / Remix 等）挑选最匹配的一个。
- **读取同目录同名歌词**：在音频文件所在目录查找同名 `.lrc` / `.LRC` / `.txt` / `.TXT`（不超过 500 KB）。编码依次尝试 UTF-8（含 BOM）、UTF-16 LE/BE，失败后回退 GB18030，解析复用已有的 `LyricLoader.FromText`。
- **优先于缓存与在线检索**：命中本地 LRC 后直接返回（`source = "local"`、`score = 1`），不再触发本地缓存或任何在线请求；未命中时才回退到原有逻辑。
- **只影响 foobar2000**：其他播放器、在线歌词源、界面语言和壁纸协议均未改动。
- **验证**：内置 `--self-test` 560 项通过；用带同目录同名 3 行 `.lrc` 的测试音频实测，WebSocket 状态返回 `lyr.source = "local"`、`lyr.n = 3`、`lyr.trace = []`，壁纸正常显示歌词。

注意：播放进度仍依赖系统媒体会话提供的播放时间轴（foobar2000 可配合 foo_smtc 插件使用）。

本次改动文件：`LocalLyrics.cs`（新增）、`Lyrics.cs`、`LyricsSelfTest.cs`、`README.md`。

### 歌词来源说明

- **自动检索（默认）**　同时查询网易云音乐、QQ 音乐、酷狗音乐、汽水音乐（实验性）和 LRCLIB，根据歌名、歌手、专辑和时长尝试匹配歌词。兼容部分专辑版本后缀和歌手别名。歌手缺失时必须有相符的专辑和时长。
- **网易云音乐**　只查询网易云音乐。
- **QQ音乐**　只查询 QQ音乐。
- **酷狗音乐**　通过歌曲信息和时长检索 LRC。
- **汽水音乐（实验性）**　按曲目编号读取歌词。接口可能返回空结果。
- **LRCLIB**　只查询 LRCLIB 开放歌词库。

- **Spotify 和 Apple Music**
可用上述歌词来源匹配播放的歌曲。汽水音乐接口可能返回空结果，建议优先使用自动检索。

用这些播放器听歌时，只要潮汐歌词能识别当前曲目，就可以选「自动检索」尝试匹配。歌曲未被识别时，可以打开「网页预览测试」，手动输入歌名和歌手搜索。

## 界面语言

托盘菜单右侧的「语言」子菜单提供 **36 种界面语言**，默认**简体中文**。选中后立即生效并写入 `data/ui-settings.json`，下次启动继续使用：

- 「跟随系统语言」按 Windows 的界面语言选择；系统语言不在 36 种之内时用英文。
- 其余按母语名称列出（Deutsch、日本語、العربية…），当前项打勾，换语言不需要重启。
- 阿拉伯语、波斯语、希伯来语会把托盘菜单和网页切换成从右到左排版。
- 网页（「网页预览测试」）跟随同一份设置：托盘切换语言时，已打开的网页通过 WebSocket 收到语言字段并即时更新，不需要刷新。
- 语言文件在 `locales/<语言代码>.json`，与壁纸页面用同一套语言代码。中文、英文为人工校对基准，其余语言为机器翻译基线，可自行润色。

`locales/` 里每种语言至少包含托盘菜单、歌词来源说明、网页主要界面的文案；深度诊断面板的明细字段若缺少对应翻译，会回退到英文，不会显示为空白或键名。

## 内容

- `*.cs`、`LyricBridge.csproj`：软件源码及 .NET 工程。
- `locales/*.json`：36 种界面语言文案，编译时内嵌到 exe；托盘菜单与网页共用。
- `note.ico`：程序与托盘图标。
- `wwwroot/index.html`：软件自己的歌词控制页，包含歌词查看、搜索、导入和校准；编译时内嵌到 exe。这不是壁纸页面，不能删除。
- `build.cmd`、`build.ps1`：独立构建入口。
- `一键打包到根目录.cmd`：双击后将单文件程序生成在本目录根目录。
- `歌词桥网页预览.cmd`：启动本目录中的程序并打开歌词网页。
- `THIRD_PARTY_NOTICES.md`：软件依赖声明。

## 直接使用（大多数人看这里）

**不用打包。** 从 Releases 下载 `LyricBridge.exe`，双击即可运行：单文件自包含，不需要 .NET、Node.js、npm 或任何运行库。发行包里没有 exe 时，说明你拿到的是源码包。

源码包里的 `一键打包到根目录.cmd` 是给想自己编译的人用的。它**需要 .NET 8 SDK**（约 200 MB，不是 Node.js / npm），首次打包还要联网还原 NuGet 依赖；打包耗时几十秒到几分钟，产物 `LyricBridge.exe` 约 78 MB。缺 SDK 时脚本会直接打印安装指引（`winget install Microsoft.DotNet.SDK.8` 或 dotnet.microsoft.com 下载），不会只丢一句 PowerShell 报错。

## 构建

开发环境需要 Windows 10/11 x64、.NET 8 SDK（或更高版本的 SDK，能编译 net8.0 目标）。首次构建需要连接 NuGet 获取依赖。无需 npm、Node.js 或父目录里的任何工程文件。

双击 `build.cmd`，或在 PowerShell 中运行：

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\build.ps1 -RestartRunning
```

生成 `release/LyricBridge.exe`，Windows x64 自包含单文件版本。打包程序会先通过内置离线自检，再替换旧版本；仅当目标程序正在运行且自检通过后才会停止并重启它。失败时保留现有 EXE。

若希望 exe 直接放在本目录根目录，双击 `一键打包到根目录.cmd`。它会验证后更新单文件 `LyricBridge.exe`，并清理临时发布目录。

打包后双击 `歌词桥网页预览.cmd`，可启动托盘程序并打开本机歌词网页。

运行 `LyricBridge.exe`（或 `release/LyricBridge.exe`）后，右键托盘图标可选择歌词来源。自动检索查询网易云音乐、QQ 音乐、酷狗音乐、汽水音乐（实验性）和 LRCLIB。选择单个平台时只查该平台，选择“仅本地歌词”时关闭在线检索。点击“歌词来源说明…”可查看 Spotify 和 Apple Music 的歌词接口限制。同一份菜单里的“语言”可切换 36 种界面语言，默认简体中文。

选择“网页预览测试”访问控制页，默认地址为 `http://127.0.0.1:8765`，WebSocket 为 `ws://127.0.0.1:8765`。播放器功能取决于其媒体会话支持。“开机自动启动”可在托盘菜单中开启。

程序会在 exe 旁的 `data/` 写入日志、配置和歌词缓存，请放在可写目录中。重复启动通过本机实例事件通知已运行的程序；运行其他位置的旧版本时应先退出它，再测试本目录的 exe。界面语言保存在 `data/ui-settings.json`，与 `lyrics-settings.json` 分开，互不覆盖。

## 验证及发布

内置离线自检（根目录打包时）：

```powershell
Start-Process .\LyricBridge.exe -ArgumentList '--self-test' -Wait
Get-Content .\data\run.log
```

自检会逐个加载 36 种语言，确认托盘与网页的关键文案都有翻译。另可逐语言打印托盘菜单（只读，不写设置、不驻留）：

```powershell
.\LyricBridge.exe --dump-ui
```

GitHub 源码仓库包含此目录的源码、控制页、脚本和说明；`.gitignore` 排除了构建产物和个人运行数据。二进制通过 GitHub Releases 发布，可打包 `release/` 中的 exe 与依赖声明，勿附带 `data/`、`lyrics/`、日志或个人缓存。控制页已内嵌，不要求在 exe 旁另外分发 `wwwroot/`。

此目录由原工程根目录的“歌词桥备份到EXE.cmd”更新。备份是复制源码，不是移动，也不执行编译。不要同时编辑两份源码；以原工程 `bridge/` 为源，修改后重新备份，否则这里的修改可能被覆盖。

本目录 `build.cmd` 更新 `release/`；`一键打包到根目录.cmd` 将单文件 exe 写入本目录根目录。原工程根目录的两个启动脚本使用的是 `bridge/release/LyricBridge.exe`，应通过原工程的“歌词桥备份到EXE并打包.cmd”更新。

本项目自身源码的开源许可证尚未指定；第三方依赖许可证见依赖声明。
