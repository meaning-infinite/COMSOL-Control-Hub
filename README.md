<h1 align="center">COMSOL Hub</h1>

<p align="center">
  一台电脑管理多台计算端，也能接收多台控制端的作业。
</p>

<p align="center">
  <a href="docs/API.md#7-变更记录"><img alt="版本 v5.8.0" src="https://img.shields.io/badge/version-v5.8.0-70DCC5?style=flat-square"></a>
  <img alt="Windows PowerShell 5.1" src="https://img.shields.io/badge/Windows-PowerShell%205.1-87B7FA?style=flat-square">
  <img alt="COMSOL 6.1–6.4" src="https://img.shields.io/badge/COMSOL-6.1%E2%80%936.4-F2BE70?style=flat-square">
</p>

<p align="center">
  <a href="https://github.com/meaning-infinite/COMSOL-Hub/archive/refs/heads/master.zip"><strong>下载 ZIP</strong></a>　·　
  <a href="https://github.com/meaning-infinite/COMSOL-Hub/releases/latest">离线更新包</a>　·　
  <a href="docs/API.md#连接和进度">设备与线路</a>　·　
  <a href="recipes/README.md">配方指南</a>　·　
  <a href="docs/API.md">命令行参考</a>
</p>

**离线升级**　v5.0.2 及更早版本请下载 `comsol-export-` 开头的兼容包，其他版本下载 `COMSOL-Hub-` 开头的标准包。任选对应的一份放到 `update-offline.bat` 同级的 `dist/`，双击该脚本。

