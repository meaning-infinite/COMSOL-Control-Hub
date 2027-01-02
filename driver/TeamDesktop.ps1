#requires -Version 5.1
. (Join-Path $PSScriptRoot 'TeamJoin.ps1')
function Get-TeamDiskRows($c) {
    if (!$script:DiskScan -or ($script:DiskScan.Done -and [datetime]::UtcNow -gt $script:ScanAt)) {
        $roots=[ordered]@{}
        foreach($member in @($c.Members)+@([pscustomobject]@{Id='center';Name='管理中心'})){
            foreach($kind in 'Root','Input','Output','Solved') {
                $folder=Get-TeamMemberRoot $c $member.Id $kind
                $roots[$folder]=$member.Name
            }
        }
        $roots[(Join-Path $c.Root '团队共享')]='团队共享'
        $script:DiskScan=[ComsolCli.TeamStorage]::Scan([string[]]$roots.Values,[string[]]$roots.Keys)
        $script:ScanAt=[datetime]::UtcNow.AddMinutes(5)
    }
    if (!$script:DiskScan.Done) {return}
    if ($script:DiskScan.Error) {throw $script:DiskScan.Error}
    if ($script:LastScan -eq $script:DiskScan){return}
    $volumes=@{}
    $script:DiskRows=@(
        foreach ($d in [IO.DriveInfo]::GetDrives()) {
            if ($d.DriveType -eq 'Fixed' -and $d.IsReady) {
                $vol=[ComsolCli.TeamStorage]::Volume($d.Name)
                if ($volumes[$vol]) {continue}
                $volumes[$vol]=$true
                @{Name=$d.Name;Total=$d.TotalSize;Used=($d.TotalSize-$d.TotalFreeSpace);Kind='磁盘';Info=('总计 {0:N1} GB  ·  剩余 {1:N1} GB  ·  {2:P0}' -f ($d.TotalSize/1GB),($d.AvailableFreeSpace/1GB),(1-$d.TotalFreeSpace/$d.TotalSize))}
            }
        }
        foreach($item in $script:DiskScan.Usage){
            $info='输入 {0:N2}  ·  解 {1:N2}  ·  结果 {2:N2}  ·  其他 {3:N2}  ·  90 天前 {4:N2} GB' -f ($item.Inputs/1GB),($item.Solved/1GB),($item.Results/1GB),($item.Other/1GB),($item.Stale/1GB)
            if($item.Errors){$info+="  ·  $($item.Errors) 项未统计"}
            $owner=($c.Members | Where-Object Name -EQ $item.Name | Select-Object -First 1).Id
            if ($owner) {
                $key="usage/$owner"
                $old=$script:TeamDb.Read($key)
                $day=Get-Date -Format yyyy-MM-dd
                $series=@(if ($old) {ConvertFrom-Json -InputObject $old | ForEach-Object {$_} | Where-Object Day -NE $day | Select-Object -Last 29})
                if ($series.Count){$info+=('  ·  自 {0} 起 {1:+0.00;-0.00;0} GB' -f $series[0].Day,(($item.Total-$series[0].Bytes)/1GB))}
                $series+=@(@{Day=$day;Bytes=$item.Total})
                $script:TeamDb.Write($key,$old,(ConvertTo-Json -InputObject $series -Compress),'')
                $quota=$c.Quotas | Where-Object Id -CEQ $owner
                if ($quota){
                    $pct=$item.Total/1GB/$quota.GB
                    $alert=if ($pct -ge 1){'已达配额'}elseif ($pct*100 -ge $quota.Warn){'接近配额'}else{'配额'}
                    $info=('{0} {1} GB  ·  {2:P0}  ·  ' -f $alert,$quota.GB,$pct)+$info
                }
            }
            @{Id=$owner;Name=$item.Name;Used=$item.Total;Total=($script:DiskScan.Usage | Measure-Object Total -Sum).Sum;Kind='成员';Info=$info}
        }
    )
    $script:LastScan=$script:DiskScan
}
function Set-TeamRoot($c,$cmd) {
    if ($cmd.Id -notin $c.Members.Id -or $cmd.Kind -notin 'Root','Input','Output','Solved') {throw '请先选择成员'}
    $existing=Get-TeamMemberRoot $c $cmd.Id $cmd.Kind
    $dest=[IO.Path]::GetFullPath([string]$cmd.Path).TrimEnd('\')
    [ComsolCli.TeamStorage]::Separate($existing,$dest)
    foreach($m in $c.Members){
        foreach($kind in 'Root','Input','Output','Solved') {
            [ComsolCli.TeamStorage]::Separate((Get-TeamMemberRoot $c $m.Id $kind),$dest)
        }
    }
    foreach ($path in $ScriptDir,$StateDir,(Join-Path $c.Root '团队共享'),(Get-TeamMemberRoot $c 'center')) {
        [ComsolCli.TeamStorage]::Separate($path,$dest)
    }
    if ([IO.Directory]::Exists($dest) -and [IO.Directory]::GetFileSystemEntries($dest).Count -and !$cmd.Migrate){throw '请选择空目录'}
    if ($cmd.Migrate) {
        if (@(Get-Queue | Where-Object {$_.ownerId -eq $cmd.Id -and $_.status -in 'running','pending','failed','disconnected'}).Count){throw '有活动或未完整导出的作业，请稍后迁移'}
        if ($cmd.Kind -ne 'Root' -and $existing -eq (Get-TeamMemberRoot $c $cmd.Id)) {throw '来源尚未分盘，请先迁移整个成员目录'}
        $script:Migration=[ComsolCli.TeamStorage]::Migrate($existing,$dest)
        $script:MigrationCmd=$cmd;$script:MigrationPhase='copy'
        return
    }
    [ComsolCli.TeamStorage]::Ensure($dest)
    Set-TeamMapping $c $cmd.Id $cmd.Kind $dest
}
function Set-TeamMapping($c,$id,$kind,$dest) {
    $spec=$c.Roots | Where-Object Id -CEQ $id
    if (!$spec) {
        $spec=[pscustomobject]@{Id=$id;Root='';Input='';Output='';Solved=''}
        $c.Roots+=@($spec)
    }
    $spec.$kind=$dest
    Save-Team $c "目录变更 $id $kind"
    $script:DiskScan=$null
}
function Complete-TeamCopy($c) {
    $task=$script:Migration;$cmd=$script:MigrationCmd
    if ($task.Error) {throw $task.Error}
    $lock=Enter-StateWrite
    try {
        $q=@(Get-Queue)
        if ((Get-TeamMemberRoot $c $cmd.Id $cmd.Kind) -ne $task.Source) {throw '原目录已变更，请重新检查'}
        foreach($j in $q) {
            if ($j.ownerId -ne $cmd.Id){continue}
            if ($j.status -notin 'done','killed') {throw '迁移期间新增作业，请稍后重试'}
            foreach($field in 'jobDir','model','resultDir','solvedFile','outDir','archivedSource') {
                $path=[string]$j.$field
                if ($path.StartsWith($task.Source+'\',[StringComparison]::OrdinalIgnoreCase)){
                    $j.$field=$task.Target+$path.Substring($task.Source.Length)
                }
            }
        }
        Save-Queue $q
        Set-TeamMapping $c $cmd.Id $cmd.Kind $task.Target
        $script:MigrationPhase='confirm'
    } finally {$lock.Dispose()}
}
# Remember grants before sending them. A disconnected worker with an unlimited
# grant must acknowledge revocation before its center can be removed.
function Get-UnlimitedWorkers($c) {
    $raw=$script:TeamDb.Read("leases/$($c.Id)")
    if ($raw) {$raw.Split(',') | Where-Object {$_}}
}
# Retain the last confirmed membership per paired worker across disconnects.
# This is display data only. Never use it for authorization or dispatch.
function Get-CenterJoined($hub,$c) {
    $c.Local
    foreach ($e in $hub.Devices.Values) {
        if (!$e.Link.Personal -or $e.Id -eq 'local') {continue}
        $peer=$e.State.Frame.Team
        $key="joined/$($c.Id)/$($e.Id)"
        $old=$script:TeamDb.Read($key)
        if ($e.Link.Online -and $peer.TeamId -ceq $c.Id -and $peer.Me -ceq 'center' -and $peer.CanBind) {
            $ids=@($peer.Access.Member | Where-Object {$_ -cin $c.Members.Id} | Sort-Object -Unique)
            $record=$ids -join ','
            if ($old -cne $record) {$script:TeamDb.Write($key,$old,$record,'')}
            $ids
        } elseif ($old -and $e.Link.Paired -and !$peer.Dissolved -and (!$peer.TeamId -or $peer.TeamId -ceq $c.Id)) {
            $old -split ','
        }
    }
}
function Set-UnlimitedWorker($c,$id,[bool]$active) {
    $key="leases/$($c.Id)"
    $raw=$script:TeamDb.Read($key)
    $ids=@($raw -split ',' | Where-Object {$_})
    if (($id -cin $ids) -eq $active) {return}
    if ($active) {$ids+=$id} else {$ids=@($ids | Where-Object {$_ -cne $id})}
    $script:TeamDb.Write($key,$raw,($ids -join ','),'')
}
function Test-TeamTaskRunning([string]$taskName) {
    if ($taskName -cnotmatch '^ComsolHubTeam-[a-f0-9]{32}$') {return $false}
    $tasks=New-Object -ComObject Schedule.Service
    $tasks.Connect()
    return ($tasks.GetFolder('\').GetTask($taskName).State -eq 4)
}
function Test-TeamServiceReady {
    if (!$script:TeamManaged) {return $false}
    try {
        if ($script:TeamLogonTask) {
            if (!(Test-TeamTaskRunning $script:TeamLogonTask)) {return $false}
        } elseif ((Get-Service -Name ComsolHubTeam -ErrorAction Stop).Status -ne 'Running') {return $false}
        $handle=[IO.File]::Open((Join-Path $StateDir 'team-worker.lock'),'Open','Read','Read')
        $handle.Dispose()
        return $false
    } catch [IO.IOException] {return (($_.Exception.GetBaseException().HResult -band 65535) -in 32,33)}
    catch {return $false}
}
# One short-lived, local diagnostic channel per UAC attempt. Its contents are
# display-only. Installation success still requires exit code, registration and lock.
function New-TeamDiagnosticMap([string]$name) {
    $acl=[IO.MemoryMappedFiles.MemoryMappedFileSecurity]::new()
    $acl.SetAccessRuleProtection($true,$false)
    $user=[Security.Principal.WindowsIdentity]::GetCurrent().User
    $admins=[Security.Principal.SecurityIdentifier]::new('S-1-5-32-544')
    foreach ($sid in $user,$admins) {
        $acl.AddAccessRule([Security.AccessControl.AccessRule[IO.MemoryMappedFiles.MemoryMappedFileRights]]::new($sid,'ReadWrite','Allow'))
    }
    [IO.MemoryMappedFiles.MemoryMappedFile]::CreateNew($name,16384,'ReadWrite','None',$acl,'None')
}
function New-TeamInstallerArguments([string]$file,[string]$channel,[bool]$passwordless=$false) {
    # UAC starts a separate Windows PowerShell session. Scope RemoteSigned to
    # that session only. Machine-wide settings are never changed.
    if ($channel -cnotmatch '^Local\\HubSetup-[0-9a-f]{32}$' -or $file -match '["\r\n]') {throw '安装参数无效'}
    $body={
        $ErrorActionPreference='Stop'
        $r=@{Stage=29;Step='加载 TeamMachine.ps1'}
        try {
            & '__FILE__' -Mode Connect -ClientPid __PID__ -Report $r __LOGIN__
            if (!$?) {if ($LASTEXITCODE) {exit $LASTEXITCODE};exit 1}
            exit 0
        } catch {
            $err=$_
            $rc=$r.Stage
            try {
                $e=$err.Exception.GetBaseException()
                $r.Type=$e.GetType().Name
                $r.HResult='0x{0:X8}' -f $e.HResult
                $r.Native=$e.NativeErrorCode
                $r.Line=$err.InvocationInfo.ScriptLineNumber
                $r.Id=$err.FullyQualifiedErrorId
                $r.Reason=$e.Message
                $r.Policy=[string](Get-ExecutionPolicy -ErrorAction SilentlyContinue)
                $r.Language=[string]$ExecutionContext.SessionState.LanguageMode
                if ($rc -eq 29) {
                    $r.MachinePolicy=[string](Get-ExecutionPolicy -Scope MachinePolicy -ErrorAction SilentlyContinue)
                    $r.UserPolicy=[string](Get-ExecutionPolicy -Scope UserPolicy -ErrorAction SilentlyContinue)
                    $r.ProcessPolicy=[string](Get-ExecutionPolicy -Scope Process -ErrorAction SilentlyContinue)
                }
                foreach ($key in 'Reason','Id') {
                    $v=[string]$r[$key]
                    $r[$key]=$v.Substring(0,[Math]::Min(640,$v.Length))
                }
                $map=[IO.MemoryMappedFiles.MemoryMappedFile]::OpenExisting('__CHANNEL__','ReadWrite')
                try {
                    $stream=$map.CreateViewStream(0,16384,'Write')
                    try {
                        $bytes=[Text.Encoding]::UTF8.GetBytes(($r | ConvertTo-Json -Compress))
                        if ($bytes.Length -lt 16384) {$stream.Write($bytes,0,$bytes.Length)}
                    } finally {$stream.Dispose()}
                } finally {$map.Dispose()}
            } catch {}
            exit $rc
        }
    }
    $escaped=[Management.Automation.Language.CodeGeneration]::EscapeSingleQuotedStringContent($file)
    $option=if ($passwordless) {'-Passwordless'} else {''}
    $source=$body.ToString().Replace('__LOGIN__',$option).Replace('__CHANNEL__',$channel).Replace('__PID__',[string]$PID).Replace('__FILE__',$escaped)
    '-NoProfile -ExecutionPolicy RemoteSigned -WindowStyle Hidden -Command "& {'+$source+'}"'
}
function Read-TeamDiagnosticMap($map,$diag) {
    $stream=$map.CreateViewStream(0,16384,'Read')
    try {
        $bytes=[byte[]]::new(16384)
        $n=$stream.Read($bytes,0,$bytes.Length)
        $json=[Text.Encoding]::UTF8.GetString($bytes,0,$n).TrimEnd([char]0)
        if (!$json) {return}
        $r=$json | ConvertFrom-Json
        foreach ($key in 'Step','Type','HResult','Native','Line','Id','Reason','Policy','Language','MachinePolicy','UserPolicy','ProcessPolicy','Edition','Bits') {$diag[$key]=[string]$r.$key}
    } finally {$stream.Dispose()}
}
function Invoke-TeamDeployment($diag,[bool]$passwordless=$false) {
    $exe=Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
    $file=Join-Path $ScriptDir 'driver\TeamMachine.ps1'
    $diag.Step='检查计算账户'
    if (!$passwordless -and !$script:TeamManaged -and 'S-1-5-32-544' -in [Security.Principal.WindowsIdentity]::GetCurrent().Groups.Value) {
        throw '请使用非管理员计算账户打开 Hub，安装时再授权'
    }
    $diag.Step='启动 Windows 授权'
    $channel='Local\HubSetup-'+[guid]::NewGuid().ToString('N')
    $map=$null
    try {
        try {$map=New-TeamDiagnosticMap $channel} catch {$diag.Channel='诊断通道不可用'}
        $argsText=New-TeamInstallerArguments $file $channel $passwordless
        try {
            $installer=Start-Process -FilePath $exe -ArgumentList $argsText -Verb RunAs -WindowStyle Hidden -PassThru -ErrorAction Stop
        } catch {
            $e=$_.Exception.GetBaseException()
            $diag.Native=$e.NativeErrorCode;$diag.Reason=$e.Message;$diag.Type=$e.GetType().Name
            $diag.HResult='0x{0:X8}' -f $e.HResult
            if ($diag.Native -eq 1223) {throw '已取消 Windows 授权'}
            throw '无法启动 Windows 安装程序'
        }
        $diag.Step='启动安装脚本'
        try {$null=$installer.Handle;$installer.WaitForExit();$rc=$installer.ExitCode} finally {$installer.Dispose()}
        if ($rc -and $map) {
            try {Read-TeamDiagnosticMap $map $diag} catch {$diag.Channel='无法读取安装诊断'}
        }
        $rc
    } finally {if ($map) {$map.Dispose()}}
}
function Confirm-TeamDeployment([int]$exitCode) {
    switch ($exitCode) {
        0 {return}
        29 {throw 'PowerShell 未能加载安装脚本'}
        30 {throw '计算账户或安装目录检查失败'}
        31 {throw '请先结束其他 Hub 实例并等待现有作业完成'}
        33 {throw '计算账户授权未完成，请重试'}
        34 {throw '调度服务未就绪，请查看下方诊断'}
        default {throw ('安装程序异常退出，退出码 '+$exitCode)}
    }
}
function Protect-TeamDiagnostic([string]$text) {
    # Never copy commands, stack traces, form contents or credential data.
    $text=($text -split '[\r\n]')[0]
    if ($text -match 'password|passwd|credential|token\s*[:=]|密码|口令|密钥|凭据') {return '[已隐藏敏感信息]'}
    $text=$text -replace '(?:NODE5|HUB5|CTUI27)\.\S+','[邀请已隐藏]'
    $text=$text -replace '(?:[A-Za-z]:\\|\\\\)[^"''，。；]*?\.(?:ps1|exe|cs|json)\b','[文件路径已隐藏]'
    $text=$text -replace '(?:[A-Za-z]:\\|\\\\)[^"''，。；]*','[路径已隐藏]'
    $text=$text -replace '[\w.-]+\\[\w.$-]+','[账户已隐藏]'
    foreach ($item in $env:USERNAME,$env:COMPUTERNAME) {
        if ($item -and $item.Length -gt 2) {$text=$text -replace ('\b'+[regex]::Escape($item)+'\b'),'[已隐藏]'}
    }
    $text=$text -replace '[\x00-\x1f]',' '
    $text.Substring(0,[Math]::Min(300,$text.Length))
}
function Format-TeamDiagnostic($diag) {
    $lines=@(
        "COMSOL Hub $script:CliVersion  ·  $([DateTimeOffset]::Now.ToString('yyyy-MM-dd HH:mm:ss zzz'))"
        "Windows $([Environment]::OSVersion.Version)  ·  PowerShell $($PSVersionTable.PSVersion)"
        "阶段  $(Protect-TeamDiagnostic $diag.Step)"
        if ($null -ne $diag.ExitCode) {"退出码  $($diag.ExitCode)"}
        if ($diag.Reason) {"原因  $(Protect-TeamDiagnostic $diag.Reason)"}
        if ($diag.Edition) {"Windows  $($diag.Edition)  ·  安装进程 $($diag.Bits) 位"}
        if ($diag.Line -and $diag.ExitCode -in 30,31,33,34) {"位置  TeamMachine.ps1  L$($diag.Line)"}
        $codes=@(if ($diag.Type) {$diag.Type};if ($diag.Native) {"Win32 $($diag.Native)"};if ($diag.HResult) {"HRESULT $($diag.HResult)"})
        if ($codes.Count) {Protect-TeamDiagnostic ($codes -join '  ·  ')}
        if ($diag.Id -and $diag.Id -ne $diag.Reason) {"错误 ID  $(Protect-TeamDiagnostic $diag.Id)"}
        if ($diag.Policy -or $diag.Language) {"安装进程  $($diag.Policy)  $($diag.Language)"}
        if ($diag.ProcessPolicy) {
            "Process=$($diag.ProcessPolicy)  MachinePolicy=$($diag.MachinePolicy)  UserPolicy=$($diag.UserPolicy)"
        }
        if ($diag.ExitCode -and !$diag.Type) {
            '安装进程未返回详细错误'
            # The desktop may run under a different identity or process policy.
            # Never present its effective policy as that of the elevated process.
            try {
                $machine=Get-ExecutionPolicy -Scope MachinePolicy -ErrorAction Stop
                $local=Get-ExecutionPolicy -Scope LocalMachine -ErrorAction Stop
                "PowerShell  MachinePolicy=$machine  LocalMachine=$local"
            } catch {}
            try {"ComsolHubTeam  $((Get-Service -Name ComsolHubTeam -ErrorAction Stop).Status)"}
            catch {'ComsolHubTeam  未找到或无法读取'}
        }
        if ($diag.Channel) {$diag.Channel}
    )
    $lines -join [Environment]::NewLine
}
function Enable-TeamWorker($ui,$request,[bool]$passwordless=$false) {
    if (Test-TeamServiceReady) {return}
    $ui.SetWorkerStatus($request,'busy','正在配置调度服务，请完成 Windows 授权…')
    $diag=@{Step='配置调度服务'}
    try {
        $rc=Invoke-TeamDeployment $diag $passwordless
        $diag.ExitCode=$rc
        if ($null -eq $rc) {throw '未收到 Windows 安装结果'}
        Confirm-TeamDeployment $rc
        $diag.Step='核对注册信息'
        $installed=[IO.File]::ReadAllText($script:TeamMachine) | ConvertFrom-Json
        if ($installed.Path -ne $ScriptDir -or $installed.Sid -ne [Security.Principal.WindowsIdentity]::GetCurrent().User.Value) {
            throw '计算端注册信息不匹配，未接入'
        }
        # Switch the existing process to managed authorization before accepting a
        # single peer or any subsequent UI/Agent request. No personal queue fallback.
        $script:TeamLogonTask=[string]$installed.Task
        $script:TeamManaged=$true
        [ComsolCli.TerminalLink]::TeamManaged=$true
        $script:QueueFile=Join-Path $StateDir 'team-queue.json'
        $diag.Step='检查服务与独占锁'
        if (!(Test-TeamServiceReady)) {throw '服务尚未就绪，请稍后重试'}
    } catch {
        $e=$_.Exception.GetBaseException()
        $summary=$e.Message
        if ($diag.Step -eq '核对注册信息') {$summary='无法核对计算端注册信息'}
        if ($diag.ExitCode -eq 29 -and $diag.Policy -in 'Restricted','AllSigned' -and
            ($diag.MachinePolicy -in 'Restricted','AllSigned' -or $diag.UserPolicy -in 'Restricted','AllSigned')) {
            $summary='安装脚本受组策略限制，请联系站点管理员'
        }
        if ($diag.Native -eq 1069) {$summary='服务登录失败，可开启“始终免密”后重试'}
        if ($diag.Native -eq 1385) {$summary='缺少服务登录权限，可开启“始终免密”'}
        if ($diag.Native -eq 1326) {$summary='请使用账户密码，或开启“始终免密”'}
        if ($diag.Native -eq 1223) {$summary='已取消 Windows 管理员授权'}
        if (!$diag.Reason -and !$diag.ExitCode) {$diag.Reason=$e.Message}
        if (!$diag.Type -and !$diag.ExitCode) {
            $diag.Type=$e.GetType().Name
            $diag.HResult='0x{0:X8}' -f $e.HResult
        }
        $failure=[Exception]::new($summary)
        $failure.Data['InstallDiagnostic']=Format-TeamDiagnostic $diag
        throw $failure
    }
}
function Start-WorkerEnrollment($hub,$ui,$cmd,$c) {
    if ($cmd.Device -cne 'local' -or $ui.ActiveDeviceId -cne 'local' -or $c -or $hub.WorkerEnrollment) {throw '请在未接入团队的本机操作'}
    if ($cmd.Request -cnotmatch '^[0-9a-f]{32}$') {throw '接入请求无效'}
    $label=[ComsolCli.TeamStore]::Label($cmd.Name)
    if ($cmd.Code) {
        if ($cmd.Pair) {throw '请只选择一种接入方式'}
        try {[ComsolCli.TerminalLink]::CheckNodeInvite($cmd.Code)} catch {throw '请粘贴有效的计算端邀请'}
    } elseif (!$cmd.Pair -or $cmd.Pair -cnotin @($script:TeamPairs.Id)) {throw '请选择已配对的管理中控'}
    $root=Initialize-TeamRoot $cmd.Root
    if (!$script:TeamManaged -and @(Get-Queue | Where-Object status -In 'pending','running','disconnected').Count) {throw '请先等待本机作业完成'}
    Enable-TeamWorker $ui $cmd.Request ($cmd.Passwordless -eq $true)
    if (!(Test-TeamServiceReady) -or (Read-Team)) {throw '本机状态已变化，请重新打开接入窗口'}
    $ui.SetWorkerStatus($cmd.Request,'busy','正在连接管理中控…')
    $until=[datetime]::UtcNow.AddMinutes(3)
    if ($cmd.Code) {
        $d=New-TeamPeer $hub
        try {$d.Link.AcceptNode($cmd.Code)} catch {$d.Link.Dispose();throw '计算端邀请无效，请重新生成'}
        $d.Enroll=@{Name=$label;Root=$root;Until=$until;Request=$cmd.Request}
    } else {
        $c=New-TeamProfile $label '本机负责人' $cmd.Pair $root
        $c.Host=$label;Save-Team $c '已选择计算端根目录'
    }
    $hub.WorkerEnrollment=@{Request=$cmd.Request;Until=$until}
}
function Step-WorkerEnrollment($hub,$ui,$c) {
    $pending=$hub.WorkerEnrollment
    if (!$pending) {return}
    if ($c.CenterPair -and $c.RootSelected) {
        if (!$pending.RootApplied) {
            $script:WorkerRoot=$c.Root;$pending.RootApplied=$true
            $pending.Until=[datetime]::UtcNow.AddSeconds(12)
        }
        if ($c.Authority -and !$c.Dissolved -and $c.Expires -and [datetimeoffset]$c.Expires -gt [datetimeoffset]::UtcNow) {
            $ui.SetWorkerStatus($pending.Request,'ok','已接入管理中控')
            $hub.WorkerEnrollment=$null
            return
        }
        $ui.SetWorkerStatus($pending.Request,'busy','已配对，正在同步团队授权…')
    }
    if ([datetime]::UtcNow -gt $pending.Until) {
        if ($c.CenterPair) {
            $ui.SetWorkerStatus($pending.Request,'pending','等待中控授权')
        } else {$ui.SetWorkerStatus($pending.Request,'error','连接超时，请重新生成邀请')}
        $hub.WorkerEnrollment=$null
    }
}
function Step-TeamDesktop($hub,$ui) {
    $cmd=$null
    try {
        $json=$ui.TakeTeam()
        if ($json) {$cmd=$json | ConvertFrom-Json}
        $now=[datetime]::UtcNow
        if (!$json -and $now -lt $script:NextTeam -and $ui.ActiveDeviceId -eq $script:LastTeamId) {return}
        $script:NextTeam=$now.AddMilliseconds($(if ($hub.WorkerEnrollment){350}else{2000}))
        $script:LastTeamId=$ui.ActiveDeviceId
        $c=Read-Team
        Step-TeamLinks $hub $ui $c
        Step-WorkerEnrollment $hub $ui $c
        Step-TeamClosing $hub $ui $c
        $c=Read-Team
        $actor=Get-TeamActor $c ''
        $local=$hub.Devices['local'].State
        $device=$hub.Devices[$ui.ActiveDeviceId]
        if (!$device) {if ($cmd) {throw '设备连接已变化，请重新选择本机'};return}
        $script:TeamPairs=@(foreach($entry in $hub.Devices.Values){
            if($entry.Id -eq 'local' -or $entry.Link.Personal -or !$entry.Link.Workspace){continue}
            $id=$entry.Link.Workspace
            $binding=$c.Bindings | Where-Object Pair -CEQ $id
            @{Id=$id;Name=$(if($binding){$binding.Name}else{$entry.Name});Member=$binding.Member;Mask=[int]$binding.Mask;Agent=[int]$binding.Agent}
        })
        if ($json) {
            if ($cmd.Device -cne $ui.ActiveDeviceId) {throw '目标设备已变化，请重新操作'}
            $remote=$cmd.Device -ne 'local'
            if ($remote -and $cmd.Op -in '接入计算端','邀请成员','更新全部','加入团队','取消邀请','解散','设置根目录','退出团队') {throw '请切换到本机'}
            if ($c.Closing) {throw '正在解散团队，等待计算端确认'}
            if ($cmd.Op -eq '转让所有权' -and ($remote -or !$c -or $c.CenterPair -or
                ($cmd.Id -cne $c.Local -and !@(Get-CenterWorkers $hub $c | Where-Object {
                    $_.State.Frame.Team.CenterAccess -and $cmd.Id -cin $_.State.Frame.Team.Access.Member
                }).Count))) {throw '请确认接任者已在新版在线计算端完成绑定'}
            switch ($cmd.Op) {
                {$_ -in '邀请成员','接入计算端'} {Start-TeamOffer $hub $c $cmd;break}
                '取消邀请' {
                    if ($hub.Offer -and $cmd.Request -ceq $hub.Offer.Request -and !$hub.Offer.Link.Paired) {$hub.Offer.Link.Dispose();$hub.Offer=$null}
                }
                '加入团队' {
                    if ($script:TeamManaged -or $c) {throw '请在成员的控制端使用加入团队'}
                    Start-TeamJoin $hub $cmd
                }
                '更新全部' {Request-TeamUpdates $hub $c $ui}
                '解散' {
                    if (!$c -or $c.CenterPair -or $c.Revision -ne $cmd.Version -or $cmd.Name -cne $c.Name) {throw '请核对团队名称及版本'}
                    $workers=@(Get-CenterWorkers $hub $c)
                    foreach ($w in $workers) {
                        $frame=$w.State.Frame.Team
                        if (!$frame.TeamJoin -or $frame.Running -or $frame.Pending) {throw '请先升级在线计算端并排空作业'}
                    }
                    $targets=@(@($workers.Id)+@(Get-UnlimitedWorkers $c) | Where-Object {$_} | Sort-Object -Unique)
                    if ($targets.Count) {
                        $c | Add-Member -NotePropertyName Closing -NotePropertyValue $targets -Force
                        Save-Team $c '开始解散团队，停止续期'
                    }else{Remove-TeamCenter $c;$c=$null;$ui.Notify('团队已解散，离线授权到期后失效')}
                }
                '退出团队' {
                    if (!$c.CenterPair -or $c.Revision -ne $cmd.Version -or (!$c.Dissolved -and (!$c.Expires -or [datetimeoffset]::Parse($c.Expires) -gt [datetimeoffset]::UtcNow))) {throw '请先解散团队或等待授权过期'}
                    if (@(Get-Queue | Where-Object status -In 'running','pending','disconnected').Count) {throw '请先排空作业'}
                    Remove-TeamCenter $c;$c=$null
                }
                '设置根目录' {
                    if (!$c.CenterPair -or $c.RootSelected -or $c.Revision -ne $cmd.Version) {throw '仅用于旧版计算端首次选择目录'}
                    $c.Root=Initialize-TeamRoot $cmd.Root
                    $c | Add-Member -NotePropertyName RootSelected -NotePropertyValue $true -Force
                    Save-Team $c '选择团队根目录，原作业路径保留'
                    $script:DiskScan=$null
                }
                '创建' {
                    if ($script:TeamManaged -or $remote) {throw '请在管理员电脑上创建团队'}
                    $c=New-TeamProfile $cmd.Name $cmd.Owner
                }
                '接入' {Start-WorkerEnrollment $hub $ui $cmd $c;$c=Read-Team}
                '更换中心' {
                    if ($remote -or !$script:TeamManaged -or !$c.CenterPair -or !$c.Authority -or
                        $cmd.Version -ne $c.Revision -or $cmd.Pair -cnotin @($script:TeamPairs.Id) -or
                        $cmd.Pair -cin @($c.PairOwners.Pair) -or $cmd.Pair -ceq $c.CenterPair) {
                        throw '请在计算端选择新配对的管理电脑'
                    }
                    # Only the original team's database backup can renew this authority.
                    $c.CenterPair=$cmd.Pair
                    $c.Expires=''
                    Save-Team $c '本机负责人  更换管理中心，等待原团队同步'
                }
                '备份' {
                    if ($remote -or !$c) {throw '请在本机备份'}
                    $script:TeamDb.Backup($cmd.Path)
                }
                '设置' {
                    if ($remote) {Send-TeamAction $device $cmd;break}
                    Invoke-TeamAction $c $actor $cmd $local
                    if (!$cmd.ChangeStartup -or $c.CenterPair) {break}
                    $cmd | Add-Member -NotePropertyName Enabled -NotePropertyValue ([bool]$cmd.AutoStart) -Force
                    $key='HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
                    if ($cmd.Enabled){Set-ItemProperty -LiteralPath $key -Name ComsolHubTeam -Value ('"'+(Join-Path $ScriptDir 'ComsolHub.exe')+'"')}
                    else {Remove-ItemProperty -LiteralPath $key -Name ComsolHubTeam -ErrorAction SilentlyContinue}
                }
                '目录' {
                    if ($remote -or !$c -or $script:MigrationPhase){throw '请在计算端操作，或先完成当前迁移'}
                    Set-TeamRoot $c $cmd
                }
                '暂停复制' {if (!$remote -and $script:Migration){$script:Migration.Paused=!$script:Migration.Paused}}
                '保留' {if ($script:MigrationPhase -eq 'confirm'){$script:MigrationPhase='';$script:Migration=$null}}
                '删除原件' {
                    if ($remote -or $script:MigrationPhase -ne 'confirm') {throw '没有已校验的文件'}
                    $count=$script:Migration.RemoveVerified()
                    $ui.Notify("已删除 $count 个校验一致的原文件")
                    $script:MigrationPhase='';$script:Migration=$null
                }
                '定位' {
                    if ($remote -or !$script:DiskScan.Done){throw '请在对应计算端查看'}
                    $item=$script:DiskScan.Usage | Where-Object Name -EQ $cmd.Name | Select-Object -First 1
                    if ($item.Largest) {Start-Process explorer.exe -ArgumentList ('/select,"'+$item.Largest+'"')}
                }
                '下载' {
                    if (!$remote){throw '请选择远程设备'}
                    $q=[ComsolCli.WorkspaceRequest]::new();$q.Action=3;$q.Job=$cmd.Id
                    $q.LocalFolder=Get-WorkspaceDownloadRoot $device.Link $false
                    if (!$device.Link.Queue($q)){throw '设备正在传输，请稍后重试'}
                }
                '绑定' {
                    if ($cmd.Target) {
                        $worker=$hub.Devices[$cmd.Target]
                        $frame=$worker.State.Frame.Team
                        if ($remote -or !$c -or $c.CenterPair -or !$worker.Link.Online -or !$worker.Link.Personal -or
                            $frame.TeamId -cne $c.Id -or $frame.Me -cne 'center' -or !$frame.CanBind -or
                            $cmd.Pair -cnotin @($frame.Access.Pair) -or $frame.Version -ne $cmd.Version) {
                            throw '授权目标已变化或离线，请刷新后重试'
                        }
                        Send-TeamAction $worker $cmd
                    } elseif ($remote) {Send-TeamAction $device $cmd}
                    else {Invoke-TeamAction $c $actor $cmd $local}
                }
                default {
                    if ($remote){Send-TeamAction $device $cmd}
                    else { Invoke-TeamAction $c $actor $cmd $local }
                }
            }
            $actor=Get-TeamActor $c ''
            $script:NextTeam=$now
        }
        $note=''
        if ($script:MigrationPhase -eq 'copy') {
            $task=$script:Migration
            $speed=$task.Copied/[math]::Max(1,($now-$task.Started).TotalSeconds)
            $note='已校验 {0} 项   {1:N1} / {2:N1} MB   {3:N1} MB/s   约 {4:N0} 秒' -f $task.Files,($task.Copied/1MB),($task.Bytes/1MB),($speed/1MB),(($task.Bytes-$task.Copied)/[math]::Max(1,$speed))
            if ($task.Done) {
                $script:MigrationPhase=''
                Complete-TeamCopy $c
            }
        }
        if ($script:MigrationPhase -eq 'confirm') {$note="已校验 $($script:Migration.Files) 个文件，原文件仍保留"}
        $scope=if ($device.Id -ne 'local') {$device.State.Frame.Team.TeamId} elseif ($c.CenterPair) {$c.Authority} else {$c.Id}
        $devices=@(foreach($entry in $hub.Devices.Values) {
            if (!$entry.Link.Personal -or $entry.Id -eq 'local') {continue}
            $frame=$entry.State.Frame.Team
            if (!$frame -and !$entry.Link.Online -and $entry.Link.Paired) {
                if (!$entry.CacheRead) {
                    $entry.CacheRead=$true
                    $entry.TeamCache=Read-TeamCache $entry.Link
                }
                $frame=$entry.TeamCache
            }
            if (!$frame -or $frame.Dissolved -or (!$c -and $frame.Me -ceq 'center')){continue}
            if ($device.Id -eq $entry.Id -and !$scope) {$scope=$frame.TeamId}
            if ($c -and !$c.Closing -and !$c.CenterPair -and $entry.Link.Online -and $frame.Me -eq 'center' -and
                (!$frame.Renew -or $frame.Renew -ceq $c.Id) -and (!$frame.TeamId -or $frame.TeamId -ceq $c.Id) -and ($entry.SentRev -ne $c.Revision -or $now -gt $entry.TeamRenew -or $frame.Bound -eq $false)){
                try {
                    $hours=$c.Hours
                    if (!$hours -and !$frame.UnlimitedLease) {$hours=24}
                    if (!$hours) {Set-UnlimitedWorker $c $entry.Id $true}
                    elseif ($frame.Bound -and $frame.Hours -gt 0) {Set-UnlimitedWorker $c $entry.Id $false}
                    Send-TeamAction $entry @{Op='同步';Id=$c.Id;Name=$c.Name;Members=$c.Members;OwnerId=(Get-TeamOwnerId $c);CenterAccess=(Get-CenterAccess $c);Hours=$hours;ShareActivity=($c.ShareActivity -ne $false)}
                    $entry.TeamRenew=$now.AddMinutes(5);$entry.SentRev=$c.Revision
                } catch {$entry.TeamRenew=$now}
            }
            if (!$frame.TeamId -or ($scope -and $frame.TeamId -cne $scope) -or $frame.Center) {continue}
            @{Id=$entry.Id;Name=$frame.Host;Solvers=($entry.State.Frame.ComsolVersions -join ' · ');Limited=(!$c.Hours -and !$frame.UnlimitedLease);Version=$entry.Link.PeerVersion;Update=$entry.State.Frame.UpdateStatus;Running=$frame.Running;Pending=$frame.Pending;Online=$entry.Link.Online
              Team=$frame.Name;Groups=$frame.Groups;ShareActivity=($frame.Admin -or $frame.ShareActivity -ne $false);Activity=$frame.Activity;Today=$frame.Today;Maintenance=$frame.Maintenance}
        })
        if ($c.CenterPair -and $c.RootSelected) {Get-TeamDiskRows $c}
        if ($ui.ActiveDeviceId -eq 'local') {
            if ($c) {
                $v=Get-TeamSnapshot $c $actor $local.Page $local.Filter
            }else{$v=@{Name='';Pairs=$script:TeamPairs;Managed=$script:TeamManaged;Passwordless=[bool]$script:TeamLogonTask;ServiceReady=Test-TeamServiceReady}}
            if ($v.Worker) {
                $devices+=@(@{Id='local';Name=$v.Host;Running=$v.Running;Pending=$v.Pending;Online=$true;Groups=$v.Groups
                    Team=$v.Name;Activity=$v.Activity;Today=$v.Today;Maintenance=$v.Maintenance})
            }
            if (!$c -and !$script:TeamManaged -and $devices.Count) {
                $v.Name=if (@($devices.Team | Sort-Object -Unique).Count -eq 1) {$devices[0].Team} else {'我的团队'}
                $v.Role='控制端';$v.Controller=$true
            }
            if ($c -and !$c.CenterPair) {
                $v.Groups=@(foreach($d in $devices) {
                    if (!$d.Online){continue}
                    foreach($g in $d.Groups) {
                        @{Device=$d.Id;Host=$d.Name;Id=$g.Id;Logical=$g.Logical;Physical=$g.Physical;Slots=$g.Slots;Busy=$g.Busy;Extra=$g.Extra}
                    }
                })
                $v.CanBind=$true
                $v.Joined=@(Get-CenterJoined $hub $c | Sort-Object -Unique)
                $v.CenterPending=0
                $v.Access=@(foreach($e in $hub.Devices.Values){
                    $peer=$e.State.Frame.Team
                    if (!$e.Link.Personal -or !$e.Link.Online -or $peer.TeamId -cne $c.Id -or $peer.Me -cne 'center' -or !$peer.CanBind) {continue}
                    if ($peer.CenterAccess.Member -cne $c.Local -or $peer.CenterAccess.Mask -ne $v.CenterAccess.Mask -or
                        $peer.CenterAccess.Agent -ne $v.CenterAccess.Agent) {$v.CenterPending++}
                    foreach($pair in $peer.Access){
                        @{Target=$e.Id;Host=$peer.Host;Version=$peer.Version;Pair=$pair.Pair;Name=$pair.Name
                          Member=$pair.Member;Owner=$pair.Owner;Mask=$pair.Mask;Agent=$pair.Agent}
                    }
                })
                $v.Stats=@(foreach($e in $hub.Devices.Values){
                    $peer=$e.State.Frame.Team
                    if (!$e.Link.Online -or $peer.TeamId -cne $c.Id -or !$peer.Admin) {continue}
                    foreach ($s in $peer.Stats) {
                        $owner=if ($s.Id -eq 'center') {$c.Local}else{$s.Id}
                        @{Id=$owner;Count=$s.Count;Hours=$s.Hours;Cores=$s.Cores;WaitMinutes=$s.WaitMinutes;Started=$s.Started;Done=$s.Done;Failed=$s.Failed}
                    }
                })
                $v.Storage=@(foreach ($e in $hub.Devices.Values) {
                    $remoteView=$e.State.Frame.Team
                    if (!$e.Link.Online -or $remoteView.TeamId -cne $c.Id -or !$remoteView.Admin) {continue}
                    foreach($disk in $remoteView.Storage) {
                        @{Device=$e.Id;Name=($remoteView.Host+' / '+$disk.Name);Kind=$disk.Kind;Used=$disk.Used;Total=$disk.Total;Info=$disk.Info}
                    }
                })
            }
            $drives=@($v.Storage | Where-Object Kind -EQ '磁盘')
            if ($drives.Count) {
                # Windows PowerShell 5.1 的 Measure-Object 无法按属性名读取哈希表键。
                $sum=0L;$used=0L
                foreach ($drive in $drives) {
                    $sum+=[long]$drive.Total
                    $used+=[long]$drive.Used
                }
                $v.Storage=@(@{Name='全部磁盘';Kind='汇总';Used=$used;Total=$sum;Info=('共 {0} 卷  ·  总计 {1:N1} GB  ·  剩余 {2:N1} GB' -f $drives.Count,($sum/1GB),(($sum-$used)/1GB))})+@($v.Storage)
            }
            if ($c) {
                $v.AutoStart=[bool](Get-ItemProperty -LiteralPath 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name ComsolHubTeam -ErrorAction SilentlyContinue).ComsolHubTeam
                $v.Closing=[bool]$c.Closing
                $v.CanLeave=$c.CenterPair -and ($c.Dissolved -or ($c.Expires -and [datetimeoffset]::Parse($c.Expires) -le [datetimeoffset]::UtcNow))
            }
            if ($v.Center) {$v.Adapters=@(foreach($addr in [ComsolCli.TerminalLink]::TeamAdapters()) {@{Address=$addr.Address;Label=$addr.Label}})}
            $v.Migration=$script:MigrationPhase;$v.Note=$note
        }else{
            $v=$device.State.Frame.Team
            if ($c -and !$c.CenterPair -and $device.Link.Online -and $device.Link.Personal -and
                $v.Me -ceq 'center' -and $v.TeamId -ceq $c.Id -and $v.Admin -and !$v.CenterAccess) {
                # Older workers omit the center identity. Enrich only this desktop
                # copy so the old worker cannot appear to acknowledge a grant.
                $v=$v | Select-Object * -ExcludeProperty CenterAccess,OwnerId
                $v | Add-Member -NotePropertyName CenterAccess -NotePropertyValue @{Member=$c.Local;Mask=7;Agent=16}
                $v | Add-Member -NotePropertyName OwnerId -NotePropertyValue (Get-TeamOwnerId $c)
            }
            if (!$v -and !$device.Link.Online){$v=$device.TeamCache}
            if (!$v){$v=@{Name=''}}
        }
        if ($v.Notify -and $v.TeamId -and ($device.Id -eq 'local' -or $device.Link.Online)) {
            $running=@{}
            foreach ($job in $v.Jobs) {
                if (!$job.Mine) {continue}
                if ($job.Status -in 'running','pending') {$running[$job.Key]=$true}
                elseif ($device.TeamActive -and $device.TeamActive[$job.Key]) {
                    $ui.Notify("$($v.Host) · $($job.Name) · $($job.Stage)")
                }
            }
            $device.TeamActive=$running
        }
        $releases=if ($ui.ActiveDeviceId -eq 'local') {$script:ComsolReleases.Keys} else {$device.State.Frame.ComsolVersions}
        $default=if ($ui.ActiveDeviceId -eq 'local') {$script:DefaultRelease} else {$device.State.Frame.DefaultComsol}
        $pool=@(foreach ($node in $devices) {
            if ($node.Online -and $node.Id -ne 'local' -and !$node.Maintenance) {$hub.Devices[$node.Id].State.Frame.ComsolVersions}
        })
        $publisher=if ($c -and !$c.CenterPair -and !$c.Dissolved -and !$c.Closing -and $actor.Role -eq '管理员') {$c.Id} else {''}
        $payload=@{RecipePublisher=$publisher;RecipeWorker=[bool]$script:TeamManaged;Solvers=($releases -join '|');DefaultSolver=$default;Pool=(($pool | Sort-Object -Unique) -join '|');View=$v;Devices=$devices;LocalMembers=@($c.Members);Title=$c.Name;Device=$ui.ActiveDeviceId;Online=($ui.ActiveDeviceId -eq 'local' -or $device.Link.Online)}
        if ($ui.PSObject.Methods['SetTeamOffer']) {
            $code=[string]$hub.Offer.Link.TeamCode
            $ui.SetTeamOffer($(if($code){$hub.Offer.Request+'|'+$code}else{''}))
        }
        $ui.SetTeam(($payload | ConvertTo-Json -Compress -Depth 10))
    } catch {
        if ($cmd.Op -in '邀请成员','接入计算端') {
            $ui.SetOfferResult($cmd.Request,$_.Exception.GetBaseException().Message)
            return
        }
        if ($cmd.Op -eq '接入' -or $hub.WorkerEnrollment) {
            $rid=if ($cmd.Op -eq '接入') {$cmd.Request} else {$hub.WorkerEnrollment.Request}
            $failure=$_.Exception.GetBaseException()
            $summary=$failure.Message
            if ($failure.Data['InstallDiagnostic']) {$summary+=[string][char]30+$failure.Data['InstallDiagnostic']}
            $ui.SetWorkerStatus($rid,'error',$summary)
            if (!$cmd -or $hub.WorkerEnrollment.Request -eq $rid) {$hub.WorkerEnrollment=$null}
            if ($cmd.Op -eq '接入') {return}
        }
        $script:NextTeam=[datetime]::UtcNow.AddSeconds(3)
        $ui.Notify('团队 · '+$_.Exception.GetBaseException().Message)
    }
}

function Submit-TeamAuto($hub,$ui,$request,$catalog) {
    if ($request.Models.Count -ne 1) {throw '团队自动分配每次请选择一个本机模型，可连续提交'}
    $m=$catalog.Source[$request.Models[0]]
    $recipes=@(foreach($i in $request.Recipes){$catalog.Recipes[$i].Name})
    $profile=Read-Team
    $team=if ($profile.CenterPair) {$profile.Authority} else {$profile.Id}
    if (!$team -and !$request.Remote) {
        $teams=@(foreach ($d in $hub.Devices.Values) {
            if ($d.Link.Personal -and $d.Link.Online -and $d.State.Frame.Team.TeamId) {$d.State.Frame.Team.TeamId}
        })
        $teams=@($teams | Sort-Object -Unique)
        if ($teams.Count -eq 1) {$team=$teams[0]}
    }
    if ($request.Remote){
        $source=$hub.Devices[$request.DeviceId].State
        $team=$source.Frame.Team.TeamId
        $m=$source.Models[$request.Models[0]]
        if (!$m.Local) {throw '远程模型仅可提交至原计算端'}
        $model=$m.Key
        $recipes=@(foreach($i in $request.Recipes){$source.Recipes[$i]})
    }else{
        if ($request.Mode -eq 2) {$m=@($catalog.Solved+$catalog.Source)[$request.Models[0]]}
        $model=$m.FullName
    }
    if (!$team -or !$model -or ![IO.File]::Exists($model)) {throw '请在团队设备上选择本机模型'}
    if ($request.Mode -eq 1) {$recipes=@()}
    $size=[IO.FileInfo]::new($model).Length
    $choices=@(foreach($d in $hub.Devices.Values){
        $v=$d.State.Frame;$t=$v.Team
        if (!$d.Link.Personal -or !$d.Link.Online -or $t.TeamId -cne $team -or $t.Maintenance -or !$v.AllowUpload -or
            ($request.ComsolVersion -and $request.ComsolVersion -cnotin $v.ComsolVersions) -or
            $v.HubInstalling -or @($recipes|Where-Object {$_ -cnotin $v.Recipes}).Count -or (Get-AgentFrameAge $d.State) -gt 10000) {continue}
        $slots=0;$free=0
        foreach($g in $t.Groups){
            if($g.Physical -ge $ui.TeamCores){$slots+=$g.Slots;$free+=[math]::Max(0,$g.Slots-$g.Busy)}
        }
        if (!$slots){continue}
        $delay=0
        if ($free -le $t.Pending){
            $delay=($t.Jobs | Where-Object {$_.Status -eq 'running' -and $_.Eta -gt 0} | Measure-Object Eta -Minimum).Minimum
            if (!$delay) {$delay=3600}
            $delay*=(1+$t.Pending/$slots)
        }
        $transfer=if ($d.TeamSpeed){$size/$d.TeamSpeed}else{$size/10MB}
        [pscustomobject]@{Device=$d;Delay=$delay+$transfer;Free=$free;Idle=($v.Groups|Measure-Object Idle -Sum).Sum}
    })
    $best=$choices | Sort-Object Delay,@{Expression='Free';Descending=$true},@{Expression='Idle';Descending=$true} | Select-Object -First 1
    if (!$best){throw ("没有在线、授权且配方兼容的团队计算端"+$(if ($request.ComsolVersion) {" · 需要 COMSOL $($request.ComsolVersion)"}))}
    $target=$best.Device
    $q=[ComsolCli.WorkspaceRequest]::new()
    $q.ComsolVersion=$request.ComsolVersion
    $q.Action=2;$q.LocalFile=$model;$q.Mode=$request.Mode;$q.Group=-1;$q.Recipes=[string[]]$recipes;$q.Cores=$ui.TeamCores
    $q.RequestId=[guid]::NewGuid().ToString('N')
    if (!$target.Link.Queue($q)){throw '设备忙，请稍后再试'}
    $target.State.Stay=$request.StayOnCreate
    $ui.Notify("已发送至 $($target.State.Frame.Team.Host) · 等待回执")
}

function Save-TeamCache($link,$data,$state) {
    $id=$link.Workspace
    if ($id -cnotmatch '^[a-f0-9]{32}$'){return}
    $path=Join-Path $StateDir ("team-view-$id.bin")
    if ($data.Restricted) {
        if ([IO.File]::Exists($path)){[IO.File]::Delete($path)}
        $state.LastTeamCache=$null
        return
    }
    if ($state.LastTeamCache -and ([datetime]::UtcNow-$state.LastTeamCache).TotalSeconds -lt 60 -and $state.LastViewer -ceq $data.Team.Me -and $state.LastVersion -eq $data.Team.Version){return}
    $state.LastTeamCache=[datetime]::UtcNow;$state.LastViewer=$data.Team.Me;$state.LastVersion=$data.Team.Version
    $value=$data.Team | Select-Object Name,Host,Me,Time,Groups,Jobs,Running,Pending,Total,Page,TeamId,Expires,Activity,Today,Worker,Maintenance,ShareActivity
    $json=$value | ConvertTo-Json -Depth 6 -Compress
    $bytes=[Security.Cryptography.ProtectedData]::Protect([Text.Encoding]::UTF8.GetBytes($json),[Text.Encoding]::UTF8.GetBytes($id),'CurrentUser')
    [IO.File]::WriteAllBytes($path,$bytes)
}
function Read-TeamCache($link) {
    try {
        $id=$link.Workspace
        if ($id -cnotmatch '^[a-f0-9]{32}$'){return}
        $path=Join-Path $StateDir ("team-view-$id.bin")
        if (![IO.File]::Exists($path)) {return}
        $bytes=[Security.Cryptography.ProtectedData]::Unprotect([IO.File]::ReadAllBytes($path),[Text.Encoding]::UTF8.GetBytes($id),'CurrentUser')
        $data=ConvertFrom-Json -InputObject ([Text.Encoding]::UTF8.GetString($bytes))
        if (!$data.Expires -or [datetimeoffset]::Parse($data.Expires) -gt [datetimeoffset]::UtcNow){$data}
    }catch{Write-Verbose '离线快照不可用'}
}
