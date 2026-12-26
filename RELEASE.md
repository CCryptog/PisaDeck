## PisaDeck v0.1.0

本次重新编号。使用早期 v0.2.0 至 v0.2.6 的用户请从系统托盘退出旧版，手动下载并运行 `PisaDeck-Setup-v0.1.0-win-x64.exe`，选择原安装目录。旧版不会自动提示这次更新。覆盖安装保留本机战绩和设置。

- 我方与对手分别使用独立浮窗，支持记录探底、海中向导芬利爵士等效果揭示的牌库底卡牌。
- 战绩、套牌与插件页面适配窗口大小。职业改用文字显示，不再记录开局段位。
- 官方插件目录只提供[无界空宇费用](https://github.com/CCryptog/PisaDeck-Plugins/releases/latest)。换牌不计入抽牌。日志未提供实际费用时显示估算值。旧版已安装的插件可在「插件设置」中停用。
- 支持[插件 SDK v1.1.0](https://github.com/CCryptog/PisaDeck-SDK/releases/tag/v1.1.0) 的契约 v1 和 v2。GitHub 限流时会提示重试时间，也可下载 ZIP 后从本地安装插件。

需要 Windows 10 或 11 x64 和 Microsoft Edge WebView2 Runtime。安装包未做代码签名，可通过同页的 `SHA256SUMS.txt` 核对文件。
