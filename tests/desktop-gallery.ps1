#requires -Version 5.1
# Offline fixtures only. The production renderer draws directly to an offscreen bitmap.
param(
    [Parameter(Mandatory)][string]$OutputDirectory,
    [ValidateRange(640,7680)][int]$Width = 1280,
    [ValidateRange(480,4320)][int]$Height = 720,
    [ValidateRange(96,384)][int]$Dpi = 96
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$destination = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
[void][IO.Directory]::CreateDirectory($destination)
. (Join-Path $repo 'driver/CpuPlacement.ps1')
Add-Type -AssemblyName System.Drawing
Import-CliRuntime -Desktop

function Save-DesktopFrame([string]$Page, [string]$Expected) {
    $frame = ($ui.Frame($cols,$rows) -replace '\x1b\[[0-9;]+m','') -join ' '
    if (!$frame.Contains($Expected)) { throw "Unexpected page for $Page, missing $Expected" }
    $path = Join-Path $destination "terminal-$Page.png"
    $image = $grid.Snapshot($ui,$cols,$rows)
    try {
        $stream = [IO.File]::Open($path,'CreateNew','Write','None')
        try { $image.Save($stream,[Drawing.Imaging.ImageFormat]::Png) }
        finally { $stream.Dispose() }
    } finally { $image.Dispose() }
    Write-Output $path
}

function Send-DesktopKey([ConsoleKey]$Key,[switch]$Ctrl) {
    $ui.Key($Key,0,$false,$Ctrl.IsPresent)
}

$cli = [IO.File]::ReadAllText((Join-Path $repo 'cli.ps1'))
if ($cli -notmatch "\`$script:CliVersion = '(v[^']+)'") { throw 'Missing CLI version' }
$version = $Matches[1]
$groups = @(
    [ComsolCli.CpuGroup]@{Id=0;Count=32;Idle=8}
    [ComsolCli.CpuGroup]@{Id=1;Count=32;Idle=26}
    [ComsolCli.CpuGroup]@{Id=2;Count=32;Idle=12}
)
$grid = [ComsolCli.Terminal+Grid]::new($Dpi,$Width,$Height)
$cols = [int][Math]::Floor($Width / $grid.CellWidth)
$rows = [int][Math]::Floor($Height / $grid.CellHeight)
$ui = [ComsolCli.Terminal]::new($version,$groups)
try {
    $ui.LoadIcon((Join-Path $repo 'assets/comsol-tui.ico'))
    $ui.GetType().GetField('windowHint','Instance,NonPublic').SetValue($ui,'还原')
    $ui.SetDevices(@(
        [ComsolCli.DeviceInfo]@{Id='local';Name='本机工作站';Online=$true;Detail='3 个 CPU 组'}
        [ComsolCli.DeviceInfo]@{Id='lab1';Name='光子实验室 01';Online=$true;Paired=$true;Controller=$true;Latency='6 ms';Version=$version;Detail='校园直连 · 正在求解 2 项'}
        [ComsolCli.DeviceInfo]@{Id='lab2';Name='光子实验室 02';Online=$true;Paired=$true;Controller=$true;Latency='14 ms';Version=$version;Detail='飞连 · 空闲'}
        [ComsolCli.DeviceInfo]@{Id='lab3';Name='材料工作站';Paired=$true;Controller=$true;Version='v3.2.1'}
        [ComsolCli.DeviceInfo]@{Id='desk';Name='实验室笔记本';Paired=$true;Online=$true;Latency='8 ms';Version=$version;Detail='校园直连'}
    ))
    $ui.SetCatalog(@('光子晶体_正入射.mph','光子晶体_斜入射.mph','波导_模式分析.mph',
        '薄膜_透射光谱.mph','微环_谐振频率.mph','超表面_偏振扫描.mph','介质光栅_衍射效率.mph'),
        @('solved/参考结构.mph'),@('01_波长域通用大表','02_特征频率通用大表','80_共振场图导出','99_求解器历史记录导出'))
    $ui.SetSample($groups)
    # Keep the sample clock consistent with the two job estimates in the screenshots.
    $ui.GetType().GetField('workspace','Instance,NonPublic').GetValue($ui).sampledAt = '10:35:00'
    Send-DesktopKey Spacebar
    Send-DesktopKey DownArrow
    Send-DesktopKey Spacebar
    Save-DesktopFrame create '正入射'

    $finished = @(
        [ComsolCli.UiJob]@{Dir='d';Name='薄膜_透射光谱';Status='done';Stage='导出完成';When='09:32';Elapsed=298;Detail='output/薄膜_透射光谱'}
        [ComsolCli.UiJob]@{Dir='e';Name='微环_谐振频率';Status='done';Stage='求解完成';When='09:15';Elapsed=570;Detail='solved/微环_谐振频率.mph'}
    )
    $ui.SetJobs(@(
        [ComsolCli.UiJob]@{Dir='a';Name='光子晶体_正入射';Status='running';Group=0;Stage='求解';Pct=68;When='10:21';Elapsed=816;Eta=384;At=[datetime]'2026-12-01 10:35';Detail='波长扫描 · 34 / 50'}
        [ComsolCli.UiJob]@{Dir='b';Name='光子晶体_斜入射';Status='running';Group=2;Stage='求解';Pct=32;When='10:17';Elapsed=1080;Eta=2295;At=[datetime]'2026-12-01 10:35';Detail='波长扫描 · 16 / 50'}
        [ComsolCli.UiJob]@{Dir='c';Name='波导_模式分析';Status='pending';Stage='排队';When='10:05';Detail='等待 CPU 组'}
    ) + $finished)
    Send-DesktopKey P
    Save-DesktopFrame progress '光子晶体'
    Send-DesktopKey H
    $null = $ui.Next(0)
    $ui.SetHistory($finished)
    Save-DesktopFrame history '微环'
    Send-DesktopKey H
    Send-DesktopKey G
    $null = $ui.Next(0)
    $ui.SetArchive(@('光子晶体_参考结构.mph','薄膜_透射光谱.mph','微环_谐振频率.mph','介质光栅_周期扫描.mph'))
    Save-DesktopFrame archive '参考结构'
    $ui.SetUpdates($true,$true,$true,'meaning-infinite/COMSOL-Control-Hub','','已是最新版本',$false,$false)
    Send-DesktopKey F2
    Save-DesktopFrame settings '自动更新'
    Send-DesktopKey Escape

    if (!$ui.SwitchDevice('lab1')) { throw 'Missing sample device' }
    Send-DesktopKey D -Ctrl
    Send-DesktopKey DownArrow
    Save-DesktopFrame devices '光子实验室 02'
    Send-DesktopKey R
    Save-DesktopFrame rename '24'
    Send-DesktopKey Escape
    Send-DesktopKey F4
    $null = $ui.Next(0)
    $ui.Notify('')
    $ui.SetLink(1,'校园直连','选择当前设备使用的网络线路',@('校园  ·  已连接 · 返回概览',
        '校园  ·  更换本机接收地址','校园  ·  复制接收地址','飞连  ·  粘贴计算端线路'),@(),-1,$true,'routes')
    Save-DesktopFrame routes '校园直连'
    $ui.SetLink(2,'Agent 权限','仅开放已开启的操作。远程操作还需计算端授权。',@(
        'Agent    查看模型、配方与进度    开','Agent    提交计算    关','Agent    取回结果    开',
        'Agent    读取结果表格    开','Agent    更新此计算端中台    关','返回'),@(),-1,$true,'policy')
    Save-DesktopFrame permissions 'Agent'
    $ui.SetLink(3,'接收文件','核对文件清单',@('拒绝接收','选择接收目录'),@('透射光谱.csv','谐振场分布.png'),-1,$true,'review')
    Save-DesktopFrame transfer '核对文件清单'
} finally {
    $ui.Dispose()
    $grid.Dispose()
}
