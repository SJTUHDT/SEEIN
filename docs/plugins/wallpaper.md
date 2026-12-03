# 壁纸与桌面组件（预览）

新的可选 `wallpaper` 插件，面向 SEEIN 2.2.1 / Windows x64。Core 不包含此插件。

![触底 Dock](../images/wallpaper/dock.png)
![全部应用](../images/wallpaper/apps.png)

## 功能

- Dock 触底停留后浮出、离开后收起；运行状态圆点，固定应用在前、其他运行窗口在后，下载与回收站在右侧。
- 窗口召回和最小化使用 Windows 原生动画；悬停准备多窗口预览后显示。
- 全部应用：400ms 长按并移动超过 5px 后拖动，排序、组合文件夹、文件夹浮层和底部系统托盘。
- 壁纸库、可调时间与监控组件、字体及图标导入。线性图标统一跟随背景明暗。
- `seewall` 与运行依赖放在插件自身的 `host/`，安装包包含设置页、网页资源、原生托盘桥和后台宿主。

## 安装与依赖

从本仓库对应预览 Release 下载 `.seeinplugin`，在 SEEIN 2.2.1「应用设置 → 插件」导入。插件停用时停止后台，重新启用由宿主启动；无需另装 Windhawk。

需要 Microsoft Edge WebView2 Runtime。动态视频、场景和网页壁纸沿用本机 Wallpaper Engine；用户需要自行拥有并安装，插件不附带其程序或创意工坊作品。自动从 Steam 注册信息及游戏库发现安装位置，也支持手动导入壁纸。

文件搜索入口需启用效率工具插件；监控数据显示取决于 SEEIN 后台及硬件支持。SEEIN 公开版本没有 SeePDF 时，不应启用 PDF 快捷入口。

## 当前验收边界

这是预览插件：本机 Steam 最大化窗口底部已正常，浏览器残留白边及偶发底部缺口仍待排查。任务栏透明接管、工作区恢复和异常恢复在不同 Explorer/多显示器环境仍需要验证，不承诺所有应用无闪烁。

原系统任务栏属性会被记录并在正常关闭时恢复。异常退出恢复子进程采用等待事件，已检查样式、可见性及工作区恢复；自动隐藏边缘重新登记仍有待验证的分支。不要同时使用其他修改任务栏隐藏行为的软件。

本次公开移植完成桌面模块与宿主编译、前端测试、载荷构建及签名检查；没有替换用户正在运行的本机版本来测试公开载荷。

## 构建

Node.js/npm、.NET 10 SDK，以及带 MSVC x64 和 Windows SDK 的开发者 PowerShell：

```powershell
dotnet publish src/Modules/Wallpaper/Desktop/Seein.Desktop.Wallpaper.csproj -c Release -o .build/wallpaper-plugin
./scripts/Prepare-WallpaperPayload.ps1 -Destination "$PWD/.build/wallpaper-plugin"
```

`Publish-Modular.ps1 -Profile PublicFull` 会按插件定义构建并签名；Core 跳过此载荷。不分发私人字体、背景图、用户布局、账号信息、运行令牌或签名私钥。海报是界面示意，不是实机性能测量。

React / React DOM / Fluent UI Icons：MIT；WebView2：微软分发许可。原生代码参考 Seelen UI、ManagedShell、Lively 与 per-monitor-taskbar 的公开 API 使用思路，自行实现适配，不附带这些项目的运行程序。原生播放实验代码未附带 libmpv，正式路径使用 Wallpaper Engine。
