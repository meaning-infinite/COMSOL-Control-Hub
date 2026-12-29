# COMSOL 批量求解与导出工具

## 计算红线

- 禁止用正式模型或其副本做计算测试。导出测试复用已有解。
- 确需求解时只用专用小模型，取最少验证点数。按完整参数组合核算点数、耗时和核数。求解、扫参、重划网格遵循工作区授权规则。

## 开发

- 桌面交互遵循 [Microsoft Fluent 2](https://fluent2.microsoft.design/components/web/react/core/dialog/usage)。优先行内操作，明确焦点、键盘行为和图标提示，弹窗按任务组织并检查不同缩放下的布局。
- 视觉外观由 `driver/StudioAppearance.cs` 集中定义。设置 → 常规提供「界面风格」（Fluent、E-Ink、Linear）与「颜色模式」（跟随系统、浅色、深色），名称省略 Design 和 Style。三种风格共用布局、组件、状态与键盘逻辑。新增控件按语义取色，避免缓存静态颜色或按风格复制页面。动效尊重系统关闭动画的偏好，E-Ink 仅保留短促的操作反馈。
- 外观偏好只在桌面层按本机用户保存。切换应原位生效，保留选择、输入、焦点和运行任务。求解、调度、传输协议、共享状态与命令行均不依赖桌面外观。
- 面向公共电脑。改动接入 `run.bat` 调用的 `cli.ps1`，兼容 Windows PowerShell 5.1、远程控制台和不同 COMSOL 安装路径。
- `.ps1`、`.psd1` 用 UTF-8 BOM，`.bat` 用 ASCII、CRLF。
- 修改 `driver/ExportDriver.java` 后用 COMSOL 自带 JDK 编译为 Java 11，编译参数见 `update.ps1` 的 `Repair-Driver`。主类和内部类随源码提交。
- 新增运行文件时核对 `release.psd1` 清单、`pack.ps1` 打包和 `update.ps1` 安装。
- 离线发布包放在工具目录的 `dist/`，保留版本号。用 `update-offline.bat` 验证最高版本选择、校验失败退出和原包保留。

## 验证

- 用 PowerShell 5.1 解析脚本，从正式入口验证，优先用 `-Modules`、`-DryRun`。菜单须支持按键和重定向，空闲时不重画。队列须支持重开续跑。
- 本地通过后，仅请用户验证公共电脑特有行为，附版本、最短步骤和通过条件。
- 视觉改动在新 Windows PowerShell 进程运行 `tests/desktop-gallery.ps1 -AppearanceMatrix -OutputDirectory TEMP_gallery`，用离线样例验证三种风格各自的浅色和深色，检查切换、重启恢复、键盘焦点、选中与错误状态、弹窗和缩放。测试使用隔离的用户状态，禁止改写真实偏好。

## 交付

- README 只写用途、入门步骤和文档入口。接口细节写入 `docs/API.md`，配方字段写入 `recipes/README.md`。
- 用户可见的改动同步 `CliVersion`、README 徽章和 `docs/API.md` 版本记录。
- 核对差异，只提交本次文件。默认推送 GitHub `origin/master`，回读远端提交号，交付版本、提交链接和实测范围。
- 每次更新都需形成离线更新包
