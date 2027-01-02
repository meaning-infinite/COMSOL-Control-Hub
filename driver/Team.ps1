#requires -Version 5.1
# Each worker maps the authenticated local end of a pair to a stable member ID.
# No wire message supplies its own acting identity, filesystem path or executable.
function Initialize-TeamRuntime {
    if (!('ComsolCli.TeamStore' -as [type])) {
        Add-Type -TypeDefinition ([IO.File]::ReadAllText((Join-Path $PSScriptRoot 'TeamCore.cs'))) -ErrorAction Stop
    }
    if (!$script:TeamDb) {
        [void][IO.Directory]::CreateDirectory($StateDir)
        $script:TeamDb=[ComsolCli.TeamStore]::new((Join-Path $StateDir 'team.db'))
    }
}
function Read-Team {
    if (!$script:TeamDb -and ![IO.File]::Exists((Join-Path $StateDir 'team.db'))) { return }
    Initialize-TeamRuntime
    $raw=$script:TeamDb.Read('config')
    if ($raw) { ConvertFrom-Json -InputObject $raw }
}
function Save-Team($config,[string]$action) {
    $raw=$script:TeamDb.Read('config')
    if ($raw) {
        $old=$raw | ConvertFrom-Json
        if ($old.Revision -ne $config.Revision -or $old.Id -ne $config.Id) { throw '团队策略已更新，请刷新' }
    } elseif ($config.Revision) { throw '找不到原团队配置' }
    $config.Revision++
    $script:TeamDb.Write('config',$raw,($config | ConvertTo-Json -Compress -Depth 12),$action)
}
function Initialize-TeamRoot([string]$path) {
    if (!$path -or $path -notmatch '^[A-Za-z]:\\[^\\]' -or $path -match '[*?"<>|]') {throw '请先为本计算端选择本地空文件夹'}
    $dest=[IO.Path]::GetFullPath($path).TrimEnd('\')
    foreach ($protected in $ScriptDir,$StateDir) {
        if ($protected) {[ComsolCli.TeamStorage]::Separate($protected,$dest)}
    }
    if ([IO.Directory]::Exists($dest) -and [IO.Directory]::GetFileSystemEntries($dest).Length) {throw '团队根目录必须为空，原有文件保留'}
    [ComsolCli.TeamStorage]::Ensure($dest)
    $probe=[IO.File]::Create((Join-Path $dest ('TEMP_'+[guid]::NewGuid().ToString('N'))),4096,[IO.FileOptions]::DeleteOnClose)
    $probe.Dispose()
    $dest
}
function New-TeamProfile([string]$name,[string]$owner,[string]$centerPair='',[string]$storage='') {
    Initialize-TeamRuntime
    if (Read-Team) { throw '此账户已配置团队' }
    $id=[guid]::NewGuid().ToString('N')
    $local=[guid]::NewGuid().ToString('N')
    $member=[pscustomobject]@{Id=$local;Name=[ComsolCli.TeamStore]::Label($owner);Role='管理员';Enabled=$true}
    if (!$centerPair -and $member.Name -in '团队共享','管理中心','本机负责人') {throw '此名称已用于系统目录或角色'}
    if ($centerPair) {$member.Role='负责人';$storage=Initialize-TeamRoot $storage}
    $c=[pscustomobject]@{
        Id=$id; Name=[ComsolCli.TeamStore]::Label($name);Local=$local;OwnerId=$(if (!$centerPair) {$local});Host=[Environment]::MachineName
        CenterPair=$centerPair; Revision=0;Members=@($member);Bindings=@();PairOwners=@();Roots=@();GroupPolicy=@();Quotas=@()
        Root=$storage;RootSelected=[bool]$centerPair;Expires='';Authority='';Hours=0
        Maintenance=$false;Licenses=0;MinMemoryMB=0;MinDiskMB=1024;Approval=$false
        AllowRush=$true;RushLimit=1;Burst=2;Protect=12;Visibility=0;Notify=$true
    }
    Save-Team $c '创建团队配置'
    $c
}
function Get-TeamOwnerId($c) {
    if ($c.OwnerId) {return $c.OwnerId}
    if (!$c.CenterPair) {return $c.Local}
}
# The center owns a member on the roster, but keeps the stable "center"
# workspace on each worker. Older profiles have the original grants.
function Get-CenterAccess($c) {
    $grant=$c.CenterAccess
    $member=if ($c.CenterPair) {$grant.Member} else {$c.Local}
    if (!$grant) { $grant=@{Mask=7;Agent=16} }
    @{Member=$member;Mask=[int]$grant.Mask;Agent=[int]$grant.Agent}
}
function Get-TeamActor($c,[string]$pair) {
    if (!$c) {return}
    if ($c.Dissolved -and $pair) {
        if ($pair -ceq $c.CenterPair) {return [pscustomobject]@{Id='center';Name='管理中控';Role='已解散';Mask=1;Agent=0}}
        return
    }
    if (!$pair) { $id=$c.Local }
    elseif ($pair -ceq $c.CenterPair) {
        if (!$c.Expires -or [datetimeoffset]::Parse($c.Expires) -le [datetimeoffset]::UtcNow) {return [pscustomobject]@{Id='center';Role='待同步';Name='管理中心';Mask=1;Agent=0}}
        $grant=Get-CenterAccess $c
        $person=$c.Members | Where-Object Id -CEQ $grant.Member | Select-Object -First 1
        $name=if ($person) {$person.Name} else {'管理中心'}
        return [pscustomobject]@{Id='center';Role='管理员';Name=$name;Mask=$grant.Mask;Agent=$grant.Agent}
    }
    else {
        if ($c.CenterPair -and (!$c.Expires -or [datetimeoffset]::Parse($c.Expires) -le [datetimeoffset]::UtcNow)) {return}
        $binding=$c.Bindings | Where-Object Pair -CEQ $pair | Select-Object -First 1
        if (!$binding) {return}
        $id=$binding.Member
    }
    $m=$c.Members | Where-Object { $_.Id -ceq $id -and $_.Enabled } | Select-Object -First 1
    if (!$m) {return}
    $mask=7;$agent=0
    if ($pair) {$mask=[int]$binding.Mask -band 7;$agent=[int]$binding.Agent -band 31}
    [pscustomobject]@{Id=$id;Name=$m.Name;Role=$m.Role;Mask=$mask;Agent=$agent;Pair=$pair}
}
function Get-TeamGroups($c) {
    $groups=[ComsolCli.CpuGroups]::Topology()
    $sizes=[ComsolCli.TeamStore]::Physical($groups.Count)
    foreach($g in $groups) {
        $row=[ComsolCli.TeamGroup]@{Id=$g.Id;Logical=$g.Count;Physical=$sizes[$g.Id]}
        $override=$c.GroupPolicy | Where-Object Id -EQ $g.Id | Select-Object -First 1
        if ($override) { $row.Limit=$override.Limit;$row.Extra=$override.Extra }
        $row
    }
}
function Get-TeamMemberRoot($c,[string]$id,[string]$kind='Root') {
    if ($id -cnotmatch '^(center|[a-f0-9]{32})$') {throw '无效的成员标识'}
    $spec=$c.Roots | Where-Object Id -CEQ $id | Select-Object -First 1
    if ($spec.$kind) {return $spec.$kind}
    if ($spec.Root) {return $spec.Root}
    [IO.Path]::Combine($c.Root,'成员',$id)
}
function Get-TeamPlan($c,$queue,$rows=@{}) {
    $durations=@{}
    foreach ($j in $queue) {
        if ($j.status -eq 'done' -and $j.duration -gt 0) { $durations["$($j.displayName)|$($j.mode)|$($j.ownerId)"]=[double]$j.duration }
    }
    $tasks=[ComsolCli.TeamTask[]]@(foreach($j in $queue) {
        if (!$j.teamKey) {continue}
        $t=[ComsolCli.TeamTask]@{Key=$j.teamKey;Owner=$j.ownerId;Status=$j.status;Rank=[int]$j.teamRank;Paused=[bool]$j.paused
            Exclusive=[bool]$j.exclusive;Urgent=[long]$j.urgent;Created=[datetimeoffset]::Parse($j.created).UtcTicks;Cores=[int]$j.cores}
        if ($null -ne $j.requestedCpuGroup) {$t.Group=$j.requestedCpuGroup}
        if ($j.started) { $t.Start=[datetimeoffset]::Parse($j.started).UtcTicks }
        if ($j.status -eq 'running') {
            if ($null -ne $j.cpuGroup) {$t.Group=$j.cpuGroup}
            $t.Rule=$j.teamRule
            $r=$rows[$j.teamKey]
            if ($r) {$t.Remaining=$r.Eta;$t.NeedsExport=$j.mode -eq 'solve' -and !$r.Export}
        }
        $estimate=$durations["$($j.displayName)|$($j.mode)|$($j.ownerId)"]
        if ($estimate) {$t.Estimate=$estimate}
        $t
    })
    [ComsolCli.TeamPlan]::Order($tasks,[ComsolCli.TeamGroup[]]@(Get-TeamGroups $c),[datetime]::UtcNow.Ticks,$c.Protect,$c.Burst,$c.Licenses)
}
function Get-TeamDispatch($c,$queue) {
    $map=@{}
    foreach($j in $queue){if($j.status -eq 'pending'){$map[$j.teamKey]=$j}}
    if (!$map.Count) {return}
    $available=if ($c.MinMemoryMB) {[long]((Get-CimInstance Win32_OperatingSystem -ErrorAction Stop).FreePhysicalMemory / 1024)}
    foreach ($t in Get-TeamPlan $c $queue) {
        $j=$map[$t.Key]
        $why=if ($c.Maintenance) {'维护中'} elseif ($t.Paused) {'已暂停'} elseif (!$t.Ready) {$t.Wait}
        elseif ($c.MinMemoryMB -and $available -lt $c.MinMemoryMB) {'等待内存'}
        elseif (@(foreach ($path in $j.resultDir,$j.solvedFile) {
            if ($path -and [IO.DriveInfo]::new([IO.Path]::GetPathRoot($path)).AvailableFreeSpace -lt (1MB*$c.MinDiskMB)) { $path }
        }).Count) {'等待磁盘空间'}
        if ($why) { Set-JobWaitReason $j $why;continue }
        $j.requestedCpuGroup=$t.Chosen;$j.cores=$t.Allocated
        Set-JobProp $j 'teamRule' $t.Rule
        if ($t.Rule) {Set-JobProp $j 'ruleTime' (Get-Date -Format 'MM-dd HH:mm')}
        $j
    }
}
function Get-TeamRevision($q) {
    $text=(@(foreach($j in $q){if ($j.teamKey -and $j.status -in 'running','pending'){"$($j.teamKey)/$($j.status)/$($j.teamRev)"}}) -join '-')
    Get-WorkspaceJobId $text
}
function Set-TeamOrder($c,$actor,$cmd) {
    $lock=Enter-StateWrite
    try {
        $q=@(Get-Queue)
        if ((Get-TeamRevision $q) -cne $cmd.Rev) {throw '队列已经变化，请刷新后重试'}
        $admin=$actor.Role -in '管理员','负责人'
        if ($actor.Id -ceq 'center' -and $c.CenterAccess.Member) {
            $admin=($c.Members | Where-Object Id -CEQ $c.CenterAccess.Member).Role -eq '管理员'
        }
        if (!($actor.Mask -band 2)) {throw '没有作业管理权限'}
        $targets=@($q | Where-Object {$_.teamId -ceq $c.Authority -and $_.teamKey -and $_.teamKey -cin @($cmd.Keys)})
        if (!$targets.Count -or $targets.Count -ne @($cmd.Keys).Count) {throw '作业已变化'}
        foreach($j in $targets){
            if (!$admin -and $actor.Id -cne $j.ownerId) {throw '无权操作其他成员的作业'}
            if ($j.status -ne 'pending' -and !($cmd.Op -eq '取消' -and $j.status -eq 'running')) {throw '作业已启动或结束'}
            if (!$admin -and $cmd.Op -notin '加急','撤回','取消','换组') {throw '需要调度权限'}
            switch ($cmd.Op) {
                '加急' {
                    if (!$c.AllowRush -or $j.urgent -or $j.approval) {throw '无法重复加急或未开放加急'}
                    if (@($q | Where-Object {$_.ownerId -ceq $j.ownerId -and $_.status -in 'running','pending' -and ($_.urgent -or $_.approval)}).Count -ge $c.RushLimit) {throw '已达本人的加急上限'}
                    if ($c.Approval -and !$admin) {$j.approval=$true} else {$j.urgent=[datetime]::UtcNow.Ticks}
                }
                '批准' {if(!$j.approval){throw '没有待审批的加急'};$j.approval=$false;$j.urgent=[datetime]::UtcNow.Ticks}
                '撤回' {$j.urgent=0;$j.approval=$false}
                '暂停' {$j.paused=$true}
                '恢复' {$j.paused=$false;$j.teamRank=0}
                '换组' {
                    if ($cmd.Group -eq -1){$j.requestedCpuGroup=$null}
                    elseif ($cmd.Group -in [ComsolCli.CpuGroups]::Topology().Id) {$j.requestedCpuGroup=[int]$cmd.Group}
                    else {throw '处理器组不可用'}
                }
                '取消' {
                    if ($j.status -eq 'running') {
                        if ($targets.Count -ne 1) {throw '运行中的作业须单独终止'}
                        [IO.File]::WriteAllText((Join-Path $j.jobDir 'killed'),'')
                    } else {$j.status='killed'}
                }
                '排序' { }
                default {throw '未知调度请求'}
            }
            Set-JobProp $j 'ruleActor' $actor.Name
            Set-JobProp $j 'ruleTime' (Get-Date -Format 'MM-dd HH:mm')
            $j.teamRev++
        }
        if ($cmd.Op -eq '排序') {
            $order=[Collections.Generic.List[string]]::new()
            foreach ($t in Get-TeamPlan $c $q) {if ($t.Key -cnotin $cmd.Keys) {$order.Add($t.Key)}}
            $pos=if (!$cmd.Before) {$order.Count} else {$order.IndexOf($cmd.Before)}
            if ($pos -lt 0){throw '目标位置已变化'}
            $order.InsertRange($pos,[string[]]$cmd.Keys)
            foreach($j in $q){if ($j.status -eq 'pending') {$j.teamRank=1+$order.IndexOf($j.teamKey)}}
        }
        Save-Queue $q
        $script:TeamDb.Write('op/'+[guid]::NewGuid().ToString('N'),'',$cmd.Rev,("$($actor.Name)  $($cmd.Op)  "+($targets.id -join '、')))
    } finally {$lock.Dispose()}
}
function Get-TeamDof($job) {
    foreach ($log in 'solve.log','driver.log') {
        $d=[ComsolCli.DofReader]::Read([IO.Path]::Combine($job.jobDir,$log))
        if ($d) {return $d}
    }
    '—'
}
