# PisaDeck 插件

[开发文档和入门模板](https://github.com/CCryptog/PisaDeck-SDK) · [下载 SDK](https://github.com/CCryptog/PisaDeck-SDK/releases/latest) · [官方插件与贡献指南](https://github.com/CCryptog/PisaDeck-Plugins)

开发插件只需要 .NET 10 SDK 和独立开发包。已安装的 v0.2.0 仍可加载契约 v1 插件，可手动下载插件 ZIP，解压到「插件设置 → 打开插件目录」下的单独子文件夹。启用前确认信任来源，重启生效。

修改契约请向 SDK 仓库提交变更。客户端和官方插件仓库分别通过 `vendor/PisaDeck-SDK` 子模块固定版本。升级依赖时先验证兼容性，再提交更新后的子模块指针。
