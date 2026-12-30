#requires -Version 5.1
# Read the Windows policy before activating its service. Never install a
# permissive rule, switch audit to enforcement, or change the SCM start type.
function Import-TeamAppLocker($Report) {
    $Report.Step='加载 Windows AppLocker 管理组件'
    $Report.Component='Unavailable'
    $manifest=Join-Path $PSHOME 'Modules\AppLocker\AppLocker.psd1'
    if (![IO.File]::Exists($manifest)) {throw '此系统缺少 Windows AppLocker 管理模块，无法核验旧版限制'}
    $Report.Component='LoadFailed'
    Import-Module -Name $manifest -Global -ErrorAction Stop
    foreach ($cmd in 'Get-AppLockerPolicy','Test-AppLockerPolicy') {
        if (!(Get-Command -Name $cmd -Module AppLocker -CommandType Cmdlet -ErrorAction SilentlyContinue)) {
            $Report.Component='Incomplete'
            throw "Windows AppLocker 模块缺少 $cmd"
        }
    }
    $Report.Component='Ready'
}
function Get-TeamGuardPolicy($Report) {
    $Report.Stage=32
    $Report.Step='检查应用程序标识服务'
    $Report.Identity='Unavailable'
    $Report.ScriptMode='Unchecked'
    $Report.Component='Unchecked'
    try {
        $edition=(Get-ItemProperty -LiteralPath 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion' -Name EditionID -ErrorAction Stop).EditionID
        if ($edition -match '^[a-zA-Z0-9_-]{2,48}$') {$Report.Edition=$edition}
    } catch {}
    $Report.Bits=[IntPtr]::Size*8
    $svc=Get-Service -Name AppIDSvc -ErrorAction Stop
    $Report.Identity=[string]$svc.Status
    $Report.StartType=[string]$svc.StartType
    if ($svc.StartType -eq 'Disabled') {throw '系统已禁用应用程序标识服务 AppIDSvc，无法验证旧版限制'}
    Import-TeamAppLocker $Report
    $Report.Step='读取 AppLocker 有效脚本策略'
    $Report.ScriptMode='ReadFailed'
    [xml]$xml=Get-AppLockerPolicy -Effective -Xml -ErrorAction Stop
    $rules=@($xml.SelectNodes('/AppLockerPolicy/RuleCollection[@Type="Script"]'))
    if ($rules.Count -ne 1) {
        $Report.ScriptMode='Missing'
        throw '未读到有效的 AppLocker 脚本规则集，启动服务也无法拦截旧版'
    }
    $Report.ScriptMode=[string]$rules[0].EnforcementMode
    if ($Report.ScriptMode -eq 'AuditOnly') {throw 'AppLocker 脚本规则仅审计，未强制拦截旧版'}
    if ($Report.ScriptMode -ne 'Enabled') {throw '未确认 AppLocker 脚本规则已强制执行'}
    if (!$rules[0].SelectSingleNode('FileHashRule|FilePathRule|FilePublisherRule')) {
        $Report.ScriptMode='Empty'
        throw 'AppLocker 脚本规则集为空，无法验证旧版限制'
    }
    $policy=Get-AppLockerPolicy -Effective -ErrorAction Stop
    if (!$policy) {throw '无法读取供旧版校验使用的 AppLocker 策略'}
    return $policy
}
function Confirm-TeamIdentityService($Report,[switch]$CheckOnly) {
    $Report.Stage=32
    $Report.Step='检查应用程序标识服务'
    if ($Report.ScriptMode -ne 'Enabled' -or $Report.Component -ne 'Ready') {throw '尚未验证脚本策略'}
    $svc=Get-Service -Name AppIDSvc -ErrorAction Stop
    $Report.Identity=[string]$svc.Status
    $Report.StartType=[string]$svc.StartType
    if ($svc.StartType -eq 'Disabled') {throw '应用程序标识服务 AppIDSvc 已被禁用'}
    if ($svc.Status -eq 'Running') {return}
    if ($CheckOnly) {throw 'AppIDSvc 未运行。检查模式不会启动服务。'}
    if ($svc.Status -notin 'Stopped','StartPending') {throw 'AppIDSvc 当前状态不允许启动，请稍后重试'}
    $Report.Step='启动应用程序标识服务 AppIDSvc'
    if ($svc.Status -eq 'Stopped') {
        $Report.GuardAction='Start'
        Start-Service -Name AppIDSvc -ErrorAction Stop
    }
    $svc.WaitForStatus('Running',[timespan]::FromSeconds(15))
    $Report.Identity=[string](Get-Service -Name AppIDSvc -ErrorAction Stop).Status
    if ($Report.Identity -ne 'Running') {throw '启动后未能确认 AppIDSvc 正在运行'}
}
