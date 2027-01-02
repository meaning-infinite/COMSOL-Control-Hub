#requires -Version 5.1
function Get-TeamSnapshot($c,$actor,[int]$page=0,$filter=$null) {
    if (!$actor) {throw '未授权'}
    if ($actor.Role -eq '已解散') {return @{TeamId=$c.Authority;Dissolved=$true;Me='center';Bound=$false;Groups=@();Jobs=@()}}
    if ($actor.Role -eq '待同步') {
        return @{UnlimitedLease=1;TeamId='';Renew=$c.Authority;Me='center';Host=$c.Host;Name=$c.Name;Jobs=@();Groups=@();Bound=$false}
    }
    $console=!$c.CenterPair -and $actor.Id -ceq $c.Local
    $admin=$console -or $actor.Role -in '管理员','负责人'
    $managed=[bool]$c.CenterPair
    $q=@(if ($managed) {Get-Queue | Where-Object {$_.teamKey -and $_.teamId -ceq $c.Authority}})
    $active=@($q | Where-Object status -In 'running','pending')
    $ended=@($q | Where-Object status -NotIn 'running','pending')
    [array]::Reverse($ended)
    $rows=@{};$map=@{}
    foreach ($j in $active) {
        $map[$j.teamKey]=$j
        $rows[$j.teamKey]=ConvertTo-TerminalRow $j
    }
    $plan=@(if ($managed) {Get-TeamPlan $c $q $rows})
    $index=@{};foreach($t in $plan){$index[$t.Key]=$t}
    $sorted=@($active | Where-Object status -EQ running)+@(foreach($t in $plan){$map[$t.Key]})+$ended
    $private=!$admin -and $c.Visibility -eq 2
    if ($private) {$sorted=@($sorted | Where-Object ownerId -CEQ $actor.Id)}
    if ($filter.Owner -eq '#mine') {$sorted=@($sorted | Where-Object ownerId -CEQ $actor.Id)}
    elseif ($filter.Owner) {$sorted=@($sorted | Where-Object ownerId -CEQ $filter.Owner)}
    if ($filter.Search) {
        $terms=@{running='运行 求解 导出';pending='排队 等待';done='已完成';failed='失败';killed='终止 取消'}
        $sorted=@(foreach ($item in $sorted) {
            $label=if ($admin -or $actor.Id -ceq $item.ownerId -or !$c.Visibility) {$item.displayName}
            $text="$($c.Host) $($item.ownerName) $label $($item.created) $($item.status) $($terms[$item.status])"
            if ($text.IndexOf([string]$filter.Search,[StringComparison]::OrdinalIgnoreCase) -ge 0){$item}
        })
    }
    $page=[math]::Min($page,[math]::Max(0,[int][math]::Floor(($sorted.Count-1)/80)))
    $names=@{}
    foreach($person in $c.Members){$names[$person.Id]=$person.Name}
    $centerGrant=Get-CenterAccess $c
    $ownerId=Get-TeamOwnerId $c
    if ($centerGrant.Member) {$names['center']=$names[$centerGrant.Member]}
    $view=@{TeamId=$c.Authority;Name=$c.Name;Host=$c.Host;Me=$actor.Id;Role=$actor.Role;Admin=$admin
        Rev=Get-TeamRevision $q;Version=$c.Revision;Running=@($active | Where-Object status -EQ running).Count
        Pending=$plan.Count;Page=$page;Total=$sorted.Count;Today=0;Notify=$c.Notify;Bound=[bool]$c.Authority
        Center=(!$managed);ShareActivity=($c.ShareActivity -ne $false);Members=@();Pairs=@();Log=@();Storage=@();Stats=@();Groups=@()
        Maintenance=$c.Maintenance;Approval=$c.Approval;Visibility=$c.Visibility;AllowRush=$c.AllowRush
        Licenses=$c.Licenses;MinMemoryMB=$c.MinMemoryMB;MinDiskMB=$c.MinDiskMB;Hours=$c.Hours;Burst=$c.Burst
        Protect=$c.Protect;RushLimit=$c.RushLimit;Time=(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')}
    $view.Dissolved=[bool]$c.Dissolved;$view.TeamJoin=1;$view.UnlimitedLease=1;$view.RootSelected=[bool]$c.RootSelected
    $view.Worker=$managed -and [bool]$c.Authority
    if (!$managed) {$view.TeamId=$c.Id}
    $view.Groups=@(if ($view.Worker) {foreach($g in Get-TeamGroups $c){
        $busy=@($active | Where-Object {$_.status -eq 'running' -and $_.cpuGroup -eq $g.Id}).Count
        @{Id=$g.Id;Logical=$g.Logical;Physical=$g.Physical;Slots=$g.Slots;Extra=$g.Extra;Busy=$busy}
    }})
    # The public timeline contains counts only. Build it before page and owner filters.
    $today=[datetime]::Today
    $view.Activity=@(foreach($i in 6..0){@{Day=$today.AddDays(-$i).ToString('yyyy-MM-dd');Done=0;Failed=0}})
    foreach ($item in $ended) {
        if (!$item.started -or $item.status -notin 'done','failed') {continue}
        $end=[datetimeoffset]::Parse($item.started).LocalDateTime.AddSeconds($item.duration)
        $dayIndex=6-($today-$end.Date).Days
        if ($dayIndex -lt 0 -or $dayIndex -gt 6) {continue}
        if ($item.status -eq 'done') {$view.Activity[$dayIndex].Done++} else {$view.Activity[$dayIndex].Failed++}
    }
    $view.Today=$view.Activity[6].Done
    if (!$admin -and !$view.ShareActivity) {$view.Activity=@();$view.Today=$null}
    $view.Jobs=@(foreach ($j in ($sorted | Select-Object -Skip ($page*80) -First 80)) {
        $t=$index[$j.teamKey];$r=$rows[$j.teamKey]
        if (!$r) {$r=ConvertTo-TerminalRow $j}
        $mine=$j.ownerId -ceq $actor.Id
        $visible=$admin -or $mine -or $c.Visibility -lt 2
        $name=if ($mine -or $admin -or !$c.Visibility) {$r.Name} else {'其他作业'}
        $owner=if ($names[$j.ownerId]) {$names[$j.ownerId]} else {$j.ownerName}
        $rule=if ($j.status -notin 'running','pending') {''} elseif ($j.approval) {'待审批'} elseif ($t) {$t.Rule} else {$j.teamRule}
        $group=if($t -and $t.Chosen -ge 0){$t.Chosen}else{$r.Group}
        if ($rule -eq '加急并行' -and $j.status -eq 'running' -and !@($view.Groups | Where-Object {$_.Id -eq $group -and $_.Busy -gt $_.Slots}).Count){$rule=''}
        $eta=if ($t -and $c.Maintenance){-1}elseif($t){$t.Delay}else{$r.Eta}
        $why=switch ($rule) {
            '加急并行' {'共享处理器组，可能降低当前计算速度'}
            '加急' {'优先使用可用位置'}
            '人工调度' {'管理员调整了队列顺序'}
            '等待保护' {'等待达到保护时长，优先安排'}
            '空闲回填' {'使用前序作业暂时无法使用的位置'}
            '资源预留' {'等待其他作业释放整组资源'}
            '已暂停' {'恢复后重新参加调度'}
            '待审批' {'等待管理员批准加急'}
        }
        $detail=if ($why) {("$why  $($j.ruleTime)  $($j.ruleActor)").Trim()}
        $dof=if ($visible -and ($mine -or $admin -or !$c.Visibility)) {Get-TeamDof $j} else {'—'}
        $id=Get-WorkspaceJobId $j.teamKey
        @{Key=$j.teamKey;Dir=$id;Mine=$mine;Name=$name;Owner=$owner;OwnerId=$j.ownerId;Status=$j.status;Stage=$r.Stage
            ComsolVersion=$j.comsolVersion;Group=$group;Rule=[string]$rule;Reason=$detail;Dof=[string]$dof;Created=$j.created;When=$r.When;Pct=$r.Pct;Elapsed=$r.Elapsed;Eta=$eta;Export=$r.Export
            Plus=([bool]$t.UnknownExport -or ($j.status -eq 'running' -and $j.mode -eq 'solve' -and !$r.Export))
            Ahead=[int]$t.Ahead;Position=[int]$t.Position;CanRead=$mine;Request=$(if($mine){$j.requestId})}
    })
    if ($admin) {
        $view.OwnerId=$ownerId
        $view.Members=@($c.Members | Where-Object Role -NE '负责人')
        if ($centerGrant.Member) {$view.CenterAccess=$centerGrant}
        $view.Joined=@(@($centerGrant.Member)+@($c.Bindings | Where-Object Pair -CIn @($script:TeamPairs.Id) | ForEach-Object Member) | Where-Object {$_} | Sort-Object -Unique)
        $view.Quotas=@($c.Quotas)
        $view.Root=$c.Root
        $view.Pairs=@($script:TeamPairs)
        $view.CanBind=$managed -and $actor.Id -in 'center',$c.Local,$ownerId
        $view.SelfAgent=$managed -and !$view.CanBind -and [bool]$actor.Pair
        if ($view.CanBind -or $view.SelfAgent) {
            # Never put the trusted management connection in the editable list.
            $view.Access=@(foreach($p in $script:TeamPairs) {
                if (!$p.Id -or $p.Id -ceq $c.CenterPair) {continue}
                if ($view.SelfAgent -and $p.Id -cne $actor.Pair) {continue}
                $binding=$c.Bindings | Where-Object Pair -CEQ $p.Id | Select-Object -First 1
                $origin=$c.PairOwners | Where-Object Pair -CEQ $p.Id | Select-Object -First 1
                @{Pair=$p.Id;Name=$(if ($binding) {$binding.Name} else {$p.Name});Host=$c.Host
                  Member=$binding.Member;Owner=$origin.Member;Mask=[int]$binding.Mask;Agent=[int]$binding.Agent
                  Version=$c.Revision;Target=''}
            })
        }
        $view.Log=@($script:TeamDb.History(0) | ForEach-Object { $_.Substring(0,[math]::Min($_.Length,320)) })
        $view.Storage=@($script:DiskRows)
        $view.Stats=@(foreach($entry in ($q | Group-Object ownerId)) {
            $hours=0.0;$cores=0.0;$wait=0.0;$started=0;$ok=0;$failed=0
            foreach($j in $entry.Group){
                if ($j.started) {
                    $started++;$start=[datetimeoffset]::Parse($j.started)
                    $wait+=($start-[datetimeoffset]::Parse($j.created)).TotalMinutes
                    $d=if ($j.status -eq 'running'){([datetimeoffset]::Now-$start).TotalHours}else{[double]$j.duration/3600}
                    $hours+=$d;$cores+=$d*$j.cores
                }
                if ($j.status -eq 'done') {$ok++}
                if ($j.status -eq 'failed') {$failed++}
            }
            $personId=if ($entry.Name -ceq 'center' -and $centerGrant.Member) {$centerGrant.Member} else {$entry.Name}
            @{Id=$personId;Started=$started;Done=$ok;Failed=$failed;WaitMinutes=$wait;Name=$entry.Group[-1].ownerName;Count=$entry.Count;Hours=[math]::Round($hours,2);Cores=[math]::Round($cores,2)
              Wait=[math]::Round($wait/[math]::Max(1,$started),1);Rate=$(if($ok+$failed){'{0:P0}' -f ($ok/($ok+$failed))}else{'—'})}
        })
    }
    $view
}
function Get-TeamWorkspaceJobs($state,$frame) {
    foreach ($r in $frame.Jobs) {
        if (!$r.Mine) {continue}
        @{Dir=$r.Dir;Name=$r.Name;Status=$r.Status;Stage=$r.Stage;When=$r.When;Group=$r.Group;Pct=$r.Pct
          Elapsed=$r.Elapsed;Eta=$r.Eta;Export=$r.Export;MonitorOnly=$false}
    }
}
function Test-TeamNumber($v,[int]$min,[int]$max) {
    if ([string]$v -notmatch '^\d+$' -or [long]$v -lt $min -or [long]$v -gt $max) {throw "数值需在 $min 到 $max 之间"}
    [int]$v
}
function Set-CenterAccess($c,$grant) {
    $owner=$c.Members | Where-Object {$_.Id -ceq $grant.Member -and $_.Enabled -and $_.Role -in '管理员','成员'}
    if (@($owner).Count -ne 1 -or !$owner) {throw '管理中控成员无效'}
    $mask=Test-TeamNumber $grant.Mask 1 7
    if (!($mask -band 1)) {throw '管理中控须保留查看权限以同步授权'}
    $access=@{Member=$owner.Id;Mask=$mask;Agent=(Test-TeamNumber $grant.Agent 0 31)}
    $c | Add-Member -NotePropertyName CenterAccess -NotePropertyValue $access -Force
}
function Invoke-TeamAction($c,$actor,$cmd,$state=$null) {
    if (!$actor) {throw '团队授权已失效'}
    $op=$cmd.Op
    if ($actor.Role -eq '待同步' -and $op -ne '同步') {throw '请先同步原团队授权'}
    if ($actor.Role -eq '已解散') {throw '团队已解散'}
    if ($op -eq '筛选') {
        if ([string]$cmd.Owner -cnotmatch '^(|#mine|center|[a-f0-9]{32})$' -or ([string]$cmd.Search).Length -gt 128){throw '筛选条件无效'}
        $state.Filter=@{Owner=[string]$cmd.Owner;Search=[string]$cmd.Search}
        $state.Page=0
        return
    }
    if ($op -eq '翻页') {$state.Page=Test-TeamNumber $cmd.Page 0 100000;return}
    if ($op -in '加急','撤回','取消','批准','暂停','恢复','换组','排序') {Set-TeamOrder $c $actor $cmd;return}
    $console=!$c.CenterPair -and $actor.Id -ceq $c.Local
    if (!$console -and $actor.Role -notin '管理员','负责人','待同步') {throw '需要管理权限'}
    if ($op -in '接收成员','解散') {
        if (!$c.CenterPair -or $actor.Id -cne 'center' -or !$c.Authority -or $cmd.Id -cne $c.Authority) {throw '仅限已认证的管理中控'}
        if ($op -eq '解散') {
            if (!$c.Dissolved) {
                $c | Add-Member -NotePropertyName Dissolved -NotePropertyValue $true -Force
                $c.Bindings=@();$c.Expires=[datetimeoffset]::UtcNow.ToString('o')
                Save-Team $c '团队已解散，停止接受新作业'
            }
            return
        }
        if ($c.Dissolved -or !$c.RootSelected -or $script:IncomingTeamLink -or $cmd.Code -cnotmatch '^NODE5\.CTUI27\.[A-Za-z0-9+/]{94}==$' -or
            !($c.Members | Where-Object {$_.Id -ceq $cmd.Member -and $_.Enabled -and $_.Id -cne $c.Local})) {throw '成员接入请求无效'}
        $script:IncomingTeamLink=$cmd
        return
    }
    if ($c.Dissolved) {throw '此团队已解散'}
    if ($op -eq '同步') {
        if (!$c.CenterPair -or $actor.Id -cne 'center' -or $cmd.Id -cnotmatch '^[0-9a-f]{32}$' -or ($c.Authority -and $c.Authority -cne $cmd.Id)) {throw '管理中心不匹配'}
        $c | Add-Member -NotePropertyName ShareActivity -NotePropertyValue ($cmd.ShareActivity -ne $false) -Force
        $c.Authority=$cmd.Id;$c.Name=[ComsolCli.TeamStore]::Label($cmd.Name)
        $c.Members=@($c.Members | Where-Object Id -CEQ $c.Local)
        foreach($m in $cmd.Members){
            if ($m.Id -cnotmatch '^[0-9a-f]{32}$' -or $m.Id -cin $c.Members.Id -or $m.Role -notin '管理员','成员') {throw '成员资料无效'}
            $c.Members+=@([pscustomobject]@{Id=$m.Id;Name=[ComsolCli.TeamStore]::Label($m.Name);Role=$m.Role;Enabled=[bool]$m.Enabled})
        }
        if ($cmd.OwnerId) {
            if (!($c.Members | Where-Object {$_.Id -ceq $cmd.OwnerId -and $_.Role -eq '管理员' -and $_.Enabled})) {throw '所有者资料无效'}
            $c | Add-Member -NotePropertyName OwnerId -NotePropertyValue $cmd.OwnerId -Force
        }
        if ($null -ne $cmd.CenterAccess) {Set-CenterAccess $c $cmd.CenterAccess}
        $c.Hours=Test-TeamNumber $cmd.Hours 0 168
        $c.Expires=if ($c.Hours) {[datetimeoffset]::UtcNow.AddHours($c.Hours).ToString('o')} else {[datetimeoffset]::MaxValue.ToString('o')}
        Save-Team $c ''
        return
    }
    if ($c.Revision -ne $cmd.Version) {throw '设置已变化，请重试'}
    switch($op) {
        '改名' {
            $label=[ComsolCli.TeamStore]::Label($cmd.Name)
            if ($c.CenterPair) {$c.Host=$label}
            elseif ($actor.Id -ceq $c.Local) {$c.Name=$label}
            else {throw '请在管理中心修改团队名称'}
        }
        '转让所有权' {
            if (!$console -or $c.Closing -or $cmd.TeamId -cne $c.Id -or $cmd.OwnerId -cne (Get-TeamOwnerId $c)) {throw '请在管理中控刷新后重试'}
            $next=$c.Members | Where-Object {$_.Id -ceq $cmd.Id -and $_.Enabled}
            if (!$next -or $next.Id -ceq $cmd.OwnerId) {throw '请选择其他已启用成员'}
            $next.Role='管理员'
            $c | Add-Member -NotePropertyName OwnerId -NotePropertyValue $next.Id -Force
            Save-Team $c "$($actor.Name)  转让所有权给 $($next.Name)"
            return
        }
        '成员' {
            if (!$console) {throw '请在管理中心管理成员'}
            $label=[ComsolCli.TeamStore]::Label($cmd.Name)
            if ($label -in '团队共享','管理中心','本机负责人') {throw '此名称已用于系统目录或角色'}
            if (@($c.Members | Where-Object {$_.Id -ne $cmd.Id -and $_.Name -eq $label}).Count){throw '成员重名'}
            if (!$cmd.Id) {
                $role=if ($cmd.Role) {[string]$cmd.Role} else {'成员'}
                if ($role -notin '成员','管理员'){throw '未知角色'}
                $c.Members+=@([pscustomobject]@{Id=[guid]::NewGuid().ToString('N');Name=$label;Role=$role;Enabled=($cmd.Enabled -ne $false)})
            }
            else {
                $m=$c.Members | Where-Object Id -CEQ $cmd.Id
                if (!$m -or $cmd.Role -notin '管理员','成员') {throw '未知成员或角色'}
                if ($m.Id -ceq (Get-TeamOwnerId $c) -and (!$cmd.Enabled -or $cmd.Role -ne '管理员')) {throw '请先转让团队所有权'}
                if ($m.Id -ceq $c.Local -and !$cmd.Enabled) {throw '请先迁移管理中控'}
                $m.Name=$label;$m.Role=$cmd.Role;$m.Enabled=[bool]$cmd.Enabled
            }
        }
        '中控权限' {
            if ($c.CenterPair -or $actor.Id -cne $c.Local -or $cmd.Member -cne $c.Local -or $cmd.Id -cne $c.Id -or $c.Closing) {
                throw '仅管理中控本机可修改本人权限'
            }
            Set-CenterAccess $c $cmd
        }
        '本人Agent' {
            if (!$c.CenterPair -or !$actor.Pair -or $actor.Role -ne '管理员' -or $actor.Pair -cne $cmd.Pair -or
                $actor.Pair -ceq $c.CenterPair -or $cmd.Member -cne $actor.Id) {throw '仅可调整本人的 Agent 权限'}
            $binding=$c.Bindings | Where-Object {$_.Pair -ceq $actor.Pair -and $_.Member -ceq $actor.Id}
            if (!$binding) {throw '请刷新设备授权'}
            $agent=Test-TeamNumber $cmd.Agent 0 15
            if (($agent -band 7 -band (-bnot [int]$binding.Mask)) -ne 0) {throw 'Agent 权限不能超出本人的作业权限'}
            $binding.Agent=([int]$binding.Agent -band 16) -bor $agent
            Save-Team $c "$($actor.Name)  修改本人 Agent 权限"
            return
        }
        '绑定' {
            if (!$c.CenterPair -or $actor.Id -notin 'center',$c.Local,(Get-TeamOwnerId $c) -or $cmd.Pair -ceq $c.CenterPair -or $cmd.Pair -cnotin @($script:TeamPairs.Id)) {throw '请选择本机已配对的控制端'}
            $bindings=@($c.Bindings | Where-Object Pair -CNE $cmd.Pair)
            if ($cmd.Member) {
                $m=$c.Members | Where-Object Id -CEQ $cmd.Member
                if (!$m -or $m.Id -ceq $c.Local) {throw '成员不存在'}
                $previous=$c.PairOwners | Where-Object Pair -CEQ $cmd.Pair
                if ($previous -and $previous.Member -cne $m.Id) {throw '为保护已有文件，请先解除设备配对并重新配对'}
                $device=[ComsolCli.TeamStore]::Label($cmd.Name)
                if ($device -in $bindings.Name) {throw '设备名称重复'}
                $bindings+=@([pscustomobject]@{Pair=$cmd.Pair;Member=$m.Id;Name=$device;Mask=(Test-TeamNumber $cmd.Mask 0 7);Agent=(Test-TeamNumber $cmd.Agent 0 31)})
                if (!$previous) {$c.PairOwners+=@([pscustomobject]@{Pair=$cmd.Pair;Member=$m.Id})}
            }
            $c.Bindings=$bindings
        }
        '配额' {
            if (!$c.CenterPair -or $cmd.Id -cnotin $c.Members.Id) {throw '请选择计算端成员'}
            $max=Test-TeamNumber $cmd.GB 0 1000000
            $warn=Test-TeamNumber $cmd.Warn 1 100
            $c.Quotas=@($c.Quotas | Where-Object Id -CNE $cmd.Id)
            if ($max) {$c.Quotas+=@([pscustomobject]@{Id=$cmd.Id;GB=$max;Warn=$warn})}
            $script:LastScan=$null
        }
        '处理器组' {
            if ($cmd.Group -notin [ComsolCli.CpuGroups]::Topology().Id){throw '处理器组不可用'}
            $c.GroupPolicy=@($c.GroupPolicy | Where-Object Id -NE $cmd.Group)+@([pscustomobject]@{Id=[int]$cmd.Group;Limit=(Test-TeamNumber $cmd.Limit 0 64);Extra=(Test-TeamNumber $cmd.Extra 0 64)})
        }
        '设置' {
            if (!$c.CenterPair){$c.Hours=Test-TeamNumber $cmd.Hours 0 168}
            if (!$c.CenterPair) {
                if ($null -ne $cmd.Notify) {$c.Notify=[bool]$cmd.Notify}
                $c | Add-Member -NotePropertyName ShareActivity -NotePropertyValue ($cmd.ShareActivity -ne $false) -Force
                Save-Team $c "$($actor.Name)  管理中心设置"
                return
            }
            foreach ($field in 'Maintenance','Approval','AllowRush','Notify') {$c.$field=[bool]$cmd.$field}
            foreach ($field in 'Licenses','MinMemoryMB','MinDiskMB') {$c.$field=Test-TeamNumber $cmd.$field 0 100000000}
            foreach ($field in 'Burst','Protect','RushLimit') {$c.$field=Test-TeamNumber $cmd.$field 1 10000}
            $c.Visibility=Test-TeamNumber $cmd.Visibility 0 2
        }
        default {throw '未知团队操作'}
    }
    Save-Team $c "$($actor.Name)  $op  $($cmd.Name)"
}
function Send-TeamAction($device,$cmd) {
    $q=[ComsolCli.WorkspaceRequest]::new()
    $q.Action=10;$q.RemotePath=ConvertTo-Json -InputObject $cmd -Depth 9 -Compress
    if (!$device.Link.Queue($q)) {throw '设备忙或不支持团队协议'}
}
