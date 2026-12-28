<h1 align="center">COMSOL 控制中台</h1>

<p align="center">
  一台电脑管理多台计算端，也能接收多台控制端的作业。在左下角点选提交目标。
</p>

<p align="center">
  <a href="docs/API.md#7-变更记录"><img alt="版本 v4.3.0" src="https://img.shields.io/badge/version-v4.3.0-70DCC5?style=flat-square"></a>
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

- 第三方远控软件收费昂贵，操作卡顿
- 课题组远控同一台设备，存在控制权冲突与争夺
- Windows CPU 处理器组分配逻辑稀烂，COMSOL 频繁挤在本就繁忙的处理器组
- 要导出和查看的图表总是一致，输入和点击是不必要的重复劳动
- 计算、导出和查看，连贯的 COMSOL 仿真三部曲总是被进度条打断，同时还要承受远控的卡顿和控制权冲突
- 在服务器 / 公共电脑上直接使用 Agent 存在技术风险
- 想让 Agent 接手自动化工作流？当前可基于中台自行构建脚本，未来更新将作为内置功能

**期望**　脱离恼人的第三方远控服务；自动 / 人为指定 CPU 处理器组；使计算和导出一体化；增强 Agent 对 COMSOL 仿真工作流的支持（受控权限）。

### 可参考的 Agent 自动化工作流

![Agent 分析实算结果和决策，本地调度器校验、提交和归档，远程服务器执行 COMSOL 双向求解](assets/agent-workflow.png)

### 尚有极大优化空间，欢迎提 [issues](https://github.com/meaning-infinite/COMSOL-Control-Hub/issues)、[PR](https://github.com/meaning-infinite/COMSOL-Control-Hub/pulls)！

## 工作区

![工作区。已选择两个模型、一份配方，CPU 组为自动。](assets/studio-workspace-v4.3.png)

<p align="center"><sub>首页同时显示各计算端的运行和排队项目。图中作业、设备和负载均为模拟数据。</sub></p>

## 第一次运行

1. 完整解压 ZIP，双击 **`ComsolHub.exe`**。保留完整程序目录。首次启动时默认在它旁边创建 `models/`、`output/` 和五个入口快捷方式。按 **`Ctrl+,`** 打开设置，在「工作目录」选择根目录，查看默认结构或单独指定模型、输出和配方目录。更改下次启动生效，已有文件留在原处。
2. 把 `.mph` 放入模型目录，默认是工具文件夹同级的 `models/`。也可以从资源管理器拖入本机列表添加快捷方式。列表自动刷新。
3. 选择计算目标、运行模式、模型和 CPU 组。需要导出时再选配方。点击「提交作业」进入进度页，或用「连续提交」留在工作区。
4. 点击首页项目卡片切换到对应设备的作业进度。按 **`Ctrl+/`** 查看设置中的快捷键。点击左下角「反馈」起草 GitHub Issue。

默认将解文件写到 `models/solved/`，将导出结果和日志写到同级的 `output/`。提交成功后清空模型选择，保留配方和 CPU 组。

## 连接多台设备

1. **添加设备**　在提交作业的电脑按 `F3`，选「本机作为控制端」，选择网卡，复制邀请。在运行 COMSOL 的电脑按 `F3`，选「本机作为计算端」并授权。每新增一条连接，两端重复一次。旧配对会自动加载。
2. **选择目标**　点击侧栏底部的本机或在线计算端。高亮行标出提交目标，悬停可查看各处理器组负载。其他连接继续同步进度并自动取回结果。
3. **管理设备**　点击「设备管理」或按 `Ctrl+D`，选择设备查看版本和连接状态。拖动设备调整顺序，点击名称旁的铅笔改名、红色垃圾桶删除配对，在同一页切换线路和管理权限。控制端也有自己的条目，可单独授权和断开。

计算端将远程作业的输入副本放入 `models/`，解文件放入 `models/solved/`，结果和日志放入 `output/远程作业/<配对 ID>/`。开启自动归档后，求解成功的输入副本移入 `models/archive/`。双方升级至 v3.2.1 后，可在进度和历史中查看归档状态及原因。[恢复旧远程作业](docs/API.md#恢复旧远程作业)

本机 Agent 可通过 MCP 比较已授权计算端的 CPU 占用、空闲逻辑核和排队情况。双方升级到 v3.2.0 或更高版本后，可在两端分别按 `F6` 授予对应设备更新权限，让 Agent 按设备 ID 更新计算端中台。

在「设置 → 作业与更新」中可联机安装本机更新。后台作业继续运行，窗口短暂重启后自动重连并恢复原计算目标。

进度页按 `D` 下载、`O` 打开结果。需要传其他文件时，双方升级到 v4.3.0，在计算端「设备管理」选中可信控制端，开启「人工文件访问」。该授权允许按权限访问作业区外的本地磁盘，Agent 仍受原权限限制。控制端在「文件传输」选择文件和目标文件夹，点击顶部中央按钮，展开底部记录查看进度。[远程目录和权限](docs/API.md#连接和进度) · [Agent 接入](docs/API.md#agent)

## 常用操作

| 想做什么 | 怎么操作 |
| --- | --- |
| 切换页面 | `N` 工作区，`P` 作业进度，`G` 模型归档。进度页按 `H` 查看历史 |
| 选择模型和配方 | 单击列名排序，拖动分隔线调整列宽，双击分隔线自适应。按住 `Ctrl` 逐项多选，按住 `Shift` 连选 |
| 排查核数波动和等待 | 在结果目录的 `log/` 查看 [作业日志](docs/API.md#610-作业日志)。`performance.csv` 记录逐秒采样，`events.jsonl` 记录排队、启动和结束等事件 |
| 排查掉线、延迟和传输慢 | 在两端各自的 `%LOCALAPPDATA%\comsol-export\logs\software\` 查看[软件日志](docs/API.md#软件日志) |
| 查看作业数量 | 进度页按提交时间从新到旧排列。累计提交按独立日志计数，清理模型和输出目录后仍保留，「历史记录」显示已结束作业数 |
| 移除已完成、已终止的作业 | 进度页按 `Del` 移除，`U` 撤销。保留历史、模型和结果 |
| 归档源模型 | 在工作区选择模型（可多选），或在进度页选择已结束的作业。按 `R` 再按 `Y`，移至 `models/archive/` |
| 恢复到工作区 | 按 `G`，选择归档模型，按 `Enter` 再按 `Y`。同名文件自动加编号 |
| 求解后自动归档 | 在「设置 → 作业与更新」开启「自动归档已求解完成的模型」。默认关闭。快捷方式只移动链接，解文件仍在 `models/solved/` |
| 关窗口，稍后再看 | `Q` 退出，后台继续计算。重开后自动接回未完成作业 |
| 检查更新 | 设置 → 作业与更新 → 检查更新。优先用 `dist/` 里的离线更新包，联网默认直连 GitHub，可切换为镜像优先 |

`run.bat` 仍可启动桌面，命令行和 Agent 继续使用原参数。桌面窗口默认最大化，保留任务栏。按 `F11` 还原或最大化。纯终端用 `run.bat -Console`，公共电脑可双击 `CPU-Check.bat` 验证 CPU 分组。面向 COMSOL 6.1–6.4，已在 6.2 和 6.4 实测导出。

[离线更新与安装](docs/API.md#67-结果交接与安装) · [全部快捷键](docs/API.md#23-交互键) · [更新记录](docs/API.md#7-变更记录)

## 许可

[MIT-NC](LICENSE) · 允许非商业使用、修改与分发，商业使用需事先取得书面授权。
