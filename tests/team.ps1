#requires -Version 5.1
param([string]$Gallery,[int]$Dpi=96)
$ErrorActionPreference='Stop'
$repo=Split-Path -Parent $PSScriptRoot
$ScriptDir=$repo
$Root=Join-Path ([IO.Path]::GetTempPath()) ('TEMP_hub_team_'+[guid]::NewGuid().ToString('N'))
$StateDir=Join-Path $Root 'state'
$QueueFile=Join-Path $StateDir 'queue.json'
[void][IO.Directory]::CreateDirectory($StateDir)
function Assert-Team($test,[string]$why){if(!$test){throw $why}}
try {
    foreach ($file in 'CpuPlacement','Workspace','Team','TeamControl','TeamDesktop') {. (Join-Path $repo "driver/$file.ps1")}
    Import-CliRuntime -Desktop
    Initialize-CpuGroups
    Initialize-WorkspaceTypes
    $groups=[ComsolCli.TeamGroup[]]@(
        [ComsolCli.TeamGroup]@{Id=0;Logical=64;Physical=32},
        [ComsolCli.TeamGroup]@{Id=1;Logical=32;Physical=16})
    Assert-Team ($groups[0].Slots -eq 2 -and $groups[1].Slots -eq 1) 'slot boundary'
    $now=[datetime]::UtcNow.Ticks
    function New-FakeTask($owner,$key,$group=0) {
        [ComsolCli.TeamTask]@{Owner=$owner;Key=$key;Group=$group;Status='pending';Created=$now-1000}
    }
    function Test-Plan($list) {[ComsolCli.TeamPlan]::Order($list,$groups,$now,12,2,0)}
    $abc=@((New-FakeTask A a1),(New-FakeTask A a2),(New-FakeTask B b1),(New-FakeTask B b2))
    $plan=@(Test-Plan $abc)
    Assert-Team (($plan.Key -join ',') -eq 'a1,b1,a2,b2') 'member rotation'
    Assert-Team (@($plan | Where-Object Ready).Count -eq 2) 'normal capacity'
    $a=New-FakeTask A a;$a.Status='running';$a.Remaining=1500;$a.NeedsExport=$true;$a.Cores=16
    $b=New-FakeTask B b;$b.Status='running';$b.Remaining=2400;$b.Cores=16
    $p=Test-Plan @($a,$b,(New-FakeTask C c))
    Assert-Team (!$p.Ready -and $p.Delay -eq 1500 -and $p.UnknownExport) 'ETA + export'
    $u=New-FakeTask C c;$u.Urgent=$now
    $p=Test-Plan @($a,$b,$u)
    Assert-Team ($p.Ready -and $p.Rule -eq '加急并行') 'burst'
    $a.Exclusive=$true
    $u=New-FakeTask C c;$u.Urgent=$now
    Assert-Team (!(Test-Plan @($a,$u)).Ready) 'exclusive'
    $a.Exclusive=$false
    $a.Start=$now-100;$a.Urgent=1;$b.Start=$now-200;$b.Urgent=1
    $rush=New-FakeTask D d;$rush.Urgent=$now
    $ordered=@(Test-Plan @($a,$b,$rush,(New-FakeTask C c)))
    Assert-Team ($ordered[0].Key -eq 'c') 'burst fairness'
    $log=Join-Path $Root 'solve.log'
    [IO.File]::WriteAllText($log,"求解的自由度数：776724。"+[Environment]::NewLine)
    Assert-Team ([ComsolCli.DofReader]::Read($log) -eq '776,724') 'Chinese DOF'
    [IO.File]::AppendAllText($log,"Number of degrees of freedom solved for: 123456 (plus 3 internal DOFs)."+[Environment]::NewLine)
    Assert-Team ([ComsolCli.DofReader]::Read($log) -like '123,456*3 内部') 'English DOF'
    $c=New-TeamProfile '光子学课题组' '张三'
    $actor=Get-TeamActor $c ''
    $old=Read-Team
    Invoke-TeamAction $c $actor ([pscustomobject]@{Op='成员';Name='李四';Version=1})
    $failed=$false
    try {Save-Team $old 'stale'}catch{$failed=$true}
    Assert-Team ($failed -and (Read-Team).Members.Count -eq 2) 'SQLite compare and swap'
    $script:TeamDb.Backup((Join-Path $Root 'backup.db'))
    Assert-Team (!(Get-TeamActor $c ('a'*32))) 'anonymous denied'
    $c.CenterPair='f'*32;$c.Authority=$c.Id
    $script:TeamPairs=@(@{Id='a'*32})
    Invoke-TeamAction $c $actor ([pscustomobject]@{Op='绑定';Pair='a'*32;Member=$c.Members[1].Id;Name='Lab · 01';Version=2;Mask=7;Agent=0})
    Assert-Team (!(Get-TeamActor $c ('a'*32))) 'lease expired'
    $c.Expires=[datetimeoffset]::UtcNow.AddHours(24).ToString('o')
    $member=Get-TeamActor $c ('a'*32)
    Assert-Team ($member.Name -eq '李四' -and $member.Agent -eq 0) 'member binding'
    Invoke-TeamAction $c $actor ([pscustomobject]@{Op='配额';Id=$member.Id;GB=5;Warn=85;Version=$c.Revision})
    $folder=Join-Path (Get-TeamMemberRoot $c $member.Id) '输入'
    [ComsolCli.TeamStorage]::Ensure($folder)
    [IO.File]::WriteAllText((Join-Path $folder 'fixture.txt'),'test')
    Get-TeamDiskRows $c
    while (!$script:DiskScan.Done){Start-Sleep -Milliseconds 20}
    Get-TeamDiskRows $c
    $disk=$script:DiskRows | Where-Object Id -EQ $member.Id
    Assert-Team ($disk.Used -eq 4 -and $disk.Info -like '配额 5 GB*') 'quota and unique roots'
    Assert-Team ([bool]$script:TeamDb.Read("usage/$($member.Id)")) 'storage history'
    $source=Join-Path $Root 'from';$dest=Join-Path $Root 'to'
    [ComsolCli.TeamStorage]::Ensure($source)
    foreach ($name in 'one','two'){[IO.File]::WriteAllText((Join-Path $source $name),'test')}
    $task=[ComsolCli.TeamStorage]::Migrate($source,$dest)
    while (!$task.Done){Start-Sleep -Milliseconds 20}
    Assert-Team (!$task.Error -and $task.Files -eq 2 -and [IO.File]::Exists((Join-Path $source 'one'))) ('copy '+$task.Error)
    [IO.File]::AppendAllText((Join-Path $source 'two'),'edit')
    Assert-Team ($task.RemoveVerified() -eq 1 -and [IO.File]::Exists((Join-Path $source 'two'))) 'keep changed original'
    $script:sample=@(foreach($i in 1..1000){
        [pscustomobject]@{teamKey=[guid]::NewGuid().ToString('N');teamId=$c.Authority;ownerId=$c.Members[$i%2].Id;ownerName=$c.Members[$i%2].Name
          teamRev=0;jobDir=$Root;displayName="光栅扫描 $i";status=$(if($i -lt 3){'running'}elseif($i -lt 7){'pending'}else{'done'})
          mode='solve';started=$(if($i -gt 6 -or $i -lt 3){[datetimeoffset]::Now.AddMinutes(-32).ToString('o')});created=[datetimeoffset]::Now.AddMinutes(-42).ToString('o');duration=1600;cpuGroup=0;cores=6;teamRule=$(if($i -eq 2){'加急并行'})}
    })
    function Get-Queue {$script:sample}
    function ConvertTo-TerminalRow($j) {
        [ComsolCli.UiJob]@{Name=$j.displayName;Group=0;Stage=@{running='求解';pending='排队';done='已完成'}[$j.status];Pct=72;Eta=1500;When='12-29 12:50'}
    }
    $v=Get-TeamSnapshot $c $actor 0
    Assert-Team ($v.Jobs.Count -eq 80 -and $v.Total -eq 1000) 'queue pages'
    $filtered=Get-TeamSnapshot $c $actor 0 @{Search='光栅扫描 279'}
    Assert-Team ($filtered.Total -eq 1 -and $filtered.Jobs[0].Name -eq '光栅扫描 279') 'search all pages'
    $c.Visibility=2
    $private=Get-TeamSnapshot $c $member 3
    Assert-Team ($private.Total -eq 500 -and !@($private.Jobs | Where-Object {!$_.Mine}).Count -and !$private.Log.Count) 'redaction'
    if ($Gallery) {
        [void][IO.Directory]::CreateDirectory($Gallery)
        $ui=[ComsolCli.Terminal]::new('v5.0.0',[ComsolCli.CpuGroups]::Topology())
        $ui.LoadIcon((Join-Path $repo 'assets/hub.ico'))
        $ui.SetDevices(@([ComsolCli.DeviceInfo]@{Id='local';Name='服务器 A';Online=$true}))
        $v.Host='计算服务器 A';$v.Storage=@(@{Name='D:\';Total=2TB;Used=1.4TB;Info='剩余 614.4 GB'},@{Name='张三';Total=1.4TB;Used=840GB;Info='输入 12 GB · 解 820 GB · 结果 8 GB'})
        $ui.SetTeam((@{Title=$v.Name;View=$v;Device='local';Online=$true}|ConvertTo-Json -Depth 9 -Compress))
        $type=$ui.GetType().GetNestedType('Window','NonPublic')
        $form=[Activator]::CreateInstance($type,@($ui,[Windows.Forms.Screen]::PrimaryScreen))
        $form.WindowState='Normal';$form.ShowInTaskbar=$false;$form.Opacity=0;$form.FormBorderStyle='None'
        $type.GetMethod('ScaleFor',[Reflection.BindingFlags]'Instance,NonPublic').Invoke($form,@($Dpi))
        $form.ClientSize=[Drawing.Size]::new([int](1280*$Dpi/96),[int](760*$Dpi/96))
        $form.Show()
        foreach ($i in 0..11){
            if ($i -ge 9) {
                $sampleView=if ($i -eq 9) {@{Name='';Pairs=@()}} else {$private}
                if ($i -eq 10) {$sampleView.Host='超长计算设备名称 · 测试一二三四五六七八九十';$sampleView.Jobs[0].Name='超长模型文件名_'*16}
                $ui.SetTeam((@{Title=$v.Name;View=$sampleView;Device='local';Online=($i -ne 11)}|ConvertTo-Json -Depth 9 -Compress))
            }
            $type.GetMethod('Navigate',[Reflection.BindingFlags]'Instance,NonPublic').Invoke($form,@($(if($i -eq 8 -or $i -ge 10){1}else{8})))
            if($i -lt 8){$type.GetField('teamTab',[Reflection.BindingFlags]'Instance,NonPublic').SetValue($form,$i)}
            $ui.Notify('');$form.Render();[Windows.Forms.Application]::DoEvents()
            for($n=0;$n -lt 25;$n++){$type.GetMethod('MoveIndicator',[Reflection.BindingFlags]'Instance,NonPublic').Invoke($form,@())}
            $img=[Drawing.Bitmap]::new($form.Width,$form.Height)
            $form.DrawToBitmap($img,[Drawing.Rectangle]::new(0,0,$form.Width,$form.Height))
            $img.Save((Join-Path $Gallery "team-$Dpi-$i.png"),[Drawing.Imaging.ImageFormat]::Png)
            $img.Dispose()
        }
        $form.Dispose();$ui.Dispose()
    }
    'PASS dispatch, SQLite, DOF, authorization, migration, 1000-job history'
} finally {
    if ($script:TeamDb) {$script:TeamDb.Dispose()}
    if ($Root.StartsWith([IO.Path]::GetTempPath()) -and (Split-Path -Leaf $Root) -match '^TEMP_hub_team_[a-f0-9]{32}$') {[IO.Directory]::Delete($Root,$true)}
}
