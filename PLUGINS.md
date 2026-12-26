# PisaDeck 插件

[开发文档和入门模板](https://github.com/CCryptog/PisaDeck-SDK) · [下载 SDK](https://github.com/CCryptog/PisaDeck-SDK/releases/latest) · [官方插件与贡献指南](https://github.com/CCryptog/PisaDeck-Plugins)

开发插件只需要 .NET 10 SDK 和独立开发包。在「插件设置」中选择「发现插件」或「从 ZIP 安装」。启用前确认信任来源，重启生效。

修改契约请向 SDK 仓库提交变更。客户端和官方插件仓库分别通过 `vendor/PisaDeck-SDK` 子模块固定版本。升级依赖时先验证兼容性，再提交更新后的子模块指针。

重新编号后的客户端 v0.1.0 支持 SDK v1.1.0 的契约 v2。实现 `IMatchPlugin.OnMatch` 可获取本局双方累计抽牌、使用、摧毁数与我方已识别手牌。返回 `Area.Status` 可在我方窗口顶部固定显示提示，最多显示三行。原契约 v1 插件仍只接收原有的三个区域。开发者模式新增「抽牌与换牌」场景。
