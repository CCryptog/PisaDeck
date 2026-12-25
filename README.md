# PisaDeck · 皮萨记牌器

pisa 开发的 Windows 炉石传说记牌工具，面向双人构筑对战。只读游戏日志，局中显示紧凑记牌浮窗，局外管理本机战绩、套牌与 DLL 插件。

[下载最新正式版](https://github.com/CCryptog/PisaDeck/releases/latest) · [更新说明](RELEASE.md) · [插件 SDK 与开发指南](https://github.com/CCryptog/PisaDeck-SDK) · [官方插件](https://github.com/CCryptog/PisaDeck-Plugins)

客户端、SDK 和插件独立发布。v0.2.0 的原始附件仍在其发布页。当前主分支的「发现插件」从官方插件仓库读取最新正式版附件，「获取开发包」前往 SDK 发布页。客户端更新只检查本仓库。

## 安装和更新

1. 在发布页下载 `PisaDeck-Setup-v版本号-win-x64.exe`，保留文件名并运行。需要 Windows 10 或 11 x64 和 [Microsoft Edge WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/)。发布包包含 .NET 运行环境，当前没有代码签名。SHA256SUMS.txt 供核对文件。
2. 选择安装目录和快捷方式。安装向导自动查找日志，也可以指定游戏目录或 Logs。检测不到时可先完成安装，进入「记牌设置」重新选择。
3. 在首次引导中选择仅本机或同意分享。当前版本只在本机保存这个选择，尚无统计服务，不上传对局。可在「版本与隐私」撤回。升级前请从系统托盘退出旧版本，运行新版安装包，确认后覆盖安装并保留原配置。
4. 启动后会从本机现有游戏日志导入可识别的对局摘要。点击「收至托盘」可保持后台运行，双击托盘图标恢复主页。开始本人对局后浮窗自动显示，拖动顶部把手调整位置，点击分组标题展开或收起。结束后自动隐藏。
5. 每 24 小时检查一次 GitHub 正式发布，主页提示可查看版本说明、稍后提醒或跳过。可手动检查并找回跳过的版本。不会自动下载安装。卸载时退出程序并移除安装目录内的 PisaDeck.exe、其备份和对应快捷方式。本地战绩与偏好保留在下述数据目录。

## 统计范围

- 「历史战绩」按开局时间显示先后手、胜负、双方初始职业、游戏模式和我方套牌。点击记录查看摘要。「我的套牌」按使用时间和模式筛选，支持查看及复制套牌代码。胜率只统计已确定胜负的对局。
- 「我方牌库」显示基础费用、牌名与当前张数。「我方已用」和「对手已用」汇总从手牌打出的次数，包含生成牌和回手再打。英雄技能、场上技能、效果自动召唤及其他区域的动作不计入。隐蔽对手牌公开后补名。未确定的牌保留未知数量。
- 每局根据可见起手识别座位，从 Decks.log 读取套牌，用 Power.log 跟踪实体。可临时手动指定套牌代码及座位，换套牌后请清空。新卡、特殊机制、不完整日志、重连、观战和非构筑玩法可能出现漏记或识别偏差。套牌广场暂未开放。
- 当前统计依据为游戏日志。程序不读取游戏内存，不模拟操作。

## 本机数据与联网

数据目录为 `%LOCALAPPDATA%\PisaDeck`。history.db 保存对局摘要和我方套牌版本，settings.json 保存偏好设置。逐牌明细仅用于局内计数，不持久化双方出牌时间线。软件会向 GitHub 查询版本和插件附件，不附带战绩。第三方插件可访问本机文件及网络，启用前请确认信任来源。开发者模式使用独立调试宿主。旧版 HTTP 插件服务已移除。

## 日志设置

手动目录优先。自动查找依次尝试 `HEARTHSTONE_LOGS`、安装注册表、系统程序目录和固定磁盘常用目录。

如果游戏中仍没有 Power.log，完全退出游戏，备份 `%LOCALAPPDATA%\Blizzard\Hearthstone\log.config`，再检查以下两节。已有同名节时合并对应项，保留其他配置。重新启动游戏并进入对局后检查日志。PisaDeck 不修改游戏配置。

```ini
[Power]
LogLevel=1
FilePrinting=true
ConsolePrinting=false
ScreenPrinting=false
Verbose=true

[Decks]
LogLevel=1
FilePrinting=true
ConsolePrinting=false
ScreenPrinting=false
Verbose=false
```

## 开发与验证

Windows x64 和 .NET 10 SDK，推荐 PowerShell 7。项目通过 Git 子模块锁定 SDK 版本。首次克隆请使用以下命令，已克隆的项目在拉取主分支后运行 `git submodule update --init --recursive`。GitHub 自动生成的源码压缩包不包含子模块内容。

```powershell
git clone --recurse-submodules https://github.com/CCryptog/PisaDeck.git
cd PisaDeck
dotnet run --project PisaDeck
dotnet run --project Tests
dotnet run --project Tests -- --ui
dotnet run --project Tests -- $env:HEARTHSTONE_LOGS
./tools/release.ps1
```

Tests 默认运行合成日志测试。传入 Logs 根目录可回放完整的双人对局并校验重复导入。--ui 在独立临时目录测试 WebView2 引导。发布脚本使用固定版本的 SDK 模板验证插件加载，仅生成客户端安装包和校验文件，输出到 dist 下的版本目录。更新项目版本和 RELEASE.md 后推送对应的 vX.Y.Z 标签即可触发发布工作流。

中文卡牌编号、名称与费用索引来自 [HearthstoneJSON](https://hearthstonejson.com/)。用 Python 3 运行 `python tools/cards.py` 更新离线索引后重新构建。炉石传说及游戏相关内容归原权利人所有，本项目为独立开发的非官方工具。
