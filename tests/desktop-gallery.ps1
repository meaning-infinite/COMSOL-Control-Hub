#requires -Version 5.1
# Offline fixtures only. The production renderer draws directly to an offscreen bitmap.
param(
    [Parameter(Mandatory)][string]$OutputDirectory,
    [ValidateRange(985,7680)][int]$Width = 1280,
    [ValidateRange(605,4320)][int]$Height = 720,
    [ValidateRange(96,384)][int]$Dpi = 96,
    [switch]$AppearanceMatrix
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$destination = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
[void][IO.Directory]::CreateDirectory($destination)
. (Join-Path $repo 'driver/CpuPlacement.ps1')
Add-Type -AssemblyName System.Drawing
if ($AppearanceMatrix -and ('ComsolCli.Terminal' -as [type])) {throw 'Run -AppearanceMatrix in a fresh PowerShell process'}
Import-CliRuntime -Desktop

function Save-DesktopFrame([string]$Page) {
    $form.Render()
    [Windows.Forms.Application]::DoEvents()
    for($t=0;$t -lt 20;$t++){ $type.GetMethod('MoveIndicator',[Reflection.BindingFlags]'Instance,NonPublic').Invoke($form,@()) }
    $path = Join-Path $destination "studio-$Page.png"
    $surface = if($Page -like 'appearance-*' -or $Page -in 'settings','thanks','keys','folders','updates','changes','phases' -or $Page -like 'donation-*'){$popup}elseif($Page -eq 'feedback' -or $Page -like 'prompt-*'){$dialog}else{$form}
    $image = [Drawing.Bitmap]::new($surface.ClientSize.Width,$surface.ClientSize.Height)
    $origin=[Drawing.Point]::Empty
    $surface.DrawToBitmap($image,[Drawing.Rectangle]::new($origin,$surface.Size))
    try {
        $stream = [IO.File]::Open($path,'CreateNew','Write','None')
        try { $image.Save($stream,[Drawing.Imaging.ImageFormat]::Png) }
        finally { $stream.Dispose() }
    } finally { $image.Dispose() }
    Write-Output $path
}

function Assert-BoardTab($Grid,$Tab) {
    if($Tab -eq '团队概览') {
        $Grid=$type.GetField('historyGrid',$flags).GetValue($form)
        if(!$Grid.Visible -or $Grid.Bottom -gt $Grid.Parent.Height){throw 'History layout'}
        if($Grid.Rows.Count -or !$Grid.EmptyTitle){throw 'Invisible empty state'}
        $img=[Drawing.Bitmap]::new($Grid.Width,$Grid.Height)
        try {
            $Grid.DrawToBitmap($img,$Grid.ClientRectangle)
            $baseline=$img.GetPixel(5,$Grid.Height-6).ToArgb()
            $ink=0
            for($y=4;$y -lt $Grid.Height-6;$y+=3){
                for($x=[int]($Grid.Width/3);$x -lt $Grid.Width*2/3;$x+=3){
                    if($img.GetPixel($x,$y).ToArgb() -ne $baseline){$ink++}
                }
            }
            if($ink -lt 6){throw 'Empty-state text was not painted'}
        } finally {$img.Dispose()}
        return
    }
    if($Grid.Rows.Count -ne 3 -or !$Grid.Columns.Contains('actions')) {throw "Missing rows on $Tab"}
    if($Grid.Right -gt $Grid.Parent.Width -or $Grid.Bottom -gt $Grid.Parent.Height) {throw "Team grid overflow $Tab"}
    $Grid.CurrentCell=$Grid.Rows[1].Cells[0]
    $menu=$Grid.ContextMenuStrip
    $event=[ComponentModel.CancelEventArgs]::new()
    $menu.GetType().GetMethod('OnOpening',[Reflection.BindingFlags]'Instance,NonPublic').Invoke($menu,@($event))
    if($event.Cancel -or !$menu.Items.Count -or $menu.BackColor -ne $Grid.DefaultCellStyle.BackColor) {throw "Row menu $Tab"}
}

function Assert-CenteredActions($Dialog,$Buttons) {
    $row=@($Buttons | Sort-Object Left)
    $gap=$row[1].Left-$row[0].Right
    if ($gap -le 0 -or $row[0].Left -lt 0 -or $row[0].Bottom -gt $Dialog.ClientSize.Height -or
        [Math]::Abs($row[0].Left+$row[-1].Right-$Dialog.ClientSize.Width) -gt 1) {throw 'Dialog action bounds'}
    for ($k=1;$k -lt $row.Count;$k++) {
        if ($row[$k].Left-$row[$k-1].Right -ne $gap -or $row[$k].Top -ne $row[0].Top) {throw 'Dialog spacing'}
    }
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
$savedLocal = $env:LOCALAPPDATA
try {
    if ($AppearanceMatrix) {
        $env:LOCALAPPDATA = Join-Path $destination ('TEMP_appearance_'+[guid]::NewGuid().ToString('N'))
    }
    $ui = [ComsolCli.Terminal]::new($version,$groups)
    $ui.LoadIcon((Join-Path $repo 'assets/hub.ico'))
    $ui.GetType().GetField('windowHint',[Reflection.BindingFlags]'Instance,NonPublic').SetValue($ui,'还原')
    $ui.SetDevices(@(
        [ComsolCli.DeviceInfo]@{Id='local';Name='本机工作站';Online=$true;Detail='3 个 CPU 组'}
        [ComsolCli.DeviceInfo]@{Id='lab1';Name='光子实验室 01';Online=$true;Paired=$true;Controller=$true;Latency='6 ms';Version=$version;Detail='校园直连 · 正在求解 2 项'}
        [ComsolCli.DeviceInfo]@{Id='lab2';Name='光子实验室 02';Online=$true;Paired=$true;Controller=$true;Latency='14 ms';Version=$version;Detail='飞连 · 空闲'}
        [ComsolCli.DeviceInfo]@{Id='lab3';Name='材料工作站';Paired=$true;Controller=$true;Version='v3.2.1'}
        [ComsolCli.DeviceInfo]@{Id='desk';Name='实验室笔记本';Paired=$true;Online=$true;Latency='8 ms';Version=$version;Detail='校园直连'}
    ))
    $models=@('光子晶体_正入射.mph','光子晶体_斜入射.mph','波导_模式分析.mph',
        '薄膜_透射光谱.mph','微环_谐振频率.mph','超表面_偏振扫描.mph','介质光栅_衍射效率.mph')
    $recipes=@('01_波长域通用大表','02_特征频率通用大表','80_共振场图导出','99_求解器历史记录导出')
    function New-GalleryFiles($sizes){
        $day=[datetime]'2026-12-21 10:12'
        foreach($n in $sizes){
            [ComsolCli.CatalogFile]@{Bytes=$n;Modified=$day.ToUniversalTime().Ticks}
            $day=$day.AddMinutes(-157)
        }
    }
    $sources=New-GalleryFiles @(23461323,18237111,14253883,54123340,8932340,21736891,30876432)
    $choices=New-GalleryFiles @(2160,1443,5830,814)
    $null=$ui.ApplyCatalog($models,@(),$recipes,$null,$null,$sources,$sources,$choices,$false)
    $ui.SetSample($groups)
    $ui.SetHostSample('lab1',@(0,1,2),@(73,42,15),0)
    $ui.SetHostSample('lab2',@(0,1),@(6,87),0)
    # Keep the sample clock consistent with the two job estimates in the screenshots.
    $ui.GetType().GetField('workspace',[Reflection.BindingFlags]'Instance,NonPublic').GetValue($ui).sampledAt = '10:35:00'
    Send-DesktopKey Spacebar
    Send-DesktopKey DownArrow
    Send-DesktopKey Spacebar


    $finished = @(
        [ComsolCli.UiJob]@{Dir='d';Name='薄膜_透射光谱';Status='done';Stage='导出完成';When='09:32';Elapsed=298;Detail='output/薄膜_透射光谱'}
        [ComsolCli.UiJob]@{Dir='e';Name='微环_谐振频率';Status='done';Stage='求解完成';When='09:15';Elapsed=570;Detail='solved/微环_谐振频率.mph'}
    )
    $ui.SetJobs(@(
        [ComsolCli.UiJob]@{Dir='a';Name='光子晶体_正入射';Status='running';Group=0;Stage='求解';Pct=68;When='10:21';Elapsed=816;Eta=384;At=[datetime]'2026-12-01 10:35';Detail='波长扫描 · 34 / 50'}
        [ComsolCli.UiJob]@{Dir='b';Name='光子晶体_斜入射';Status='running';Group=2;Stage='求解';Pct=32;When='10:17';Elapsed=1080;Eta=2295;At=[datetime]'2026-12-01 10:35';Detail='波长扫描 · 16 / 50'}
        [ComsolCli.UiJob]@{Dir='c';Name='波导_模式分析';Status='pending';Stage='排队';When='10:05';Detail='等待 CPU 组'}
    ) + $finished)
    $ui.SetDirectories('D:\COMSOL','D:\COMSOL\models','D:\COMSOL\output','D:\COMSOL\recipes')
    $ui.SetDashboard('lab1',@([ComsolCli.UiJob]@{Dir='remote1';Name='超表面_偏振扫描';Stage='求解';Status='running';Pct=43}))
    $ui.SetDashboard('lab2',@([ComsolCli.UiJob]@{Dir='remote2';Name='微环_谐振频率';Stage='导出';Status='running';Pct=89}))
    $type=$ui.GetType().GetNestedType('Window','NonPublic')
    $form=[Activator]::CreateInstance($type,@($ui,[Windows.Forms.Screen]::PrimaryScreen))
    $form.WindowState='Normal'
    $form.ShowInTaskbar=$false
    $form.Opacity=0
    $form.FormBorderStyle='None'
    $type.GetMethod('ScaleFor',[Reflection.BindingFlags]'Instance,NonPublic').Invoke($form,@($Dpi))
    $form.ClientSize=[Drawing.Size]::new($Width,$Height)
    $form.Show()
    $ui.Notify('')
    $ui.SetTeam('{"Device":"local","Solvers":"6.2|6.4","DefaultSolver":"6.4"}')
    if($AppearanceMatrix) {
        $form.Render()
        $flags=[Reflection.BindingFlags]'Instance,NonPublic'
        $popup=$type.GetField('popup',$flags).GetValue($form)
        $popup.Opacity=0
        $popup.FormBorderStyle='None'
        $type.GetMethod('ShowSettings',$flags).Invoke($form,@())
        $settings=$type.GetField('preferences',$flags).GetValue($form)
        $settings.GetType().GetMethod('SelectSection',$flags).Invoke($settings,@(2))
        $style=$settings.Controls.Find('appearanceStyle',$true)[0]
        $mode=$settings.Controls.Find('appearanceMode',$true)[0]
        if (($style.Items -join ',') -cne 'Fluent,E-Ink,Linear' -or $mode.SelectedIndex -ne 0 -or $style.SelectedIndex -ne 0) {throw 'Appearance defaults'}
        $picks=$type.GetField('picks',$flags).GetValue($form)
        $selection=$ui.GetType().GetProperty('Models',$flags).GetValue($ui,$null).Selected() -join ','
        $colors=@{}
        foreach($i in 0,1,2) {
            $style.SelectedIndex=$i
            foreach($j in 1,2) {
                $settings.ActiveControl=$mode
                $mode.SelectedIndex=$j
                [Windows.Forms.Application]::DoEvents()
                $theme=$style.Text+'-'+@('system','light','dark')[$j]
                $path=Join-Path $env:LOCALAPPDATA 'comsol-export/state/appearance.txt'
                if (([IO.File]::ReadAllLines($path) -join '-') -cne $theme) {throw "Save $theme"}
                if ($settings.ActiveControl -ne $mode -or $selection -ne ($ui.GetType().GetProperty('Models',$flags).GetValue($ui,$null).Selected() -join ',')) {throw "Lost focus or selection $theme $($settings.ActiveControl.Name) $selection"}
                if ($picks[0].BackgroundColor -ne $popup.BackColor -or ($form.BackColor.GetBrightness() -lt .5) -ne ($j -eq 2)) {throw "Surface $theme"}
                $colors.Add($form.BackColor.ToArgb(),$theme)
                Save-DesktopFrame "appearance-$theme"
                Save-DesktopFrame "home-$theme"
                $factory=$ui.GetType().GetMethod('CreatePrompt',[Reflection.BindingFlags]'Static,NonPublic')
                $dialog=$factory.Invoke($null,@($form,'解除该设备的团队授权？已有文件将保留。','解除绑定',
                    [Windows.Forms.MessageBoxButtons]::OKCancel,[Windows.Forms.MessageBoxIcon]::Warning,
                    [Windows.Forms.MessageBoxDefaultButton]::Button2))
                try {
                    $dialog.Opacity=0
                    $dialog.FormBorderStyle='None'
                    $dialog.Show()
                    Assert-CenteredActions $dialog ($dialog.Controls | Where-Object {$_ -is [Windows.Forms.Button]})
                    if ($dialog.ActiveControl -ne $dialog.CancelButton -or $dialog.AcceptButton -ne $dialog.CancelButton -or
                        $dialog.CancelButton.DialogResult -ne 'Cancel') {throw "Unsafe default $theme"}
                    Save-DesktopFrame "prompt-$theme"
                } finally { $dialog.Dispose() }
            }
        }
        $long=$factory.Invoke($null,@($form,("长提示测试。`n"*300),'长提示',
            [Windows.Forms.MessageBoxButtons]::YesNo,[Windows.Forms.MessageBoxIcon]::Question,
            [Windows.Forms.MessageBoxDefaultButton]::Button2))
        try {
            $long.Opacity=0
            $long.Show()
            $body=$long.Controls[0]
            if (!$body.VerticalScroll.Visible -or $body.Bottom -gt $long.CancelButton.Top -or
                $long.ActiveControl.DialogResult -ne 'No') {throw 'Long prompt overflow or unsafe default'}
            Assert-CenteredActions $long ($long.Controls | Where-Object {$_ -is [Windows.Forms.Button]})
        } finally { $long.Dispose() }
        $popup.Hide()
        Write-Output 'PASS live appearance matrix, focus, selection and saved preference'
    }
    Save-DesktopFrame create
    Send-DesktopKey P
    Save-DesktopFrame progress
    Send-DesktopKey H
    $null = $ui.Next(0)
    $ui.SetHistory($finished)
    Save-DesktopFrame history
    Send-DesktopKey H
    Send-DesktopKey G
    $null = $ui.Next(0)
    $ui.SetArchive(@('光子晶体_参考结构.mph','薄膜_透射光谱.mph','微环_谐振频率.mph','介质光栅_周期扫描.mph'))
    Save-DesktopFrame archive
    $ui.SetUpdates($true,$true,$true,'meaning-infinite/COMSOL-Hub','','已是最新版本',$false,$false)
    $popup=$type.GetField('popup','Instance,NonPublic').GetValue($form)
    $popup.Opacity=0
    $popup.FormBorderStyle='None'
    $type.GetMethod('ShowSettings',[Reflection.BindingFlags]'Instance,NonPublic').Invoke($form,@())
    Save-DesktopFrame settings
    $preferences=$type.GetField('preferences','Instance,NonPublic').GetValue($form)
    $preferences.OpenFolders()
    Save-DesktopFrame folders
    $preferences.GetType().GetMethod('SelectSection',[Reflection.BindingFlags]'Instance,NonPublic').Invoke($preferences,@(2))
    Save-DesktopFrame updates
    $preferences.OpenChanges()
    Save-DesktopFrame changes
    $log=$preferences.Controls.Find('changeLog',$true)[0]
    $bar=$log.Controls | Where-Object {$_ -is [Windows.Forms.VScrollBar]}
    $bar.Value=[Math]::Max(0,$bar.Maximum-$bar.LargeChange+1)
    Save-DesktopFrame phases
    $preferences.GetType().GetMethod('SelectSection',[Reflection.BindingFlags]'Instance,NonPublic').Invoke($preferences,@(5))
    Save-DesktopFrame thanks
    $dialog=$preferences.GetType().GetField('pages','Instance,NonPublic').GetValue($preferences)[5].Controls[0]
    foreach($amount in '￥5.00','￥9.90','￥19.90','￥50.00','自定义') {
        ($dialog.Controls | Where-Object Text -eq $amount).PerformClick()
        $code=$dialog.Controls | Where-Object {$_ -is [Windows.Forms.PictureBox]}
        if ($code.AccessibleName -ne ($amount+' 支付宝收款码')) { throw 'Donation selection' }
        Save-DesktopFrame ('donation-'+$amount)
    }
    $preferences.OpenKeys()
    Save-DesktopFrame keys
    $popup.Close()
    $feedback=$ui.GetType().GetNestedType('FeedbackDialog','NonPublic')
    $dialog=[Activator]::CreateInstance($feedback,@($version,[single]($Dpi/96)))
    $dialog.Opacity=0
    $dialog.FormBorderStyle='None'
    $dialog.Show()
    $feedback.GetField('tags','Instance,NonPublic').GetValue($dialog)[2].PerformClick()
    Assert-CenteredActions $dialog @('copyText','launch','submit' | ForEach-Object {
        $feedback.GetField($_,'Instance,NonPublic').GetValue($dialog)
    })
    Save-DesktopFrame feedback
    $dialog.Dispose()

    if (!$ui.SwitchDevice('lab1')) { throw 'Missing sample device' }
    $ui.SetFileTransfer($true)
    $ui.SetJobs($finished)
    $ui.SetTransferState('lab1',7,'ready','',-1,0,$false,'')
    $type.GetMethod('Navigate',[Reflection.BindingFlags]'Instance,NonPublic').Invoke($form,@(2))
    $page=$type.GetField('transfers',[Reflection.BindingFlags]'Instance,NonPublic').GetValue($form)
    $flags=[Reflection.BindingFlags]'Instance,NonPublic'
    $left=$page.GetType().GetField('left',$flags).GetValue($page)
    $right=$page.GetType().GetField('right',$flags).GetValue($page)
    $ui.SetDiskAccess('lab1',7)
    $page.Sync()
    $null=$ui.Next(0)
    $ui.Notify('')
    $ui.SetDiskList('lab1','',@([ComsolCli.DiskItem]@{Name='D:\';Directory=$true}),'')
    $page.Sync()
    $right.Go('D:\',0)
    $null=$ui.Next(0)
    $ui.Notify('')
    $ui.SetDiskList('lab1','D:\',@(
        [ComsolCli.DiskItem]@{Name='models';Directory=$true}
        [ComsolCli.DiskItem]@{Name='output';Directory=$true}
        [ComsolCli.DiskItem]@{Name='recipes';Directory=$true}
        [ComsolCli.DiskItem]@{Name='波导模型.mph';Size=182657200;UtcTicks=([datetime]'2026-12-20').Ticks}
        [ComsolCli.DiskItem]@{Name='光谱数据.csv';Size=365647;UtcTicks=([datetime]'2026-12-20').Ticks}
    ),'')
    $page.Sync()
    $left.Edit()
    $null=$page.GetType().GetMethod('HandleShortcut',$flags).Invoke($page,@([Windows.Forms.Keys]'Control,T'))
    $left.Go((Join-Path $repo 'recipes'),0)
    1..10 | ForEach-Object { Start-Sleep -Milliseconds 30; [Windows.Forms.Application]::DoEvents() }
    $page.GetType().GetField('local',$flags).GetValue($page).Items[0].Selected=$true
    $page.GetType().GetField('send',$flags).GetValue($page).PerformClick()
    $null=$ui.Next(0)
    $ui.Notify('')
    $ui.SetTransferState('lab1',7,'busy','发送  ·  56 MB / 100 MB  ·  15.28 MB/s  ·  剩余 3 s',56,0,$false,'',15280000)
    $page.Sync()
    Save-DesktopFrame files
    $page.GetType().GetField('expand',$flags).GetValue($page).PerformClick()
    Save-DesktopFrame transfers
    $ui.SetTransferState('lab1',7,'ready','',-1,1,$false,'已取消')
    $page.Sync()
    Send-DesktopKey D -Ctrl
    Send-DesktopKey DownArrow
    $ui.SetInspector('lab2','ready',@('进入远程工作区','单独发送模型','Agent 权限','网络线路','断开连接'),
        @('Agent    查看模型、配方与进度    开','Agent    提交计算    关','Agent    取回结果    开','Agent    读取结果表格    开','Agent    更新此计算端中台    关','返回'),
        @('校园  ·  已连接 · 返回概览','校园  ·  更换本机接收地址','校园  ·  复制接收地址','飞连 / 组网  ·  粘贴线路并连接'))
    Save-DesktopFrame devices
    $saveName=$type.GetField('saveDeviceName',$flags).GetValue($form)
    if ($saveName.Visible) {throw 'Unexpected rename action in device inspector'}
    $adapters=@('无线 Wi-Fi · WLAN    192.168.1.2','Tailscale 组网    100.64.0.1')
    $ui.SetInspector('lab2','routeAddress',$adapters,@(),@())
    Save-DesktopFrame adapters
    $adapter=$type.GetField('options',$flags).GetValue($form).Controls | Where-Object Text -EQ $adapters[1]
    $adapter.PerformClick()
    $apply=$ui.Next(0)
    if ($apply.Kind -ne 'Manage' -or $apply.Policy -ne 'inline' -or $apply.DeviceId -ne 'lab2' -or
        $apply.JobDir -ne 'routeAddress' -or $apply.Groups[0] -ne 1 -or $apply.Name -cne $adapters[1]) {throw 'Single click must apply only the selected adapter'}
    $ui.Notify('')
    $ui.SetInspector('lab2','ready',@('进入远程工作区'),@(),@())
    Send-DesktopKey R
    Save-DesktopFrame rename
    if (!$saveName.Visible -or $saveName.Text -ne '保存名称') {throw 'Missing rename action'}
    Send-DesktopKey Escape
    Send-DesktopKey F4
    $null = $ui.Next(0)
    $ui.Notify('')
    $ui.SetLink(1,'校园直连','选择当前设备使用的网络线路',@('校园  ·  已连接 · 返回概览',
        '校园  ·  更换本机接收地址','校园  ·  复制接收地址','飞连 / 组网  ·  粘贴线路并连接'),@(),-1,$true,'routes')
    Save-DesktopFrame routes
    $ui.SetLink(2,'Agent 权限','仅开放已开启的操作。远程操作还需计算端授权。',@(
        'Agent    查看模型、配方与进度    开','Agent    提交计算    关','Agent    取回结果    开',
        'Agent    读取结果表格    开','Agent    更新此计算端中台    关','返回'),@(),-1,$true,'policy')
    Save-DesktopFrame permissions
    $ui.SetLink(3,'接收文件','核对文件清单',@('拒绝接收','选择接收目录'),@('透射光谱.csv','谐振场分布.png'),-1,$true,'review')
    Save-DesktopFrame transfer
    $ui.SetManagedDevice('draft')
    $ui.SetLink(4,'选择网卡','邀请有效期为 3 分钟。',@('无线 Wi-Fi · WLAN    192.168.1.2','Tailscale 组网    100.64.0.1'),@(),-1,$false,'address')
    Save-DesktopFrame pairing
    if ($AppearanceMatrix) {
        $ui.GetType().GetMethod('OpenDevices',$flags).Invoke($ui,@('lab3'))
        $message="本机控制端  /  远端计算端    /    自动选路`n组网目标 192.168.42.77:55555`nWindows 首选 WLAN · Hub 自动。目标与本机 Wi-Fi 同网段，校外请核对路由和计算端地址。`nTCP 超时，请核对网络访问范围、计算端监听和防火墙。 (10060) 正在重试。"
        $ui.SetInspector('lab3','waiting',@('停止连接','网络线路'),@(),
            @('校园  ·  仅用校园网（清除组网线路）','飞连 / 组网  ·  粘贴线路并连接','飞连 / 组网  ·  更换出站网卡'),$message)
        $form.Render()
        $options=$type.GetField('options',$flags).GetValue($form)
        foreach ($i in 0,1,2) {
            $style.SelectedIndex=$i
            foreach ($j in 1,2) {
                $mode.SelectedIndex=$j
                $theme=$style.Text+'-'+@('system','light','dark')[$j]
                Save-DesktopFrame "vpn-$theme"
                $info=$options.Controls | Where-Object Text -eq $message
                if (!$info.Visible -or $info.Bottom -gt $options.Controls[2].Top -or
                    ($info.ForeColor.GetBrightness() -gt $options.BackColor.GetBrightness()) -ne ($j -eq 2)) {
                    throw "VPN status layout or color $theme"
                }
            }
        }
        Write-Output 'PASS VPN desktop appearance matrix'
        $sample=@{
            Device=$ui.ActiveDeviceId;Title='光子器件与集成光学研究组';Online=$true
            Devices=@(@{Id='worker';Name='计算端 A';Online=$true})
            View=@{Name='光子器件与集成光学研究组';Center=$true;Admin=$true;CanBind=$true;Me='owner'
                OwnerId='owner';CenterAccess=@{Member='owner';Mask=7;Agent=31}
                Members=@(@{Id='owner';Name='林晓';Role='管理员';Enabled=$true},
                    @{Id='user';Name='陈思远';Role='成员';Enabled=$true},
                    @{Id='guest';Name='王雨';Role='成员';Enabled=$false})
                Stats=@(@{Id='user';Count=28;Hours=36.8;Cores=588.8;Started=26;Done=24;Failed=1;WaitMinutes=52})
                Access=@(@{Pair='pair';Target='worker';Host='计算端 A';Name='实验室电脑';Member='user';Mask=7;Agent=5;Version=2})
            }
        }
        $ui.SetTeam(($sample|ConvertTo-Json -Depth 7 -Compress))
        $type.GetMethod('Navigate',$flags).Invoke($form,@(8))
        $tabs=$type.GetField('tabsTeam',$flags).GetValue($form)
        $grid=$type.GetField('tg',$flags).GetValue($form)
        foreach($i in 0,1,2){
            $style.SelectedIndex=$i
            foreach($j in 1,2){
                $mode.SelectedIndex=$j
                $theme=$style.Text+'-'+@('system','light','dark')[$j]
                foreach($tab in '成员用量','权限管理','团队概览'){
                    $button=$tabs.Controls | Where-Object Text -eq $tab
                    $button.PerformClick()
                    Assert-BoardTab $grid $tab
                    Save-DesktopFrame "team-$tab-$theme"
                }
            }
        }
        Write-Output 'PASS team usage, access and empty states across six themes'
        foreach ($i in 0,1,2) {
            $style.SelectedIndex=$i
            foreach ($j in 1,2) {
                $mode.SelectedIndex=$j
                $theme=$style.Text+'-'+@('system','light','dark')[$j]
                $guideCheck=@{Ok=$false}
                $timer=[Windows.Forms.Timer]::new();$timer.Interval=180
                $timer.add_Tick({
                    $dialog=[Windows.Forms.Application]::OpenForms | Where-Object Text -EQ '团队模式 · 连接指南' | Select-Object -First 1
                    if (!$dialog) {return}
                    $timer.Stop()
                    try {
                        $item=$dialog.Controls[0].Controls | Where-Object Text -EQ '添加线路'
                        $item.PerformClick()
                        $dialog.Refresh()
                        $body=$dialog.Controls[1]
                        $guideCheck.Ok=$item.Selected -and @($body.Controls | Where-Object Name -EQ "guideAction").Count -eq 12 -and
                            (($body.Controls[0].ForeColor.GetBrightness() -gt $body.BackColor.GetBrightness()) -eq ($j -eq 2))
                        $shot=[Drawing.Bitmap]::new($dialog.Width,$dialog.Height)
                        try {
                            $dialog.DrawToBitmap($shot,[Drawing.Rectangle]::new(0,0,$dialog.Width,$dialog.Height))
                            $shot.Save((Join-Path $destination "guide-$theme.png"),[Drawing.Imaging.ImageFormat]::Png)
                        } finally {$shot.Dispose()}
                    } finally {$dialog.DialogResult='Cancel'}
                })
                $timer.Start()
                try {$type.GetMethod('ShowTeamGuide',$flags).Invoke($form,@())} finally {$timer.Dispose()}
                if (!$guideCheck.Ok) {throw "Guide theme or selection $theme"}
            }
        }
        Write-Output 'PASS team guide appearance matrix'
    }
} finally {
    if($form){$form.Dispose()}
    if ($ui) { $ui.Dispose() }
    if ($AppearanceMatrix) { $env:LOCALAPPDATA=$savedLocal }
}
