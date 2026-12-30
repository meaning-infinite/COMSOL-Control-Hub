#requires -Version 5.1
#requires -RunAsAdministrator
# Registration and scheduling are enforced by team-aware Hub installations.
[CmdletBinding()]
param(
    [ValidateSet('Check','Install','Remove','Connect')][string]$Mode='Check',
    [string]$Account,
    [int]$ClientPid,
    [PSCredential]$Credential,
    [switch]$Passwordless,
    [hashtable]$Report=@{}
)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
# The interactive caller never supplies an account, command, invitation, or
# writable path to the elevated installer. Resolve the logon SID from Windows.
$interactive=$Mode -eq 'Connect'
$Report.Stage=30
$Report.Step='核对接入窗口和计算账户'
if ($interactive) {
    try {
        $edition=(Get-ItemProperty -LiteralPath 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion' -Name EditionID -ErrorAction Stop).EditionID
        if ($edition -match '^[a-zA-Z0-9_-]{2,48}$') {$Report.Edition=$edition}
    } catch {}
    $Report.Bits=[IntPtr]::Size*8
    $caller=Get-CimInstance Win32_Process -Filter "ProcessId=$ClientPid"
    if (!$caller -or $caller.Name -ine 'powershell.exe' -or
        $caller.CommandLine.IndexOf(('"'+(Join-Path $root 'cli.ps1')+'"'),[StringComparison]::OrdinalIgnoreCase) -lt 0) {throw '接入窗口不匹配'}
    $source=Invoke-CimMethod -InputObject $caller -MethodName GetOwnerSid
    if ($source.ReturnValue -ne 0 -or !$source.Sid) {throw '读取当前账户失败'}
    $Account=([Security.Principal.SecurityIdentifier]$source.Sid).Translate([Security.Principal.NTAccount]).Value
    $Credential=$null
} elseif (!$Account -or $ClientPid) {throw '请提供计算账户'}
$sid=([Security.Principal.NTAccount]$Account).Translate([Security.Principal.SecurityIdentifier]).Value
$Report.Step='定位计算账户配置目录'
$workerProfile=(Get-ItemProperty -LiteralPath "HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList\$sid").ProfileImagePath
$state=Join-Path $workerProfile 'AppData\Local\comsol-export\state'
$base=Join-Path $env:ProgramData 'ComsolHub'
$flag=Join-Path $base 'team.json'
$service='ComsolHubTeam'
# The task uses only the existing interactive token of the verified caller.
# No elevated worker, password, or change to account logon rights.
function New-TeamLogonTask($scheduler,[string]$ownerSid,[string]$installRoot) {
    $task=$scheduler.NewTask(0)
    $task.RegistrationInfo.Description='COMSOL Hub 团队调度 · 登录计算账户后运行，注销时停止'
    $task.Principal.UserId=$ownerSid
    $task.Principal.LogonType=3 # TASK_LOGON_INTERACTIVE_TOKEN
    $task.Principal.RunLevel=0 # TASK_RUNLEVEL_LUA
    $trigger=$task.Triggers.Create(9) # TASK_TRIGGER_LOGON
    $trigger.UserId=$ownerSid
    $settings=$task.Settings
    $settings.ExecutionTimeLimit='PT0S'
    $settings.DisallowStartIfOnBatteries=$false
    $settings.StopIfGoingOnBatteries=$false
    $settings.MultipleInstances=2 # ignore a second launch
    $settings.RestartInterval='PT1M'
    $settings.RestartCount=3
    $action=$task.Actions.Create(0)
    $action.Path=Join-Path ([Environment]::SystemDirectory) 'WindowsPowerShell\v1.0\powershell.exe'
    $action.WorkingDirectory=$installRoot
    $action.Arguments='-NoProfile -NonInteractive -WindowStyle Hidden -ExecutionPolicy RemoteSigned -File "'+(Join-Path $installRoot 'cli.ps1')+'" -TeamWorker'
    return $task
}
function Get-TeamTaskFolder {
    $script:scheduler=New-Object -ComObject Schedule.Service
    $script:scheduler.Connect()
    $script:scheduler.GetFolder('\')
}
function Assert-QuietTeam([switch]$AllowWorker) {
    $dbFile=Join-Path $state 'team.db'
    if (Test-Path -LiteralPath $dbFile) {
        if (!('ComsolCli.TeamStore' -as [type])) {Add-Type -TypeDefinition ([IO.File]::ReadAllText((Join-Path $PSScriptRoot 'TeamCore.cs')))}
        $db=[ComsolCli.TeamStore]::new($dbFile)
        try {
            $raw=$db.Read('queue')
            if ($raw -and @(ConvertFrom-Json -InputObject $raw | ForEach-Object {$_} | Where-Object status -In 'pending','running','disconnected').Count) {throw '请先排空团队队列'}
        } finally {$db.Dispose()}
    }
    foreach($name in 'queue.json','team-queue.json'){
        $path=Join-Path $state $name
        if (Test-Path -LiteralPath $path){
            $jobs=ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path))
            if (@($jobs | Where-Object status -In 'pending','running','disconnected').Count){throw '请先排空队列并核对未交接作业'}
        }
    }
    $others=Get-CimInstance Win32_Process | Where-Object {$_.ProcessId -ne $PID -and $_.ProcessId -ne $ClientPid -and ($_.Name -eq 'ComsolHub.exe' -or $_.CommandLine -match '[\\/]cli\.ps1[" ]')}
    if ($AllowWorker) {$others=@($others | Where-Object {$_.CommandLine -notmatch '\s-TeamWorker\s*$'})}
    if ($others) {throw '请先关闭仍在运行的中台和调度器'}
}
function Wait-TeamLock {
    $Report.Step='等待调度器取得独占锁'
    $ok=0
    for($i=0;$i -lt 25;$i++){
        Start-Sleep -Seconds 1
        try {
            $handle=[IO.File]::Open((Join-Path $state 'team-worker.lock'),'Open','Read','Read')
            $handle.Dispose();$ok=0
        } catch [IO.IOException] {
            if (($_.Exception.GetBaseException().HResult -band 65535) -in 32,33){$ok++}else{$ok=0}
        }
        if ($taskName) {
            if ($ok -ge 3 -and $folder.GetTask($taskName).State -eq 4) {return}
            continue
        }
        if ($ok -ge 3 -and (Get-Service $service).Status -eq 'Running'){
            $svc=Get-CimInstance Win32_Service -Filter "Name='$service'"
            $child=Get-CimInstance Win32_Process -Filter "ParentProcessId=$($svc.ProcessId) AND Name='powershell.exe'"
            if ($svc.ProcessId -and @($child | Where-Object {$_.CommandLine.EndsWith(('"'+(Join-Path $root 'cli.ps1')+'" -TeamWorker'),[StringComparison]::OrdinalIgnoreCase)}).Count -eq 1) {return}
        }
    }
    if ($taskName) {
        $result=$folder.GetTask($taskName).LastTaskResult
        throw ("登录任务未取得团队调度锁，任务结果 0x{0:X8}" -f $result)
    }
    throw '服务未取得团队调度锁'
}
$restore=$interactive -and (Test-Path -LiteralPath $flag)
$record=$null
$taskName=''
if ($restore -or $Mode -eq 'Remove') {
    $record=[IO.File]::ReadAllText($flag) | ConvertFrom-Json
    if ($record.Sid -ne $sid -or $record.Path -ne $root) {throw '安装身份不匹配'}
}
if ($record.Task) {
    if ($record.Task -cnotmatch '^ComsolHubTeam-[a-f0-9]{32}$') {throw '登录任务标识无效'}
    $taskName=$record.Task
    $folder=Get-TeamTaskFolder
}
if ($Mode -eq 'Remove'){
    Assert-QuietTeam -AllowWorker
    if ($taskName) {
        $task=$folder.GetTask($taskName)
        $task.Enabled=$false
        try {
            $task.Stop(0)
            for ($i=0;$i -lt 40 -and $folder.GetTask($taskName).State -eq 4;$i++) {Start-Sleep -Milliseconds 250}
            Assert-QuietTeam
            $folder.DeleteTask($taskName,0)
        } catch {
            $task.Enabled=$true
            [void]$task.Run($null)
            throw
        }
    } else {
        Stop-Service $service -ErrorAction Stop
        try {Assert-QuietTeam} catch {Start-Service $service;throw}
        & "$env:SystemRoot\System32\sc.exe" delete $service
        if ($LASTEXITCODE){throw '无法注销服务'}
    }
    Rename-Item -LiteralPath $flag -NewName ('disabled-'+[guid]::NewGuid().ToString('N')+'.json')
    '已停用调度服务，团队数据保留。'
    return
}
if (!$restore) {
    if (Test-Path -LiteralPath $flag){throw '已存在团队注册，请先检查服务'}
    $Report.Stage=31;$Report.Step='检查活动作业及其他 Hub 实例'
    Assert-QuietTeam
}
if ($restore) {
    $Report.Stage=34;$Report.Step='恢复调度服务'
    if ($taskName) {
        $task=$folder.GetTask($taskName)
        if ($task.State -ne 4) {[void]$task.Run($null)}
    } elseif ((Get-Service $service).Status -eq 'Stopped') {Start-Service $service}
    Wait-TeamLock
    exit 0
}
if (!(Test-Path -LiteralPath $state -PathType Container)){throw '请用计算专用账户运行一次 Hub'}
if ($Mode -eq 'Check') {'计算账户和队列检查通过，尚未安装服务。';return}
if (!$Passwordless) {
    $Report.Stage=33;$Report.Step='核对服务登录账户'
    if (!$Credential){$Credential=Get-Credential -UserName $Account -Message '无人登录时运行需要此 Windows 账户的密码，不能使用 PIN。账户须有“作为服务登录”权限。可取消并开启“始终免密”。'}
    if (!$Credential -or ([Security.Principal.NTAccount]$Credential.UserName).Translate([Security.Principal.SecurityIdentifier]).Value -ne $sid){throw '服务账户不匹配'}
}
$Report.Stage=31;$Report.Step='检查活动作业及其他 Hub 实例'
Assert-QuietTeam
$Report.Stage=34;$Report.Step='检查调度服务名称'
if (Get-Service $service -ErrorAction SilentlyContinue){throw '已有同名服务，请核查'}
$Report.Stage=34;$Report.Step='配置调度服务目录'
if (Test-Path -LiteralPath $base) {
    if ([IO.File]::GetAttributes($base) -band [IO.FileAttributes]::ReparsePoint){throw '注册目录不能使用链接'}
} else {[void][IO.Directory]::CreateDirectory($base)}
$acl=[Security.AccessControl.DirectorySecurity]::new()
$acl.SetSecurityDescriptorSddlForm('D:P(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)(A;OICI;0x1200a9;;;BU)')
Set-Acl -LiteralPath $base -AclObject $acl
if ($Passwordless) {
    $Report.Step='注册计算账户登录任务'
    $folder=Get-TeamTaskFolder
    $taskName='ComsolHubTeam-'+[guid]::NewGuid().ToString('N')
    $definition=New-TeamLogonTask $scheduler $sid $root
    $security="D:P(A;;FA;;;SY)(A;;FA;;;BA)(A;;FRFX;;;$sid)"
    # CREATE only. Never replace another installation's registration.
    $task=$folder.RegisterTaskDefinition($taskName,$definition,2,$sid,$null,3,$security)
    $written=$false
    try {
        $record=@{Path=$root;Sid=$sid;Version=3;Task=$taskName}|ConvertTo-Json -Compress
        $stream=[IO.File]::Open($flag,'CreateNew','Write','None')
        $written=$true
        try {
            $bytes=[Text.Encoding]::UTF8.GetBytes($record)
            $stream.Write($bytes,0,$bytes.Length)
        } finally {$stream.Dispose()}
        $Report.Step='启动免密调度任务'
        [void]$task.Run($null)
        Wait-TeamLock
    } catch {
        try {$task.Stop(0)} catch {}
        $folder.DeleteTask($taskName,0)
        if ($written) {Rename-Item -LiteralPath $flag -NewName ('failed-'+[guid]::NewGuid().ToString('N')+'.json')}
        throw
    }
    '免密调度任务已启动。'
    return
}
$Report.Step='编译调度服务'
$exe=Join-Path $base ('ComsolHubTeam-'+[guid]::NewGuid().ToString('N')+'.exe')
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:exe /codepage:65001 /reference:System.ServiceProcess.dll "/out:$exe" "$PSScriptRoot\TeamService.cs"
if ($LASTEXITCODE) {throw ("无法生成服务，csc 退出码 "+$LASTEXITCODE)}
$created=$false
try {
    $record=@{Path=$root;Sid=$sid;Version=2}|ConvertTo-Json -Compress
    $Report.Step='写入计算端注册信息'
    [IO.File]::WriteAllText($flag,$record)
    $Report.Step='注册 ComsolHubTeam 服务'
    [void](New-Service -Name $service -BinaryPathName ('"'+$exe+'" "'+$root+'"') -Credential $Credential -StartupType Automatic)
    $Report.Step='启动 ComsolHubTeam 服务'
    $created=$true
    Start-Service $service
    Wait-TeamLock
    '团队调度服务已启动。'
} catch {
    if ($created) {
        Stop-Service $service -ErrorAction SilentlyContinue
        & "$env:SystemRoot\System32\sc.exe" delete $service
    }
    if (Test-Path -LiteralPath $flag){Rename-Item -LiteralPath $flag -NewName ('failed-'+[guid]::NewGuid().ToString('N')+'.json')}
    throw
}
