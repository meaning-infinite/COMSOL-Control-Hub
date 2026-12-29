#requires -Version 5.1
#requires -RunAsAdministrator
# Validate the effective site policy. Do not replace existing application control rules.
[CmdletBinding()]
param(
    [ValidateSet('Check','Install','Remove','ExportPolicy')][string]$Mode='Check',
    [Parameter(Mandatory)][string]$Account,
    [string]$LegacyFolder,
    [PSCredential]$Credential
)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
$sid=([Security.Principal.NTAccount]$Account).Translate([Security.Principal.SecurityIdentifier]).Value
$profile=(Get-ItemProperty -LiteralPath "HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList\$sid").ProfileImagePath
$state=Join-Path $profile 'AppData\Local\comsol-export\state'
$base=Join-Path $env:ProgramData 'ComsolHub'
$flag=Join-Path $base 'team.json'
$service='ComsolHubTeam'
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
    $others=Get-CimInstance Win32_Process | Where-Object {$_.ProcessId -ne $PID -and ($_.Name -eq 'ComsolHub.exe' -or $_.CommandLine -match '[\\/]cli\.ps1[" ]')}
    if ($AllowWorker) {$others=@($others | Where-Object {$_.CommandLine -notmatch '\s-TeamWorker\s*$'})}
    if ($others) {throw '请先关闭仍在运行的中台和调度器'}
}
if ($Mode -eq 'Remove'){
    $m=[IO.File]::ReadAllText($flag) | ConvertFrom-Json
    if ($m.Sid -ne $sid -or $m.Path -ne $root){throw '安装身份不匹配'}
    Assert-QuietTeam -AllowWorker
    Stop-Service $service -ErrorAction Stop
    try {Assert-QuietTeam} catch {Start-Service $service;throw}
    & "$env:SystemRoot\System32\sc.exe" delete $service
    if ($LASTEXITCODE){throw '无法注销服务'}
    Rename-Item -LiteralPath $flag -NewName ('disabled-'+[guid]::NewGuid().ToString('N')+'.json')
    '已停用调度服务。团队数据与旧版限制策略保留。'
    return
}
if (Test-Path -LiteralPath $flag){throw '已存在团队注册，请先检查服务'}
Assert-QuietTeam
if ($Mode -eq 'ExportPolicy'){
    if (!$LegacyFolder){throw '请提供旧版样本目录'}
    $old=@(Get-ChildItem -LiteralPath $LegacyFolder -Recurse -File -Filter cli.ps1)
    if (!$old.Count){throw '缺少旧版入口'}
    if ((Get-FileHash -LiteralPath (Join-Path $root 'cli.ps1')).Hash -in @($old | Get-FileHash | ForEach-Object {$_.Hash})){throw '样本含本版入口，请移除'}
    [xml]$draft=$old | Get-AppLockerFileInformation | New-AppLockerPolicy -RuleType Hash -User $Account -RuleNamePrefix ComsolHubLegacy -Xml
    $rules=@($draft.SelectNodes('//FileHashRule'))
    if (!$rules.Count){throw '未生成脚本哈希规则'}
    foreach ($rule in $rules) {$rule.SetAttribute('Action','Deny')}
    $output=Join-Path $LegacyFolder ('ComsolHubLegacy-'+[guid]::NewGuid().ToString('N')+'.xml')
    $draft.Save($output)
    "已生成仅含拒绝规则的策略片段。请审核并合并至现有脚本策略，不要单独启用此片段。$output"
    return
}
if (!(Get-Command Test-AppLockerPolicy -ErrorAction SilentlyContinue) -or (Get-Service AppIDSvc).Status -ne 'Running'){throw '未启用应用程序标识服务或 AppLocker 管理组件，无法验证旧版限制'}
$policy=Get-AppLockerPolicy -Effective
[xml]$xml=Get-AppLockerPolicy -Effective -Xml
if (!@($xml.AppLockerPolicy.RuleCollection | Where-Object {$_.Type -eq 'Script' -and $_.EnforcementMode -eq 'Enabled'}).Count) {throw '脚本规则未强制执行'}
if (!$LegacyFolder) {throw '请提供受管旧版入口样本目录'}
$files=@(Get-ChildItem -LiteralPath $LegacyFolder -File -Recurse -Filter cli.ps1)
if (!$files.Count){throw '缺少旧版入口样本'}
$test=Join-Path $env:TEMP ('TEMP_ComsolPolicy_'+[guid]::NewGuid().ToString('N')+'.ps1')
foreach($file in $files){
    [IO.File]::Copy($file.FullName,$test,$false)
    try {
        $check=@($policy | Test-AppLockerPolicy -Path $test -User $Account)
        if ($check.Count -ne 1 -or $check[0].PolicyDecision -notin 'Denied','DeniedByDefault'){throw ('未阻止改名副本 '+$file.FullName)}
    } finally {[IO.File]::Delete($test)}
}
foreach($path in @((Join-Path $root 'cli.ps1'),(Join-Path $PSScriptRoot 'Invoke-BatchSolve.ps1'))){
    if (($policy | Test-AppLockerPolicy -Path $path -User $Account).PolicyDecision -notin 'Allowed','AllowedByDefault'){throw "未允许当前版本 $path"}
}
if ($Mode -eq 'Check') {"通过策略预检，共 $($files.Count) 个旧版样本。尚未启用。";return}
if (!$Credential){$Credential=Get-Credential -UserName $Account -Message '输入计算专用账户凭据。该账户需有作为服务登录的权限。'}
if (([Security.Principal.NTAccount]$Credential.UserName).Translate([Security.Principal.SecurityIdentifier]).Value -ne $sid){throw '服务账户不匹配'}
if (!(Test-Path -LiteralPath $state)){throw '请用计算专用账户运行一次 Hub'}
if (Get-Service $service -ErrorAction SilentlyContinue){throw '已有同名服务，请核查'}
if (Test-Path -LiteralPath $base) {
    if ([IO.File]::GetAttributes($base) -band [IO.FileAttributes]::ReparsePoint){throw '注册目录不能使用链接'}
} else {[void][IO.Directory]::CreateDirectory($base)}
$acl=[Security.AccessControl.DirectorySecurity]::new()
$acl.SetSecurityDescriptorSddlForm('D:P(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)(A;OICI;0x1200a9;;;BU)')
Set-Acl -LiteralPath $base -AclObject $acl
$exe=Join-Path $base ('ComsolHubTeam-'+[guid]::NewGuid().ToString('N')+'.exe')
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:exe /codepage:65001 /reference:System.ServiceProcess.dll "/out:$exe" "$PSScriptRoot\TeamService.cs"
if ($LASTEXITCODE) {throw '无法生成服务'}
$created=$false
try {
    $record=@{Path=$root;Sid=$sid;Checked=$files.Count;Version=1}|ConvertTo-Json -Compress
    [IO.File]::WriteAllText($flag,$record)
    [void](New-Service -Name $service -BinaryPathName ('"'+$exe+'" "'+$root+'"') -Credential $Credential -StartupType Automatic)
    $created=$true
    Start-Service $service
    $ok=0
    for($i=0;$i -lt 25;$i++){
        Start-Sleep -Seconds 1
        try {
            $handle=[IO.File]::Open((Join-Path $state 'cli.lock'),'Open','Read','Read')
            $handle.Dispose();$ok=0
        } catch [IO.IOException] {
            if (($_.Exception.GetBaseException().HResult -band 65535) -in 32,33){$ok++}
        }
        if ($ok -ge 3){break}
    }
    if ($ok -lt 3){throw '服务未取得旧队列独占锁'}
    '团队调度服务已启动，请在计算账户中打开团队模式并接入管理中心。'
} catch {
    if ($created) {
        Stop-Service $service -ErrorAction SilentlyContinue
        & "$env:SystemRoot\System32\sc.exe" delete $service
    }
    if (Test-Path -LiteralPath $flag){Rename-Item -LiteralPath $flag -NewName ('failed-'+[guid]::NewGuid().ToString('N')+'.json')}
    throw
}