在工作区点「配方 ▾」，把 .psd1 放进「个人同步」。管理中控可在同一菜单维护团队共享配方。[同步范围与管理](recipes/README.md#配方管理)

## 团队模式

创建团队后，你自动成为所有者，本机作为管理中控接入。可在「权限管理」编辑本机 Agent 权限。点「接入计算端」生成邀请。计算端打开「本机工作站 → 团队模式 → 接入管理中控」，选空目录，粘贴邀请并接入。其他成员通过「加入团队」连接在线计算端。

[团队模式与首次接入](docs/团队模式.md)。

## 本软件解决的痛点

- **几个人用一台服务器，谁来动鼠标？**

  第三方远控软件收费昂贵，操作还卡。课题组几个人同时连上去，连鼠标都得抢。现在大家可以在自己的电脑上提交作业、看进度、取结果，谁也不用等谁让出桌面。

- **明明还有空闲核，COMSOL 怎么又挤在一起了？**

  Windows 的 CPU 处理器组分配逻辑稀烂，COMSOL 经常往最忙的组里挤。提交前可以先看各组负载，让中台自动选组，也可以自己指定。

- **每次都导出同一批图表，还得守着进度条？**

  计算、导出、查看，本来一气呵成的三步，总被进度条打断。把常用图表存成配方，求解结束后就会自动导出并取回结果，回来直接看。

- **想让 Agent 跑流程，又不放心把公共电脑交给它？**

  在「研究流程」选择持续研究或联合验证。由本机 Codex 或 DSH 准备模型、分析结果，Hub 按授权提交并取回。支持逐轮确认和限额内自动运行。

### 尚有极大优化空间，欢迎提 [issues](https://github.com/meaning-infinite/COMSOL-Hub/issues)、[PR](https://github.com/meaning-infinite/COMSOL-Hub/pulls)！

## 软件界面展示（示例数据）

![工作区。已选择两个模型、一份配方，CPU 组为自动。](assets/studio-workspace-v4.8.1.png)

<p align="center"><sub>首页同时显示各计算端的运行和排队项目。图中作业、设备和负载均为模拟数据。</sub></p>

## 第一次运行

1. 完整解压 ZIP，双击 **`ComsolHub.exe`**。保留完整程序目录。首次启动时默认在它旁边创建 `models/`、`output/` 和五个入口快捷方式。打开设置，在「工作目录」选择根目录，查看默认结构或单独指定模型、输出和配方目录。更改下次启动生效，已有文件留在原处。
2. 把 `.mph` 放入模型目录，默认是工具文件夹同级的 `models/`。也可以从资源管理器拖入本机列表添加快捷方式。列表自动刷新。
3. 选择计算目标、运行模式、模型和 CPU 组。需要导出时再选配方。点击「提交作业」进入进度页，或用「连续提交」留在工作区。
4. 点击首页项目卡片切换到对应设备的作业进度。

在「系统设置 → 常规 → 外观与语言」切换 Fluent、E-Ink 或 Linear，可选跟随系统、浅色或深色。选择即时生效，并保存在本机当前用户下。

点击左上角版本号，或打开「系统设置 → 更新日志」，可按版本、日期或关键词查找历次更新。

关闭窗口时可以选择退出或收起到系统托盘。勾选「记住选择」后，下次不再询问。可在「系统设置 → 常规」中更改。

默认将解文件写到 `models/solved/`，将导出结果和日志写到同级的 `output/`。提交成功后清空模型选择，保留配方和 CPU 组。

## 连接多台设备

两端安装 COMSOL 和 COMSOL Hub。首次配对建议接入同一局域网（如校园网）。

1. **控制端**　在「设备管理 → 添加设备」选择网关，点击「生成并复制邀请」，私下发给计算端。
2. **计算端**　复制邀请，在同一页面点击「粘贴并授权连接」。
3. **两端分别核对权限**　新配对默认全开，包含 Agent、远程更新及人工浏览、读取和新增磁盘文件。只与可信设备配对，在设备详情中关闭不需要的权限。已有配对沿用原授权。

**已配对后从校外连接**　两端先接入允许互访的校园 VPN 或私有组网。在设备详情的「飞连 / 组网」下，计算端选择接收网卡并复制线路，控制端点「粘贴线路并连接」。两端配置后，启动和掉线重连优先校园直连，不通时自动尝试组网。只用校园网无需配置。团队页右上角可打开「连接指南」。详见[选网卡和排查线路](docs/API.md#校外连接)。

点击侧栏下方的设备切换提交目标。拖动设备管理中的列表行即可调整顺序。两端更新至 v4.7.0 后，在「文件传输」一侧选择文件或文件夹，另一侧打开接收目录，点击中间的「传输」。也可以右键整理文件，或在两侧之间复制粘贴。

计算端之间复制时，先在侧栏选择源计算端，再到「文件传输」右栏选中文件或文件夹，点「复制到计算端」。[团队目录与权限](docs/团队模式.md#计算端之间复制文件)

## 第一次使用工作流

打开「研究流程 → 模板」，填写研究目标，选择课题资料、已配置的助手和计算端。首次建议逐轮确认。也可以拖入自己的 `.workflow.json` 文件，在本机重新绑定资料和设备。

[使用与模板编写指南](docs/工作流.md) · [交接协议](docs/API.md#研究工作流) · [模板格式](docs/workflow.schema.json)

### 研究流程示例

![Agent 分析结果并决定结束或迭代参数，本地调度器预检建模、选机提交，远程中台调度求解后回传结果，校验归档并写入数据库](assets/agent-workflow.png)

### 详细版

![主 Agent、子 Agent 与本地调度器协作，通过 MCP 控制中台下发作业、取回结果、归档和唤醒下一轮分析](assets/agent-workflow-detail.png)

## 使用与反馈

GUI 使用 `ComsolHub.exe`，命令行和 Agent 保留 `run.bat` 入口。点击左下角「意见反馈」，可以免登录提交文字，也可以用自己的 GitHub 账号提交并添加附件。两种方式都会公开创建 Issue。希望私下沟通时，请发邮件至 [2311648@mail.nankai.edu.cn](mailto:2311648@mail.nankai.edu.cn)。

[安装与更新](docs/API.md#67-结果交接与安装) · [设备与权限](docs/API.md#连接和进度) · [Agent 接入](docs/API.md#agent) · [反馈服务配置](https://github.com/meaning-infinite/COMSOL-Hub/tree/master/feedback) · [更新记录](docs/API.md#7-变更记录)

## 许可

[MIT + NO CLAUDE（MITNC-1.0）](LICENSE) · [协议原文](https://github.com/the-shop/mitnc/blob/main/versions/MITNC-1.0/LICENSE)
