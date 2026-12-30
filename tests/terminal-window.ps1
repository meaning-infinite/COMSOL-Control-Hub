#requires -Version 5.1
# The same renderer used by the interactive window. No visible forms, installs or models.
$ErrorActionPreference='Stop'
$repo = Split-Path -Parent $PSScriptRoot
. (Join-Path $repo 'driver/CpuPlacement.ps1')
Add-Type -AssemblyName System.Drawing
Import-CliRuntime -Desktop
[Windows.Forms.Application]::SetUnhandledExceptionMode("ThrowException")

$groups = @([ComsolCli.CpuGroup]@{Id=0;Count=64;Idle=63},[ComsolCli.CpuGroup]@{Id=1;Count=24;Idle=22},
            [ComsolCli.CpuGroup]@{Id=2;Count=64;Idle=61})
$ui = [ComsolCli.Terminal]::new('v9.8.7',$groups)
function Lines([int]$cols,[int]$rows) { $ui.Frame($cols,$rows) -replace '\x1b\[[0-9;]+m','' }
try {
    $ico = Join-Path $repo 'assets/hub.ico'
    $ui.LoadIcon($ico)
    $iconStream = [IO.File]::Open($ico,'Open','Read','None')
    $iconStream.Dispose()
    foreach ($pixel in 16,20,24,32,40,48,64) {
        $icon = [Drawing.Icon]::new($ico,$pixel,$pixel)
        try { if ($icon.Width -ne $pixel -or $icon.Height -ne $pixel) { throw "No $pixel px taskbar icon" } }
        finally {
            $preview=$icon.ToBitmap()
            try {
                $center=$preview.GetPixel($pixel/2,$pixel/2)
                if($center.R -lt 225 -or $center.G -lt 140 -or $center.B -gt 95){throw "Invalid $pixel px Hub cell"}
            } finally {$preview.Dispose();$icon.Dispose()}
        }
    }
    Write-Output 'PASS small and large taskbar icons load without retaining a file lock'
    $ui.SetSample($groups)
    $ui.SetCatalog(@('L.mph'),@(),@('配方'))
    foreach ($rows in 12,15,18,21,24,32,50) {
        $view = @(Lines 112 $rows)
        $cpu = @(0..($rows-1) | Where-Object { $view[$_] -match 'CPU 组' })
        $footer = @(0..($rows-1) | Where-Object { $view[$_] -match 'F2 +设置' })
        if ($cpu.Count -ne 1 -or $footer.Count -ne 1 -or $cpu[0] -ne ($rows - 4 - [int]($rows -ge 21)) -or
            ($footer[0] - $cpu[0]) -notin @(2,3)) { throw "CPU is not pinned at $rows rows" }
    }
    Write-Output 'PASS CPU footer pinned at seven heights even with one model'
    $names = @(1..300 | ForEach-Object { "ITO_LN_ITO_20261215_长文件名_反向扫描_波长_$_.mph" })
    $recipes = @(1..300 | ForEach-Object { "配方_$_" })
    $ui.SetCatalog($names,@(),$recipes)
    $first = @(Lines 128 24)
    $tall = @(Lines 128 40)
    foreach ($column in '波长_', '配方_') {
        $growth = @($tall -match $column).Count - @($first -match $column).Count
        if ($growth -ne 16) { throw "List $column did not grow with the viewport" }
    }
    $ui.Key('End',0,$false,$false)
    if (-not ((Lines 128 18) -match '波长_300.mph') -or -not ((Lines 128 18) -match '300/300')) {throw 'Scroll position lost after resize'}
    $ui.Key('Tab',0,$false,$false)
    $ui.Key('W',0,$false,$false)
    foreach ($height in 18,40) {
        $frame = (Lines 128 $height) -join ' '
        if ($frame -notmatch '配方_300' -or $frame -notmatch '波长_300.mph') { throw 'Lost list cursor after resize' }
    }
    Write-Output 'PASS both lists expand by 16 rows and retain focus after resize'
    $ui.SetDirectories('D:\Lab','D:\Lab\models','D:\Lab\output','D:\Lab\script\recipes')
    $ui.SetDevices(@([ComsolCli.DeviceInfo]@{Id='local';Name='本机';Online=$true},
        [ComsolCli.DeviceInfo]@{Id='peer';Name='计算端';Online=$true;Paired=$true;Controller=$true}))
    $ui.SetDashboard('peer',@([ComsolCli.UiJob]@{Dir='remote';Name='测试';Status='running';Pct=46}))
    $ui.SetLocalDashboard(@([ComsolCli.UiJob]@{Dir='a';Name='模型';Status='running';Pct=30}),1,0)
    $flags=[Reflection.BindingFlags]'Instance,NonPublic'
    $type=$ui.GetType().GetNestedType('Window','NonPublic')
    $form=[Activator]::CreateInstance($type,@($ui,[Windows.Forms.Screen]::PrimaryScreen))
    function Field($name){ $type.GetField($name,$flags).GetValue($form) }
    function Press([Windows.Forms.Keys]$value){
        $argsList=[object[]]@([Windows.Forms.Message]::new(),$value)
        if(!$type.GetMethod('ProcessCmdKey',$flags).Invoke($form,$argsList)){throw "Key missed $value"}
    }
    try {
        $form.WindowState='Normal'
        $form.Opacity=0
        $form.ShowInTaskbar=$false
        $ui.SetTeam('{"Device":"local","Solvers":"6.2|6.4","DefaultSolver":"6.4"}')
        $form.Show()
        foreach ($case in @(@(1024,650,96),@(1366,728,120),@(1920,1040,144),@(2560,1392,168),@(3840,2080,192))) {
            $type.GetMethod('ScaleFor',$flags).Invoke($form,@($case[2]))
            $form.ClientSize=[Drawing.Size]::new($case[0],$case[1])
            $form.Render()
            if(!(Field solver).Visible -or (Field solver).Text -notmatch '6.4' -or (Field solver).Right -gt (Field submit).Left -or (Field again).Right -gt (Field solver).Left -or (Field cpu).Right -gt (Field again).Left){throw "COMSOL picker layout at $case"}
            if((Field strip).Count -ne 2 -or (Field picks)[0].Height -lt 70 -or
                (Field submit).Right -gt (Field home).Width -or (Field picks)[1].Left -lt (Field picks)[0].Right) {
                throw "Layout collision at $case"
            }
            if ((Field brand).PreferredWidth -gt (Field brand).Width){throw "Truncated brand at $case"}
            $link=Field version
            if($link.Top -lt (Field brand).Bottom -or $link.Bottom -ge (Field nav)[0].Top -or
               $link.Right -gt (Field rail).Width){throw "Version link collision at $case"}
            Write-Output "PASS native layout at $case"
        }
        if ((Field brand).Text -ne 'COMSOL Hub' -or (Field version).Text -ne 'v9.8.7') {throw 'brand layout'}
        if([Windows.Forms.SystemInformation]::MouseWheelScrollLines -gt 0) {
            $grid=(Field picks)[0]
            $grid.GetType().GetField('pixels',$flags).GetValue($grid).Value=0
            $track=$grid.GetType().GetField('pixels',$flags).GetValue($grid)
            if(!$track.Visible -or $track.Right -ne $grid.ClientSize.Width -or
               $grid.GetCellDisplayRectangle(2,-1,$false).Right -ne $track.Left){throw 'Scrollbar gutter mismatch'}
            $fixed=$grid.Bounds
            $wheel=[Windows.Forms.MouseEventArgs]::new('None',0,10,50,-30)
            $grid.GetType().GetMethod('OnMouseWheel',$flags).Invoke($grid,@($wheel))
            $grid.GetType().GetField('motion',$flags).GetValue($grid).Step()
            if($grid.Bounds -ne $fixed -or $grid.ScrollPosition -le 0){throw 'grid wheel'}
            $view=[Activator]::CreateInstance($ui.GetType().GetNestedType('JobViewport','NonPublic'))
            try {
                $view.Size=[Drawing.Size]::new(400,165)
                $view.Bind([string[]](1..20),0)
                $bar=$view.GetType().GetField('scroll',$flags).GetValue($view)
                $view.GetType().GetMethod('OnMouseWheel',$flags).Invoke($view,@($wheel))
                $view.GetType().GetField('motion',$flags).GetValue($view).Step()
                if($bar.Value -le 0 -or $bar.Value -ge $view.ItemHeight){throw 'job wheel'}
                $pixel=$bar.Value
                $view.Bind([string[]](1..20),0)
                if($bar.Value -ne $pixel){throw 'job update lost scroll'}
            } finally {$view.Dispose()}
            'PASS catalog and progress wheel motion survives refresh'
        }
        (Field popup).Opacity=0
        Press 'Control,Oemcomma'
        $bounds=[Windows.Forms.Screen]::FromControl($form).WorkingArea
        if([math]::Abs((Field popup).Left-$bounds.Left-($bounds.Width-(Field popup).Width)/2) -gt 2 -or
           [math]::Abs((Field popup).Top-$bounds.Top-($bounds.Height-(Field popup).Height)/2) -gt 2){throw 'Popup center'}
        $settings=Field preferences
        $tabs=$settings.GetType().GetField('tabs',$flags).GetValue($settings)
        # Keep the actual modeless popup open as an invitation expires on the main window.
        . (Join-Path $repo 'driver/TeamJoin.ps1')
        $ui.Notify('主窗口测试')
        $form.Render()
        if((Field status).Text -ne '主窗口测试' -or (Field popupStatus).Text){throw 'Main notice leaked into settings'}
        $watch=$ui.GetType().GetMethod('WatchOffer',$flags)
        $result=$ui.GetType().GetMethod('OfferResult',$flags)
        $watch.Invoke($ui,@('new'))
        $ui.SetOfferResult('old','过期回执')
        if($result.Invoke($ui,@('new'))){throw 'Stale invitation feedback'}
        $fake=[pscustomobject]@{TeamError=$false;Paired=$false}
        $fake | Add-Member ScriptMethod Dispose {}
        $stub=@{Devices=@{};Offer=@{Link=$fake;Until=[datetime]::UtcNow.AddSeconds(-2);Request='new';Team='a'}}
        Step-TeamLinks $stub $ui @{Id='a'}
        $form.Render()
        if($result.Invoke($ui,@('new')) -ne '邀请已结束，请重新生成' -or
           (Field status).Text -ne '主窗口测试' -or (Field popupStatus).Text){throw 'Invitation status leaked'}
        $ui.Notify('')
        'PASS main window, invitation request and settings feedback isolation'
        if($tabs[2].Text -ne '常规'){throw 'Missing general tab'}
        $tabs[4].PerformClick()
        $changes=$settings.Controls.Find('changeLog',$true)[0]
        $query=$settings.Controls.Find('changeSearch',$true)[0]
        $rows=$changes.GetType().GetField('rows',$flags).GetValue($changes)
        $total=$rows.Count
        if(!$changes.Visible -or $tabs[4].Text -ne '更新日志' -or $total -lt 110){throw 'Incomplete change log'}
        $visibleRows=$changes.GetType().GetField('visibleRows',$flags).GetValue($changes)
        $bar=$changes.GetType().GetField('bar',$flags).GetValue($changes)
        function TogglePhase([string]$name){
            $group=$changes.GetType().GetField($name,$flags).GetValue($changes)
            $bar.Value=[Math]::Min($group.Top,$bar.Maximum-$bar.LargeChange+1)
            if(!$group.Toggle.Visible){throw "Missing $name header"}
            $group.Toggle.PerformClick()
        }
        $modern=$visibleRows.Count
        if(!$modern -or $visibleRows[$modern-1].Tag -ne 'v4.0.0'){throw 'Historical entries not folded'}
        TogglePhase cli
        if($visibleRows[$modern].Tag -ne 'v1.22.0'){throw 'CLI boundary'}
        TogglePhase tui
        if($visibleRows.Count -ne $total -or $visibleRows[$modern].Tag -ne 'v3.3.0'){throw 'TUI boundary'}
        for($i=1;$i -lt $total;$i++){
            if($rows[$i].Number -gt $rows[$i-1].Number -or $rows[$i].Top -le $rows[$i-1].Top){throw 'Unsorted change log'}
        }
        TogglePhase cli
        $beforeSearch=$visibleRows.Count
        $query.Text='v1.22.0'
        if($visibleRows.Count -ne 1 -or $visibleRows[0].Tag -ne 'v1.22.0'){throw 'Search ignored collapsed phase'}
        $query.Clear()
        if($visibleRows.Count -ne $beforeSearch){throw 'Search lost expansion state'}
        TogglePhase tui
        if($visibleRows.Count -ne $modern){throw 'Independent folding'}
        Write-Output 'PASS independent CLI/TUI sections and cross-phase search'
        foreach($key in 'v4.8.2','2026-12-29','comsol batch'){
            $query.Text=$key
            if(!$rows.Count -or $rows.Count -ge $total){throw "Change log query $key"}
        }
        $query.Text='unmatched-719a'
        if($rows.Count){throw 'Stale change log search results'}
        (Field popup).Close()
        (Field version).PerformClick()
        if(!(Field popup).Visible -or !$changes.Visible -or $query.Text -or $rows.Count -ne $total){throw 'Version shortcut'}
        Write-Output 'PASS version link, settings tab, numeric ordering, search and reset'
        $tabs[5].PerformClick()
        $donation=$settings.GetType().GetField('pages',$flags).GetValue($settings)[5].Controls[0]
        try {
            $images=@()
            foreach($amount in '￥5.00','￥9.90','￥19.90','￥50.00','自定义') {
                ($donation.Controls | Where-Object Text -eq $amount).PerformClick()
                $view=$donation.Controls | Where-Object {$_ -is [Windows.Forms.PictureBox]}
                if ($view.AccessibleName -ne ($amount+' 支付宝收款码') -or $images -contains $view.Image) {throw 'Payment mapping'}
                $images+=$view.Image
            }
            Write-Output 'PASS four fixed amounts and custom select distinct payment images'
        } finally { (Field popup).Close() }
        Press F11
        if ($form.WindowState -ne 'Maximized') {throw 'Native maximize'}
        Press F11
        if ((Field nav)[3].Top -le (Field nav)[4].Top -or (Field targets).Capacity -ne 2) {throw 'Navigation order or host capacity'}
        (Field popup).Opacity=0
        Press 'Control,Oemcomma'
        if (!(Field popup).Visible -or (Field page) -ne (Field home)) {throw 'Settings shortcut'}
        (Field popup).Close()
        if ((Field popup).Visible) {throw 'Settings close'}
        Press 'Control,OemQuestion'
        $settings=Field preferences
        if (!(Field popup).Visible -or !$settings.GetType().GetField('pages',$flags).GetValue($settings)[3].Visible) {throw 'Settings keys page'}
        $keys=$settings.GetType().GetField('pages',$flags).GetValue($settings)[3]
        $table=$keys.Controls | Where-Object {$_ -is [Windows.Forms.ListView]}
        $finder=$keys.Controls.Find('shortcutSearch',$true)[0]
        $total=$table.Items.Count
        foreach ($term in 'Ctrl+Shift+Tab','上一个标签') {
            $finder.Text=$term
            if ($table.Items.Count -ne 2 -or $table.Items[1].SubItems[1].Text -ne '上一个标签'){throw 'shortcut search'}
        }
        $finder.Clear()
        if ($table.Items.Count -ne $total){throw 'shortcut reset'}
        $feedback=$ui.GetType().GetNestedType('FeedbackDialog','NonPublic')
        $owner=Field popup
        $modal=[Activator]::CreateInstance($feedback,@('v9.8.7',[single]1))
        try {
            $modal.Opacity=0
            $modal.Add_Shown({
                $message=[Windows.Forms.Message]::new()
                $null=$feedback.GetMethod('ProcessCmdKey',$flags).Invoke($modal,[object[]]@($message,[Windows.Forms.Keys]::Escape))
                if($modal.DialogResult -ne 'Cancel') {$modal.Close()}
            })
            if($modal.ShowDialog($owner) -ne 'Cancel'){throw 'Feedback escape was not consumed'}
            $repeat=[Windows.Forms.Message]::new()
            $repeat.LParam=[IntPtr](1 -shl 30)
            $null=$owner.GetType().GetMethod('ProcessCmdKey',$flags).Invoke($owner,[object[]]@($repeat,[Windows.Forms.Keys]::Escape))
            if(!$owner.Visible -or !$owner.Enabled -or $form.WindowState -eq 'Minimized'){throw 'Escape propagated to settings or main window'}
        } finally { $modal.Dispose() }
        $owner.Close()
        $dialog=[Activator]::CreateInstance($feedback,@('v9.8.7',[single]1))
        try {
            $dialog.Opacity=0
            $dialog.Show()
            $feedback.GetField('tags',$flags).GetValue($dialog)[2].PerformClick()
            $feedback.GetField('description',$flags).GetValue($dialog).Text='中文 & a+b #问题'
            if($feedback.GetField('launch',$flags).GetValue($dialog).Enabled){throw 'Missing severity'}
            $feedback.GetField('levels',$flags).GetValue($dialog)[1].PerformClick()
            $failure=$feedback.GetMethod('FailureMessage',[Reflection.BindingFlags]'Static,NonPublic')
            if ($failure.Invoke($null,@(503)) -notmatch '暂不可用' -or $failure.Invoke($null,@(429)) -notmatch '上限') {throw 'Relay failure feedback'}
            $feedback.GetMethod('Append',$flags).Invoke($dialog,@(,[string[]]@((Join-Path $repo 'assets/banner.png'),$ico)))
            $url=$feedback.GetMethod('Draft',$flags).Invoke($dialog,@())
            $mail=$feedback.GetMethod('MailDraft',$flags).Invoke($dialog,@())
            if (!$mail.StartsWith('mailto:2311648@mail.nankai.edu.cn?subject=') -or
                ![Uri]::UnescapeDataString($mail).Contains('中文 & a+b #问题') -or $mail.Contains($repo)) {throw 'Mail draft'}
            $plain=[Uri]::UnescapeDataString($url)
            if(!$url.StartsWith('https://github.com/meaning-infinite/COMSOL-Hub/issues/new?title=') -or
                !$plain.Contains('v9.8.7') -or !$plain.Contains('影响使用') -or !$plain.Contains('中文 & a+b #问题') -or
                !$plain.Contains('1 个文件') -or $plain.Contains($repo)){throw 'Feedback issue draft'}
        } finally { $dialog.Dispose() }
        Write-Output 'PASS shortcut settings and feedback draft without upload'
        Press 'Control,D'
        (Field addDevice).PerformClick()
        if ($ui.Next(0).Kind -ne 'Add') {throw 'add command'}
        $ui.SetManagedDevice('draft')
        $ui.SetLink(1,'网关','邀请',@('192.168.0.1'),@(),-1,$false,'address')
        $ui.Notify('')
        $form.Render()
        if((Field actions).Visible -or (Field heading).Visible -or !(Field directory).Visible -or !(Field pairing).Visible -or (Field pairing).Parent -ne (Field inspector) -or
            (Field inspector).Left -le (Field directory).Right){ throw 'Pairing displaced the device list' }
        $join=Field joinPair
        if (!$join.Enabled -or $join.Left -ne (Field hostPair).Left -or
            $join.Bounds.IntersectsWith((Field pairStatus).Bounds) -or
            $join.Width -lt [Windows.Forms.TextRenderer]::MeasureText($join.Text,$join.Font).Width+12 -or
            $join.Bottom -gt (Field pairLabels)[7].Top) {throw 'Clipped or overlapping join button'}
        $ui.SetLink(2,'邀请','已复制邀请，请在另一台电脑上粘贴。'*5,@(),@(),-1,$false,'invite')
        $form.Render()
        if ($join.Enabled -or $join.Bounds.IntersectsWith((Field pairStatus).Bounds) -or
            (Field pairStatus).Bottom -gt (Field pairLabels)[7].Top) {throw 'Invitation status layout'}
        (Field directory).Choose.Invoke('local')
        $form.Render()
        if((Field pairing).Visible -or !(Field heading).Visible -or !(Field directory).Visible) {throw 'Device selection while pairing'}
        Press Down
        Press R
        (Field rename).Text='实验室甲'
        Press Enter
        $event=$ui.Next(0)
        if($event.Kind -ne 'Rename' -or $event.Name -ne '实验室甲' -or $event.DeviceId -ne 'peer'){throw 'Wrong device rename'}
        $ui.Notify('')
        Press Escape
        $move=$type.GetMethod('MoveIndicator',$flags)
        1..25 | ForEach-Object {$move.Invoke($form,@())}
        # Exercise both Windows animation preferences without changing the desktop.
        $appearance=$ui.GetType().GetNestedType('Appearance','NonPublic')
        $motion=$appearance.GetProperty('Motion',[Reflection.BindingFlags]'Static,NonPublic')
        $originalMotion=$motion.GetValue($null)
        try {
            $motion.SetValue($null,$true)
            $origin=Field band
            Press P
            $move.Invoke($form,@())
            if((Field band) -eq $origin -or (Field band) -eq (Field destination)){throw 'Navigation did not animate'}
            1..25 | ForEach-Object {$move.Invoke($form,@())}
            if((Field band) -ne (Field destination)){throw 'Animation did not settle'}
            $motion.SetValue($null,$false)
            $type.GetField('band',$flags).SetValue($form,$origin)
            $move.Invoke($form,@())
            if((Field band) -ne (Field destination)){throw 'Reduced motion did not settle immediately'}
        } finally { $motion.SetValue($null,$originalMotion) }
        'PASS animated and reduced-motion navigation'
        if((Field band) -ne (Field nav)[1].Top){throw 'Navigation target'}
        if((Field page) -ne (Field jobs)){throw 'Progress'}
        Press K
        if(!(Field cancel).Visible){throw 'Missing confirmation'}
        (Field cancel).PerformClick()
        if($ui.Next(0)){throw 'Unexpected terminate'}
        Press G
        if($ui.Next(0).Kind -ne 'ListArchive'){throw 'Archive'}
        $ui.SetArchive(@('模型.mph'))
        $form.Render()
        Press Enter
        Press Y
        if($ui.Next(0).Kind -ne 'Restore'){throw 'Restore'}
        $ui.Notify('')
        Press N
        if($ui.Next(0).Kind -ne 'Refresh'){throw 'Refresh'}
        $ui.Notify('')
        $ui.SetCatalog(@('one','two'),@(),@('recipe'))
        $form.Render()
        $grid=(Field picks)[0]
        $col=$grid.Columns[0]
        $original=$col.Width
        $edge=$grid.GetCellDisplayRectangle(0,-1,$false).Right
        function GridMouse($method,$x) {
            $arg=[Windows.Forms.MouseEventArgs]::new('Left',1,$x,10,0)
            $grid.GetType().GetMethod($method,$flags).Invoke($grid,@($arg))
        }
        GridMouse OnMouseDown $edge
        GridMouse OnMouseMove ($edge+45)
        $ui.SetSample($groups)
        $form.Render()
        GridMouse OnMouseUp ($edge+45)
        if ($col.Width -ne $original+45) {throw 'Column drag lost during CPU update'}
        $last=$grid.Columns[2].Width
        $right=$grid.GetCellDisplayRectangle(2,-1,$false).Right
        if($right -ne $grid.ClientSize.Width){throw 'Unoccupied header area'}
        GridMouse OnMouseDown $right
        GridMouse OnMouseMove ($right-100)
        GridMouse OnMouseUp ($right-100)
        if($grid.Columns[2].Width -ne $last){throw 'Outer edge dragged'}
        $inside=$grid.GetCellDisplayRectangle(1,-1,$false).Right
        GridMouse OnMouseDown $inside
        GridMouse OnMouseMove ($inside+2000)
        GridMouse OnMouseUp ($inside+2000)
        if($grid.Columns[2].Width -ne $grid.Columns[2].MinimumWidth -or
           $grid.GetCellDisplayRectangle(2,-1,$false).Right -ne $right){throw 'Divider not constrained'}
        Write-Output 'PASS workspace right edge locked with no scrollbar gap'
        $cpuStrip=Field cpu
        $cell=$cpuStrip.GetType().GetProperty('Cell',$flags).GetValue($cpuStrip)
        # A narrow runner may paginate the CPU strip. Click the center of the
        # visible G1 cell, accounting for the paging arrow and scroll offset.
        $arrow=$cpuStrip.GetType().GetProperty('Arrow',$flags).GetValue($cpuStrip)
        if ($cpuStrip.Capacity -lt 2) {
            [void]$cpuStrip.GetType().GetMethod('Pan',$flags).Invoke($cpuStrip,@([int]$cell))
        }
        $first=$cpuStrip.GetType().GetField('first',$flags).GetValue($cpuStrip)
        $x=[int]($arrow+$cell*(2.5-$first))
        if ($x -ge $cpuStrip.Width-$arrow){throw 'G1 not visible after paging'}
        $click=[Windows.Forms.MouseEventArgs]::new('Left',1,$x,12,0)
        $cpuStrip.GetType().GetMethod('OnMouseClick',$flags).Invoke($cpuStrip,@($click))
        $ui.SetSample($groups)
        $form.Render()
        if ($cpuStrip.Selected -ne 2){throw 'Group click lost after sampling'}
        Write-Output 'PASS continuous column drag and CPU choice across refresh'
        $menu=$type.GetMethod('SolverMenu',$flags).Invoke($form,@())
        try {
            if($menu.Items.Count -ne 3 -or !$menu.Items[0].Checked){throw 'Default solver'}
            $menu.Items[1].PerformClick()
        } finally {$menu.Dispose()}
        (Field picks)[0].Pick.Invoke(1)
        Press 'Control,Enter'
        $request=$ui.Next(0)
        if($request.ComsolVersion -ne '6.2' -or $request.Groups.Count -ne 1 -or $request.Groups[0] -ne 1 -or $request.Kind -ne 'Submit' -or !$request.StayOnCreate -or $request.Models.Count -ne 2){throw 'Continuous submit'}
        $ui.Submitted('first',$true,1)
        Press Enter
        if($ui.Next(0)){throw 'Duplicate submission'}
        $type.GetMethod('OpenProject',$flags).Invoke($form,@('peer','remote'))
        $cmd=$ui.Next(0)
        if($cmd.Kind -ne 'Switch' -or $cmd.DeviceId -ne 'peer'){throw 'Card did not switch target'}
        $null=$ui.SwitchDevice('peer')
        $ui.SetJobs(@([ComsolCli.UiJob]@{Dir='remote';Name='远程';Status='running';Pct=48}))
        $form.Render()
        $ui.SetLocalDashboard(@(),0,0)
        if($ui.SelectedDir -ne 'remote' -or (Field page) -ne (Field jobs)){throw 'Dashboard overwrote remote selection'}
        $ui.SetDevices(@([ComsolCli.DeviceInfo]@{Id='local';Name='本机';Online=$true},
            [ComsolCli.DeviceInfo]@{Id='peer';Name='计算端 01';Online=$true;Paired=$true;Controller=$true},
            [ComsolCli.DeviceInfo]@{Id='other';Name='计算端 02';Online=$true;Paired=$true;Controller=$true},
            [ComsolCli.DeviceInfo]@{Id='fourth';Name='计算端 03';Online=$true;Paired=$true;Controller=$true}))
        $ui.SetHostSample('peer',@(0,2),@(5,77),0)
        $form.Render()
        $meters=$ui.GetType().GetField('meterSamples',$flags).GetValue($ui)
        $clock=[Diagnostics.Stopwatch]
        $meters['peer'].Tick=$clock::GetTimestamp()-6*$clock::Frequency
        $ui.SetHostSample('peer',$null,$null,-1)
        $ui.SetHostSample('peer',@(0),@(99),4500)
        $ui.SetHostSample('other',@(1),@(100),0)
        $form.Render()
        if (!$meters['peer'].Stale -or $meters['peer'].Percent[1] -ne 77 -or $meters['other'].Stale) {throw 'Lost last good CPU or shared stale state'}
        $ui.SetHostSample('peer',@(0),@(12),0)
        $form.Render()
        if ($meters['peer'].Stale -or $meters['peer'].Percent[0] -ne 12) {throw 'CPU did not recover'}
        $meters['peer'].Tick=$clock::GetTimestamp()-31*$clock::Frequency
        $ui.ClearHostSample('other')
        $form.Render()
        if ($meters.ContainsKey('peer') -or $meters.ContainsKey('other')) {throw 'Expired/restricted meter retained'}
        Write-Output 'PASS sidebar sample drop, expiry, isolation, recovery and permission revocation'
        if ((Field targets).Capacity -ne 3) {throw 'Three visible hosts'}
        (Field targets).Choose.Invoke('local')
        $cmd=$ui.Next(0)
        if ($cmd.Kind -ne 'Switch' -or $cmd.DeviceId -ne 'local') {throw 'Sidebar target'}
        $null=$ui.SwitchDevice('local')
        $form.Render()
        if ((Field page) -ne (Field jobs)) {throw 'Progress lost on switch'}
        $ui.SetSample($groups)
        $form.Render()
        $ui.SetSample($null)
        $form.Render()
        if ($null -ne $ui.LocalSample -or $meters['local'].Groups.Length -ne 3) {throw 'Local UI retention must not supply agent data'}
        (Field nav)[2].PerformClick()
        Press 'Control,T'
        Press 'Alt,Up'
        Press 'Control,W'
        (Field targets).Choose.Invoke('other')
        $cmd=$ui.Next(0)
        if ($cmd.Kind -ne 'Switch' -or $cmd.DeviceId -ne 'other') {throw 'Transfer target'}
        $null=$ui.SwitchDevice('other')
        $form.Render()
        if ((Field page) -ne (Field transfers)) {throw 'Transfer lost on switch'}
        Write-Output 'PASS sidebar navigation preserves progress and transfer'
        $ui.SetDevices(@([ComsolCli.DeviceInfo]@{Id='local';Name='本机';Online=$true},
            [ComsolCli.DeviceInfo]@{Id='other';Name='计算端 02';Online=$true;Paired=$true;Controller=$true},
            [ComsolCli.DeviceInfo]@{Id='offline';Name='离线设备';Paired=$true;Controller=$true}))
        $form.Render()
        (Field targets).Choose.Invoke('offline')
        if ($ui.InspectorId -ne 'offline' -or $ui.ManagedDeviceId -or !(Field trash).Visible) {throw 'offline inspector'}
        $diagnosis="飞连 / 组网 · 192.168.42.77:55555`nWindows 首选 WLAN · Hub 自动。目标与本机 Wi-Fi 同网段，校外请核对飞连路由和计算端校园网地址。`nTCP 超时 (10060)"
        $ui.SetInspector('offline','waiting',@('停止连接'),@(),@('飞连 / 组网  ·  粘贴线路并连接'),$diagnosis)
        foreach ($layout in @(@(1024,650,96),@(1920,1040,144),@(3840,2080,192))) {
            $type.GetMethod('ScaleFor',$flags).Invoke($form,@($layout[2]))
            $form.ClientSize=[Drawing.Size]::new($layout[0],$layout[1])
            $form.Render()
            $rows=(Field options).Controls
            $info=$rows | Where-Object Text -eq $diagnosis
            if (!$info.Visible -or $info.Bottom -gt $rows[2].Top -or $info.Height -lt 3*$info.Font.Height) {
                throw "Missing or overlapping VPN status at $layout"
            }
        }
        Write-Output 'PASS VPN status and controls at 100%, 150%, 200%'
        Press F4
        Press F6
        if ($ui.ManagedDeviceId -or $ui.Next(0)) {throw 'unexpected legacy navigation'}
        $directory=Field directory
        $height=$directory.RowHeight
        foreach ($method in 'OnMouseDown','OnMouseMove','OnMouseUp') {
            $y=if($method -eq 'OnMouseDown'){12}else{$height+12}
            $arg=[Windows.Forms.MouseEventArgs]::new('Left',1,25,$y,0)
            $directory.GetType().GetMethod($method,$flags).Invoke($directory,@($arg))
        }
        $moved=$ui.Next(0)
        if ($moved.Kind -ne 'Reorder' -or $moved.DeviceId -ne 'local' -or $moved.Name -ne 'other'){throw 'drag order'}
        Write-Output 'PASS offline details, route shortcuts and device drag'
        $scratch=Join-Path ([IO.Path]::GetTempPath()) ('TEMP_lifetime_'+[guid]::NewGuid().ToString('N'))
        $null=[IO.Directory]::CreateDirectory($scratch)
        $ui.TransferFolder=$scratch
        $file=Join-Path $scratch 'window-close.txt'
        try {
            function ChooseClose([string]$option,[bool]$remember=$false) {
                $callback=[Action]{
                    $dialog=$form.OwnedForms | Where-Object Text -eq '关闭 COMSOL Hub' | Select-Object -First 1
                    if(!$dialog){return}
                    $dialog.Opacity=0
                    $box=$dialog.Controls.Find('rememberClose',$true)[0]
                    $box.Checked=$remember
                    $button=$dialog.Controls | Where-Object Text -eq $option
                    if($button){$button.PerformClick()}else{$dialog.Close()}
                }
                $null=$form.BeginInvoke($callback)
                $form.Close()
            }
            ChooseClose 'cancel' $true
            if(!$form.Visible -or [IO.File]::Exists($file)){throw 'Cancelled close persisted'}
            ChooseClose '自动关闭到系统托盘'
            if($form.Visible -or !(Field tray).Visible -or [IO.File]::Exists($file)){throw 'Unchecked close persisted'}
            (Field tray).ContextMenuStrip.Items[0].PerformClick()
            ChooseClose '自动关闭到系统托盘' $true
            if($form.Visible -or !(Field tray).Visible -or [IO.File]::ReadAllText($file) -ne 'Tray'){throw 'tray close'}
            (Field tray).ContextMenuStrip.Items[0].PerformClick()
            if(!$form.Visible -or (Field tray).Visible){throw 'tray restore'}
            ChooseClose 'cancel'
            if($form.Visible -or !(Field tray).Visible){throw 'tray choice not remembered'}
            (Field tray).ContextMenuStrip.Items[0].PerformClick()
            if($ui.Next(0)){throw 'Close while busy queued an exit'}
            $ui.Notify('')
            Press 'Control,Oemcomma'
            $settings.GetType().GetMethod('SelectSection',$flags).Invoke($settings,@(2))
            $settings.Controls.Find('closeMode0',$true)[0].PerformClick()
            (Field popup).Close()
            if([IO.File]::ReadAllText($file) -ne 'Ask'){throw 'Cannot reset close preference'}
            ChooseClose '直接关闭' $true
            if([IO.File]::ReadAllText($file) -ne 'Exit' -or $ui.Next(0).Kind -ne 'Quit'){throw 'exit choice'}
            Write-Output 'PASS first close, cancel, tray, restore, remember and exit'
        } finally {
            $ui.TransferFolder=$null
            [IO.File]::Delete($file)
            [IO.Directory]::Delete($scratch)
        }
        Write-Output 'PASS keyboard, device rename, confirmation, archive, submission and cross-device dashboard isolation'
    } finally { $form.Dispose() }
} finally { $ui.Dispose() }
