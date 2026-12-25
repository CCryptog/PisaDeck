# PisaDeck 插件开发指南

目标为 Windows x64 和 .NET 10。使用发布附件中的 SDK 压缩包，解压后在包含 CardHighlight.csproj 的目录运行 `dotnet build -c Release`。无需主程序源码。仓库内开发可以运行 `dotnet build examples/CardHighlight -c Release`。

在「开发者模式」选择 `bin/Release/net10.0`。确认信任后，在独立宿主中运行抽牌、回手再打、奥秘揭示或空牌表场景。控制台显示回调耗时、返回标记和异常。调试宿主在 30 秒后超时。需要断点调试时可用 IDE 启动 PisaDeck.exe，传入 `--plugin-debug "插件目录的绝对路径" 0`，场景编号从 0 到 3。调试数据不会进入战绩。

## 开发契约

实现 `PisaDeck.Plugin.IPlugin` 的公共无参类。替换示例的类名和命名空间，同步更新 plugin.json 的 id、name、version、author、assembly 和 entryType。contractVersion 设为 1，id 使用小写英文字母、数字、点、下划线和短横线。示例项目会自动复制清单。

| 回调 | 用途 |
| --- | --- |
| Initialize | 获取插件自己的设置目录，可在此读取玩家偏好 |
| OnStart | 初始化本局状态 |
| OnChanged | 接收只读汇总行，返回需要高亮的标记。Area 为 Deck、Friendly、Opponent，Id 为卡牌字符串编号，未知牌可能为空 |
| OnEnd | 清空本局状态 |
| Shutdown | 程序正常结束时尽力释放资源 |

OnChanged 返回的 Mark 使用区域和编号匹配牌行，建议标签不超过三个汉字。插件按顺序在后台执行，连续快照可能合并。勿阻塞、依赖 UI 线程或假设有完整的逐次出牌事件。

## 安装和分发

打开「插件设置 → 打开插件目录」。每个插件单独创建文件夹，将 plugin.json、入口 DLL 和依赖 DLL 平铺放入。不要打包主程序、契约 DLL、用户配置和调试数据库。刷新插件列表后确认信任并启用，重启生效。改动文件后需要重新确认。

「发现插件」读取 CCryptog/PisaDeck 最新正式 Release 名为 `PisaDeck.Plugin.*.zip` 的附件。包内只允许根目录的 DLL 和 JSON，最多 50 个文件、压缩前后分别不超过 32 MiB 和 16 MiB。下载时核对发布附件的 SHA-256 摘要，已有相同 ID 时不会覆盖。发布者需审核代码和依赖。独立加载上下文不限制本机权限，普通插件运行在主进程，调试宿主也具有当前用户权限。只运行可信插件。
