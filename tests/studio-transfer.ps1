#requires -Version 5.1
param([string]$Gallery)
$ErrorActionPreference='Stop'
Push-Location (Split-Path -Parent $PSScriptRoot)
$folder=Join-Path ([IO.Path]::GetTempPath()) ('TEMP_transfer_'+[guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($folder)
try {
. ./driver/CpuPlacement.ps1
Add-Type -AssemblyName System.Drawing
Import-CliRuntime -Desktop
$ui=[ComsolCli.Terminal]::new('v1',[ComsolCli.CpuGroup[]]@([ComsolCli.CpuGroup]@{Count=1}))
$ui.TransferFolder=$folder
$flags=[Reflection.BindingFlags]'Instance,NonPublic'
function Field($name){$page.GetType().GetField($name,$flags).GetValue($page)}
function Open-Transfer {
    $script:page=[Activator]::CreateInstance([ComsolCli.Terminal].GetNestedType('TransferPage','NonPublic'),[object[]]@($ui,[Action]{}))
    $page.Size=[Drawing.Size]::new(980,550)
    $page.CreateControl()
    $page.Sync()
    $script:left=Field 'left'
    $script:right=Field 'right'
}
function Invoke-Shortcut([Windows.Forms.Keys]$key){
    if(!$page.GetType().GetMethod('HandleShortcut',$flags).Invoke($page,[object[]]@($key))){throw "shortcut $key"}
}
function Wait-Folder {
    $limit=[DateTime]::UtcNow.AddSeconds(10)
    while(Field 'reading'){
        if([DateTime]::UtcNow -gt $limit){throw 'read timeout'}
        Start-Sleep -Milliseconds 20
        [Windows.Forms.Application]::DoEvents()
    }
    $page.Sync()
}
function Reply-Folder([string]$location,[string]$failure='') {
    $cmd=$ui.Next(100)
    if($cmd.Kind -ne 'DiskList' -or $cmd.DeviceId -ne 'legacy' -or $cmd.JobDir -ne $location){throw "list $location $($cmd.Kind) $($cmd.JobDir)"}
    $ui.Notify('')
    $entry=if(!$location){@{Name='D:\';Directory=$true}}else{@{Name='双端测试.txt';Size=1024}}
    $ui.SetDiskList('legacy',$location,[ComsolCli.DiskItem[]]@([ComsolCli.DiskItem]$entry),$failure)
    $page.Sync()
}
$ui.SetDevices([ComsolCli.DeviceInfo[]]@([ComsolCli.DeviceInfo]@{Id='local';Online=$true},[ComsolCli.DeviceInfo]@{Id='legacy';Online=$true;Controller=$true;Paired=$true}))
$null=$ui.SwitchDevice('legacy')
$ui.SetFileTransfer($true)
$ui.SetTransferState('legacy',7,'ready','',-1,0,$false,'')
Open-Transfer
if((Field 'send').Enabled -or (Field 'results').Items.Count){throw 'default access'}
$ui.SetDiskAccess('legacy',7)
$page.Sync()
Reply-Folder ''
$driver=Join-Path $PWD 'driver'
$left.Edit()
$left.Address.Text=$driver
Invoke-Shortcut 'F5'
Wait-Folder
Invoke-Shortcut 'Control,T'
Wait-Folder
if($left.Address.Text -ne '磁盘'){throw 'new tab'}
Invoke-Shortcut 'Control,W'
Wait-Folder
if($left.Address.Text -ne $driver){throw 'restore tab'}
Invoke-Shortcut 'Alt,Up'
Wait-Folder
if($left.Address.Text -ne $PWD.Path){throw 'parent'}
Invoke-Shortcut 'Alt,Left'
Wait-Folder
if($left.Address.Text -ne $driver){throw 'back'}
$crumbs=$left.GetType().GetField('crumbs',$flags).GetValue($left)
$button=$crumbs.Controls | Where-Object AccessibleName -eq $PWD.Path
if(!$button){throw 'breadcrumb'}
$button.PerformClick()
Wait-Folder
if($left.Address.Text -ne $PWD.Path){throw 'breadcrumb navigation'}
$left.Go($driver,0)
Wait-Folder
$right.Go('D:\',0)
Reply-Folder 'D:\'
# Select a second worker in the normal transfer page. A stale reply must not
# make the wrong directory selectable, and targets outside the scope stay hidden.
$items=[ComsolCli.DeviceInfo[]]@(
    [ComsolCli.DeviceInfo]@{Id='local';Online=$true},
    [ComsolCli.DeviceInfo]@{Id='legacy';Name='计算端 A';Online=$true;Controller=$true;Paired=$true;FileScope='personal';DiskAccess=5;FolderCopy=$true},
    [ComsolCli.DeviceInfo]@{Id='second';Name='计算端 B';Online=$true;Controller=$true;Paired=$true;FileScope='personal';DiskAccess=3;FolderCopy=$true},
    [ComsolCli.DeviceInfo]@{Id='other';Name='其他团队';Online=$true;Controller=$true;Paired=$true;FileScope='team/member';DiskAccess=7;FolderCopy=$true})
$ui.SetDevices($items)
$page.Sync()
(Field 'results').Items[0].Selected=$true
(Field 'selection').Paused=$true
$forward=Field 'forward'
if(!$forward.Enabled){throw 'no peer transfer action'}
$picker=@{Ticks=0;Ok=$false}
$timer=[Windows.Forms.Timer]::new();$timer.Interval=100
$timer.add_Tick({
    $dialog=[Windows.Forms.Application]::OpenForms|Where-Object Text -eq '复制到计算端'|Select-Object -First 1
    if(!$dialog){return}
    try {
        $picker.Ticks++
        if ($picker.Ticks -gt 60){throw 'target picker timeout'}
        $combo=$dialog.Controls|Where-Object AccessibleName -eq '目标计算端'
        $choices=$dialog.Controls|Where-Object AccessibleName -eq '目标子目录'
        if($combo.Items.Count -ne 1 -or $combo.SelectedItem -ne '计算端 B'){throw 'unfiltered targets'}
        $message=$ui.Next(0)
        if ($message) {
            if($message.Kind -ne 'PeerBrowse' -or $message.PeerId -ne 'second'){throw 'browse command'}
            $ui.Notify('')
            $ui.SetPeerFolders('expired',$null,'wrong response')
            $row=if (!$message.Name) {"E:\`t-1`t0"}else{"下一层`t-1`t0"}
            $ui.SetPeerFolders($message.BrowseToken,[string[]]@($row),'')
        } elseif($dialog.AcceptButton.Enabled){
            if($Gallery){
                $img=[Drawing.Bitmap]::new($dialog.Width,$dialog.Height)
                $dialog.DrawToBitmap($img,[Drawing.Rectangle]::new(0,0,$dialog.Width,$dialog.Height))
                $img.Save((Join-Path $Gallery 'TEMP_peer_picker.png'));$img.Dispose()
            }
            $timer.Stop();$picker.Ok=$true;$dialog.AcceptButton.PerformClick()
        } elseif($choices.Items.Count){
            $choices.SelectedIndex=0
            [Windows.Forms.Control].GetMethod('OnDoubleClick',$flags).Invoke($choices,@([EventArgs]::Empty))
        }
    } catch {$picker.Failure=$_.Exception.Message;$timer.Stop();$dialog.DialogResult='Cancel'}
})
$timer.Start();$forward.PerformClick();$timer.Dispose()
if(!$picker.Ok){throw "target dialog $($picker.Failure)"}
$pending=(Field 'history').Items[0].Tag
if($pending.Command.Kind -ne 'PeerCopy' -or $pending.Command.JobDir -ne 'D:\双端测试.txt' -or $pending.Command.Name -ne 'E:\' -or $pending.Command.PeerId -ne 'second'){throw 'wrong peer command'}
if($Gallery){
    $img=[Drawing.Bitmap]::new($page.Width,$page.Height)
    $page.DrawToBitmap($img,[Drawing.Rectangle]::new(0,0,$page.Width,$page.Height))
    $img.Save((Join-Path $Gallery 'TEMP_peer_transfer.png'));$img.Dispose()
}
$remove=$page.GetType().GetMethod('Remove',$flags)
$remove.Invoke($page,[object[]]@($pending));$remove.Invoke($page,[object[]]@($pending))
(Field 'selection').Paused=$false
$left.Go($PWD.Path,0)
Wait-Folder
$directory=(Field 'local').Items | Where-Object Text -eq 'driver'
$directory.Selected=$true
if(!(Field 'send').Enabled){throw 'folder selection'}
$activeField=$page.GetType().GetField('active',$flags)
$activeField.SetValue($page,$left)
Invoke-Shortcut 'Control,C'
$activeField.SetValue($page,$right)
(Field 'selection').Paused=$true
Invoke-Shortcut 'Control,V'
(Field 'selection').Paused=$false
$queued=(Field 'history').Items[0].Tag
if($queued.Command.Policy -ne 'folder' -or $queued.Command.Name -ne $driver){throw 'folder queue'}
$remove=$page.GetType().GetMethod('Remove',$flags)
$remove.Invoke($page,[object[]]@($queued))
$remove.Invoke($page,[object[]]@($queued))
$activeField.SetValue($page,$left)
Invoke-Shortcut 'Control,X'
$activeField.SetValue($page,$right)
(Field 'selection').Paused=$true
Invoke-Shortcut 'Control,V'
$queued=(Field 'history').Items[0].Tag
if($queued.Command.Policy -ne 'cut' -or (Field 'clipboard').Count -ne 0){throw 'one-shot cut clipboard'}
$remove.Invoke($page,[object[]]@($queued))
$remove.Invoke($page,[object[]]@($queued))
(Field 'selection').Paused=$false
$left.Go($driver,0)
Wait-Folder
$right.Go('D:\missing',0)
Reply-Folder 'D:\missing' '目录不存在'
if($right.Current.Location -ne 'D:\'){throw 'failed path'}
$right.Edit()
Invoke-Shortcut 'Control,T'
Reply-Folder ''
$page.Dispose()
Open-Transfer
Reply-Folder ''
Wait-Folder
if($right.Group.Count -ne 2 -or $left.Current.Location -ne $driver){throw 'restore tabs'}
$right.Edit()
Invoke-Shortcut 'Control,W'
Reply-Folder 'D:\'
((Field 'local').Items|Where-Object Text -eq 'StudioTransfer.cs').Selected=$true
if(!(Field 'send').Enabled){throw 'upload selection'}
(Field 'send').PerformClick()
$cmd=$ui.Next(100)
if($cmd.Kind -ne 'DiskPut' -or $cmd.JobDir -ne 'D:\' -or $cmd.Name -ne (Join-Path $driver 'StudioTransfer.cs')){throw 'upload'}
$ui.Notify('')
$ui.SetTransferState('legacy',7,'busy','发送  示例.mph  ·  55 MB / 100 MB  ·  12.34 MB/s  ·  剩余 4 s',55,0,$false,'',12340000)
$page.Sync()
if((Field 'rate').Text -ne ((12.34).ToString('0.00')+' MB/s')){throw 'rate'}
if(!(Field 'progress').Parent -or (Field 'progress').Value -ne 55){throw 'progress'}
(Field 'results').Items[0].Selected=$true
(Field 'pause').PerformClick()
(Field 'send').PerformClick()
(Field 'expand').PerformClick()
if((Field 'history').Items.Count -ne 2 -or !(Field 'history').Visible){throw 'queue'}
(Field 'send').PerformClick()
$remove=$page.GetType().GetMethod('Remove',$flags)
$entry=(Field 'history').Items[0]
$remove.Invoke($page,[object[]]@($entry.Tag))
if($entry.SubItems[1].Text -ne '已取消'){throw 'cancel waiting'}
$remove.Invoke($page,[object[]]@($entry.Tag))
if((Field 'history').Items.Count -ne 2){throw 'remove history'}
$ui.SetTransferState('legacy',7,'ready','',-1,1,$true,'已保存到计算端：D:\StudioTransfer (1).cs')
$page.Sync()
Reply-Folder 'D:\'
if((Field 'history').Items[1].SubItems[4].Text -ne 'D:\StudioTransfer (1).cs'){throw 'saved path'}
if($ui.Next(0)){throw 'paused'}
(Field 'pause').PerformClick()
$cmd=$ui.Next(100)
if($cmd.Kind -ne 'DiskGet' -or $cmd.JobDir -ne 'D:\双端测试.txt' -or $cmd.Name -ne $driver){throw 'download'}
$ui.Notify('')
$ui.SetTransferState('legacy',7,'ready','',-1,2,$true,'完成')
$page.Sync()
Wait-Folder
if(!(Field 'history').Items[0].SubItems[5].Text){throw 'completion time'}
((Field 'local').Items|Where-Object Text -eq 'StudioTransfer.cs').Selected=$true
((Field 'local').Items|Where-Object Text -eq 'ConsoleUi.cs').Selected=$true
(Field 'send').PerformClick()
if((Field 'history').Items.Count -ne 4 -or !$page.NeedsSync){throw 'multiple files'}
$first=$ui.Next(100)
$page.Visible=$false
$ui.Notify('')
$ui.SetTransferState('legacy',7,'ready','',-1,3,$false,'同名文件')
$page.Sync()
$second=$ui.Next(100)
if($second.Kind -ne 'DiskPut' -or $second.Name -eq $first.Name -or $second.DeviceId -ne 'legacy'){throw 'background queue'}
$null=$ui.SwitchDevice('local')
if($page.NeedsSync){throw 'cross device dispatch'}
$page.Visible=$true
$page.Sync()
if((Field 'history').Items.Count -or (Field 'results').Items.Count){throw 'cross device history'}
$null=$ui.SwitchDevice('legacy')
$ui.SetDiskAccess('legacy',0)
$page.Sync()
if((Field 'send').Enabled -or (Field 'results').Items.Count){throw 'revoked'}
$page.Dispose()
Open-Transfer
Wait-Folder
if((Field 'history').Items.Count -ne 3 -or $page.NeedsSync){throw 'only completed transfers should be restored'}
foreach($row in (Field 'history').Items){if($row.Tag.Command -or $row.Tag.Waiting){throw 'history replay'}}
$page.Dispose()
[IO.File]::WriteAllLines((Join-Path $folder 'transfer-legacy.txt'),[string[]]@($driver,(Join-Path $driver 'StudioTransfer.cs'),'old job'))
Open-Transfer
Wait-Folder
if($left.Current.Location -ne $driver -or (Field 'local').SelectedItems[0].Text -ne 'StudioTransfer.cs'){throw 'legacy migration'}
1..18 | ForEach-Object { $left.AddTab() }
Wait-Folder
$strip=$left.GetType().GetField('tabs',$flags).GetValue($left)
foreach($i in 0,17,3,18,0) {
    $overflow=$strip.Controls | Where-Object AccessibleName -eq '所有标签页'
    if(!$overflow){throw 'missing overflow'}
    $overflow.PerformClick()
    $menu=$left.GetType().GetField('dropdown',$flags).GetValue($left)
    if(!$menu.Visible -or $menu.Items.Count -ne 19){throw 'all tabs'}
    $menu.Items[$i].PerformClick()
    $menu.Close()
    [Windows.Forms.Application]::DoEvents()
    Wait-Folder
    if(!$menu.IsDisposed -or $left.Group.Index -ne $i){throw "menu selection $i"}
}
$list=Field 'local'
$click=[Windows.Forms.ListView].GetMethod('OnColumnClick',$flags)
foreach($col in 1,2) {
    foreach($descending in $false,$true) {
        $click.Invoke($list,@([Windows.Forms.ColumnClickEventArgs]::new($col)))
        $values=@(foreach($item in $list.Items) {
            if(!$item.Tag.Folder) {if($col -eq 1){$item.Tag.Size}else{$item.Tag.Modified.Ticks}}
        })
        if($values.Count -lt 2 -or ($values -join ',') -ne (($values | Sort-Object -Descending:$descending) -join ',')) {
            throw "File sort $col $descending"
        }
        if($list.SelectedItems[0].Text -ne 'StudioTransfer.cs'){ throw 'Sort lost selection' }
    }
}
'PASS size and time sorting preserves selection'
$lines=[Windows.Forms.SystemInformation]::MouseWheelScrollLines
if($lines -ge 1 -and $lines -le 6) {
    $wheel=$list.GetType().GetMethod('WndProc',$flags)
    $appearance=$ui.GetType().GetNestedType('Appearance','NonPublic')
    $animation=$appearance.GetProperty('Motion',[Reflection.BindingFlags]'Static,NonPublic')
    $originalMotion=$animation.GetValue($null)
    try {
        $animation.SetValue($null,$false)
        $list.TopItem=$list.Items[0]
        $instant=[Windows.Forms.Message]::Create($list.Handle,0x20a,[IntPtr](-120 * 65536),[IntPtr]::Zero)
        $wheel.Invoke($list,[object[]]@($instant))
        if($list.TopItem.Index -ne $lines -or $list.PixelOffset -ne 0){throw 'Reduced motion failed to scroll immediately'}
        $list.TopItem=$list.Items[0]
        $animation.SetValue($null,$true)
        foreach($delta in -30,-30,-30,-30) {
            $message=[Windows.Forms.Message]::Create($list.Handle,0x20a,[IntPtr]($delta * 65536),[IntPtr]::Zero)
            $wheel.Invoke($list,[object[]]@($message))
        }
        $motion=$list.GetType().GetField('motion',$flags).GetValue($list)
        $bounds=$list.Bounds
        $motion.Step()
        if ($list.Bounds -ne $bounds -or $list.PixelOffset -le 0 -or $list.PixelOffset -ge $list.GetItemRect(0).Height) {throw 'wheel moved the control or skipped fractional movement'}
        $origin=$list.GetItemRect($list.TopItem.Index).Top
        $previous=0
        1..25 | ForEach-Object {
            $motion.Step()
            $first=$list.TopItem.Index
            $rect=$list.GetItemRect($first)
            $pixel=$first*$rect.Height+$list.PixelOffset
            if($pixel -lt $previous -or $list.Bounds -ne $bounds -or $rect.Top -ne $origin){throw 'scroll jitter or header movement'}
            $previous=$pixel
        }
        if ($list.TopItem.Index -ne $lines) { throw "wheel moved $($list.TopItem.Index) instead of $lines" }
        foreach($delta in 120,-120) {
            $message=[Windows.Forms.Message]::Create($list.Handle,0x20a,[IntPtr]($delta * 65536),[IntPtr]::Zero)
            $wheel.Invoke($list,[object[]]@($message))
            $startRow=$list.TopItem.Index
            $last=$previous
            foreach($frame in 1..25) {
                $motion.Step()
                $rect=$list.GetItemRect($list.TopItem.Index)
                $pixel=$list.TopItem.Index*$rect.Height+$list.PixelOffset
                if(($pixel-$last)*$delta -gt 0 -or $rect.Top -ne $origin){throw 'Reverse wheel jitter'}
                if($frame -le 3 -and $list.TopItem.Index -ne $startRow){throw 'Native list moved during animation'}
                $last=$pixel
            }
            $previous=$last
        }
    } finally { $animation.SetValue($null,$originalMotion) }
    'PASS instant and animated wheel use the system line count'
}
if($list.ContextMenuStrip.Items.Count -ne 6){throw 'file menu'}
if((Field 'results').ContextMenuStrip.Items.Count -ne 7 -or '复制到计算端…' -notin (Field 'results').ContextMenuStrip.Items.Text){throw 'peer menu'}
$scope=('a'*32)+'/'+('b'*32)
$items[1].FileScope=$items[2].FileScope=$scope
$items[1].DiskAccess=7
$ui.SetDevices($items)
$ui.SetDiskAccess('legacy',7)
$page.Sync()
Wait-Folder
$cmd=$ui.Next(200)
if($cmd.Kind -ne 'DiskList' -or $cmd.JobDir -ne '' -or (Field 'history').Items.Count){throw 'team session isolation'}
$ui.Notify('')
$ui.SetDiskRows('legacy','',[string[]]@("T:\`t-1`t0","J:\`t-1`t0"),'')
$page.Sync()
$teamRows=(Field 'results').Items
if($teamRows.Count -ne 2 -or !($teamRows.Text -like '*我的传输文件*') -or !($teamRows.Text -like '*只读*')){throw 'team volumes'}
$right.Go('J:\',0)
Reply-Folder 'J:\'
if((Field 'results').Items.Count -ne 1 -or (Field 'send').Enabled){throw 'job root is not an upload target'}
$items[1].FileScope=('a'*32)+'/'+('c'*32)
$ui.SetDevices($items)
$page.Sync()
if((Field 'results').Items.Count -or $right.Current.Location -ne '磁盘'){throw 'files left visible after member change'}
Wait-Folder
'PASS scoped team tabs, readonly job drives, identity change'
'STUDIO TRANSFER PASS'
} finally {
    if($page){$page.Dispose()}
    foreach($id in 'local','legacy'){ [IO.File]::Delete((Join-Path $folder "transfer-$id.txt")) }
    foreach($member in 'b','c'){
        [IO.File]::Delete((Join-Path $folder ('transfer-legacy-'+('a'*32)+'-'+($member*32)+'.txt')))
    }
    [IO.Directory]::Delete($folder)
    Pop-Location
}
