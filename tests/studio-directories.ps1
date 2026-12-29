#requires -Version 5.1
$ErrorActionPreference='Stop'
$ScriptDir=Split-Path -Parent $PSScriptRoot
$cli=Join-Path $ScriptDir 'cli.ps1'
$tokens=$errors=$null
$ast=[Management.Automation.Language.Parser]::ParseFile($cli,[ref]$tokens,[ref]$errors)
if ($errors.Count) { throw $errors[0] }
foreach ($fn in $ast.FindAll({param($node) $node -is [Management.Automation.Language.FunctionDefinitionAst]},$false)) {
    . ([scriptblock]::Create($fn.Extent.Text))
}
. (Join-Path $ScriptDir 'driver/TerminalState.ps1')
$Root=Join-Path ([IO.Path]::GetTempPath()) ('TEMP_studio_dirs_'+[guid]::NewGuid().ToString('N'))
$oldLocal=$env:LOCALAPPDATA
try {
    $env:LOCALAPPDATA=$Root
    $StateDir=Join-Path $Root 'comsol-export\state'
    $ConfigFile=Join-Path $StateDir 'config.psd1'
    $request=@{Name=(Join-Path $Root 'model'); JobDir=(Join-Path $Root "O'Brien 输出"); Policy=(Join-Path $Root 'custom')}
    [void][IO.Directory]::CreateDirectory($request.Policy)
    [void][IO.Directory]::CreateDirectory((Join-Path $Root 'models'))
    Save-TerminalDirectories $request
    Save-Config ComsolBatch 'D:\fake\comsolbatch.exe'
    $config=Read-Config
    if ($config.Output -ne $request.JobDir -or !(Test-Path -LiteralPath $config.Output) -or
        (Resolve-ModelsFolder '') -ne $request.Name -or $config.Recipes -ne $request.Policy) { throw 'round trip' }
    [IO.File]::WriteAllText((Join-Path $request.Name 'TEMP_demo.mph'),'')
    $result=& powershell.exe -NoProfile -ExecutionPolicy Bypass -File $cli -DryRun -Mode solve-only -ModelIndex 1 -Cores 1 -ComsolPath $cli
    if ($LASTEXITCODE -or ($result -join '') -notlike "*$($request.Name)*") { throw ($result -join ' ') }
    if (Test-Path -LiteralPath (Join-Path $StateDir 'queue.json')) { throw 'DryRun wrote queue' }
    $request.JobDir=$request.Name
    try { Save-TerminalDirectories $request; throw 'overlap accepted' } catch { if ($_.Exception.Message -notlike '*重叠*') { throw } }
    if ((Read-Config).Output -ne $config.Output) { throw 'invalid save changed configuration' }
    $BuiltinRecipeDir=Join-Path $ScriptDir 'recipes'
    $ScriptDir=Join-Path $Root 'script'
    $workspace=Join-Path $Root "O'Brien 项目"
    $request=@{WorkRoot=$workspace; Name=(Join-Path $workspace 'models'); JobDir=(Join-Path $workspace 'output'); Policy=(Join-Path $workspace 'recipes')}
    Save-TerminalDirectories $request
    $config=Read-Config
    if ($config.WorkRoot -ne $workspace -or $config.Models -or $config.Output -or $config.Recipes) { throw 'work root' }
    foreach ($dir in $request.Values) { if (![IO.Directory]::Exists($dir)) { throw $dir } }
    [IO.File]::WriteAllText((Join-Path $request.Name 'TEMP_moved.mph'),'')
    $result=& powershell.exe -NoProfile -ExecutionPolicy Bypass -File $cli -DryRun -Mode solve-only -ModelIndex 1 -Cores 1 -ComsolPath $cli
    if ($LASTEXITCODE -or ($result -join '') -notlike "*$($request.Name)*") { throw ($result -join ' ') }
    $RecipeDir=$request.Policy
    $builtins=@(Get-Recipes -NamesOnly)
    if (!$builtins.Count) { throw 'missing builtins' }
    $override=Join-Path $RecipeDir ($builtins[0].Name+'.psd1')
    [IO.File]::WriteAllText($override,'@{}')
    [IO.File]::WriteAllText((Join-Path $RecipeDir 'TEMP_custom.psd1'),'@{}')
    $all=@(Get-Recipes -NamesOnly)
    if ($all.Count -ne ($builtins.Count+1) -or $all.Path -notcontains $override) { throw 'custom recipes' }
    Save-TerminalDirectories @{WorkRoot=$Root; Name=(Join-Path $Root 'models'); JobDir=(Join-Path $Root 'output'); Policy=(Join-Path $Root 'recipes')}
    $config=Read-Config
    if ($config.WorkRoot -or $config.Output -or $config.Models -or $config.Recipes -or !$config.ComsolBatch) { throw 'reset' }
    . (Join-Path $PSScriptRoot '../driver/CpuPlacement.ps1')
    Import-CliRuntime -Desktop
    $ui=[ComsolCli.Terminal]::new('v1',[ComsolCli.CpuGroup[]]@([ComsolCli.CpuGroup]@{Count=1}))
    $ui.SetDirectories($Root,'m','o','r')
    $page=[Activator]::CreateInstance([ComsolCli.Terminal].GetNestedType('SettingsPage','NonPublic'),[object[]]@($ui,[Action]{}))
    try {
        $page.CreateControl()
        $flags=[Reflection.BindingFlags]'Instance,NonPublic'
        $fields=$page.GetType().GetField('fields',$flags).GetValue($page)
        $fields[0].Text=$workspace
        foreach ($width in 740,960) {
            $page.Width=$width
            foreach ($field in $fields) {
                $box=$field.Parent
                $browse=$box.Parent.Controls | Where-Object { $_.Text -eq '选择' -and $_.Top -eq $box.Top }
                if (!$browse -or $box.Right -ge $browse.Left -or $browse.Right -gt $box.Parent.Width -or
                    $field.Left -lt 0 -or $field.Right -gt $box.Width -or $field.Width -lt 300) { throw 'field layout' }
            }
        }
        $fields[1].Text='custom'
        $page.GetType().GetField('save',$flags).GetValue($page).PerformClick()
        $command=$ui.Next(10)
        if ($command.Kind -ne 'SavePaths' -or $command.WorkRoot -ne $workspace -or $command.Name -ne 'custom' -or
            $command.Policy -ne $request.Policy -or $command.JobDir -ne $request.JobDir) { throw 'save command' }
        $help=$page.GetType().GetField('directoryHelp',$flags).GetValue($page)
        $busy=$ui.GetType().GetProperty('busy',$flags)
        $ui.GetType().GetMethod('WatchOffer',$flags).Invoke($ui,@('current'))
        $ui.SetOfferResult('current','邀请已结束，请重新生成')
        $page.Sync()
        if(!$busy.GetValue($ui) -or $help.Text -ne '正在处理…'){throw 'Invitation completed a settings command'}
        $ui.CompleteCommand($command,'目录已保存')
        $ui.Notify('无关的后台消息')
        $page.Sync()
        if($help.Text -ne '目录已保存' -or $page.GetType().GetProperty('Status',$flags).GetValue($page)){throw 'Inline notice duplicated or replaced'}
        $page.GetType().GetField('save',$flags).GetValue($page).PerformClick()
        $late=$ui.Next(10)
        $page.OpenKeys()
        $ui.CompleteCommand($late,'迟到的回执')
        $page.OpenFolders()
        $page.Sync()
        if($help.Text -match '回执|目录已保存|后台消息' -or $ui.GetType().GetField('notice',$flags).GetValue($ui) -ne '无关的后台消息'){throw 'Late feedback crossed tab boundary'}
        'PASS directory feedback, busy state and stale replies'
    } finally { $page.Dispose() }
    'PASS settings directories and dry run'
} finally {
    $env:LOCALAPPDATA=$oldLocal
    if ([IO.Directory]::Exists($Root) -and [IO.Path]::GetDirectoryName($Root) -eq [IO.Path]::GetTempPath().TrimEnd('\') -and
        [IO.Path]::GetFileName($Root) -match '^TEMP_studio_dirs_[a-f0-9]{32}$') { [IO.Directory]::Delete($Root,$true) }
}
