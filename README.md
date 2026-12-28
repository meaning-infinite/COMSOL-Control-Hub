<h1 align="center">COMSOL 控制中台</h1>

<p align="center">
  一台电脑管理多台计算端，也能接收多台控制端的作业。在左下角点选提交目标。
</p>

<p align="center">
  <a href="docs/API.md#7-变更记录"><img alt="版本 v4.4.0" src="https://img.shields.io/badge/version-v4.4.0-70DCC5?style=flat-square"></a>
  <img alt="Windows PowerShell 5.1" src="https://img.shields.io/badge/Windows-PowerShell%205.1-87B7FA?style=flat-square">
  <img alt="COMSOL 6.1–6.4" src="https://img.shields.io/badge/COMSOL-6.1%E2%80%936.4-F2BE70?style=flat-square">
</p>

<p align="center">
  <a href="https://github.com/meaning-infinite/COMSOL-Control-Hub/archive/refs/heads/master.zip"><strong>下载 ZIP</strong></a>　·　
  <a href="https://github.com/meaning-infinite/COMSOL-Control-Hub/releases/latest">离线更新包</a>　·　
  <a href="docs/API.md#连接和进度">设备与线路</a>　·　
  <a href="recipes/README.md">配方指南</a>　·　
  <a href="docs/API.md">命令行参考</a>
</p>

## 本软件解决的痛点

### 一台服务器，几个人抢鼠标

第三方远控软件收费昂贵，操作卡顿。课题组远控同一台设备，还得争夺控制权。

**各交各的作业。** 在自己电脑上选计算端、看进度、取结果，脱离恼人的第三方远控服务。

### 明明还有空闲核，COMSOL 偏要挤在一起

Windows CPU 处理器组分配逻辑稀烂，COMSOL 频繁挤在本就繁忙的处理器组。

**让中台自动选组，也可以自己指定。** 提交前就能看到每组的负载。

### 计算、导出、查看，一套三部曲被进度条打断好几次

要导出和查看的图表总是一致，反复输入和点击是不必要的重复劳动。远控再卡两下，鼠标又被抢走了。

**把常用图表存成配方。** 求解完接着导出，结果自动取回，回来直接看。

### 想让 Agent 跑流程，又不想让它接管公共电脑

在服务器上直接使用 Agent 有技术风险。把 Agent 留在本地，通过中台按设备和操作授权。现在可以自己写调度脚本，后续计划内置自动化工作流。

### 可参考的 Agent 自动化工作流

![Agent 分析实算结果和决策，本地调度器校验、提交和归档，远程服务器执行 COMSOL 双向求解](assets/agent-workflow.png)

### 尚有极大优化空间，欢迎提 [issues](https://github.com/meaning-infinite/COMSOL-Control-Hub/issues)、[PR](https://github.com/meaning-infinite/COMSOL-Control-Hub/pulls)！

## 工作区

![工作区。已选择两个模型、一份配方，CPU 组为自动。](assets/studio-workspace-v4.3.png)

<p align="center"><sub>首页同时显示各计算端的运行和排队项目。图中作业、设备和负载均为模拟数据。</sub></p>

## 第一次运行

1. 完整解压 ZIP，双击 **`ComsolHub.exe`**。保留完整程序目录。首次启动时默认在它旁边创建 `models/`、`output/` 和五个入口快捷方式。打开设置，在「工作目录」选择根目录，查看默认结构或单独指定模型、输出和配方目录。更改下次启动生效，已有文件留在原处。
2. 把 `.mph` 放入模型目录，默认是工具文件夹同级的 `models/`。也可以从资源管理器拖入本机列表添加快捷方式。列表自动刷新。
3. 选择计算目标、运行模式、模型和 CPU 组。需要导出时再选配方。点击「提交作业」进入进度页，或用「连续提交」留在工作区。
4. 点击首页项目卡片切换到对应设备的作业进度。

默认将解文件写到 `models/solved/`，将导出结果和日志写到同级的 `output/`。提交成功后清空模型选择，保留配方和 CPU 组。

## 连接多台设备

两端安装 COMSOL 和控制中台，接入同一局域网（如校园网）。跨网连接尚在调试中。

1. **控制端**　在「设备管理 → 添加设备」选择网关，点击「生成并复制邀请」，私下发给计算端。
2. **计算端**　复制邀请，在同一页面点击「粘贴邀请并授权连接」。
3. **两端分别核对权限**　新配对默认全开，包含 Agent、远程更新及人工浏览、读取和新增磁盘文件。只与可信设备配对，在设备详情中关闭不需要的权限。已有配对沿用原授权。

点击侧栏下方的设备切换提交目标。拖动设备管理中的列表行即可调整顺序。传文件时在两栏分别选择来源和目标，点击中间的「传输」。

## 使用与反馈

GUI 使用 `ComsolHub.exe`，命令行和 Agent 保留 `run.bat` 入口。点击左下角「反馈」可用自己的 GitHub 账号提交 Issue。免登录通道需维护者部署后启用。

[安装与更新](docs/API.md#67-结果交接与安装) · [设备与权限](docs/API.md#连接和进度) · [Agent 接入](docs/API.md#agent) · [反馈服务配置](https://github.com/meaning-infinite/COMSOL-Control-Hub/tree/master/feedback) · [更新记录](docs/API.md#7-变更记录)

## 许可

[MIT + NO CLAUDE（MITNC-1.0）](LICENSE) · [协议原文](https://github.com/the-shop/mitnc/blob/main/versions/MITNC-1.0/LICENSE)
