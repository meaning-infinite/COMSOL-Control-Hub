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
    Save-TerminalDirectories @{Name=(Join-Path $Root 'models'); JobDir=(Join-Path $Root 'output'); Policy=(Join-Path $ScriptDir 'recipes')}
    $config=Read-Config
    if ($config.Output -or $config.Models -or $config.Recipes -or !$config.ComsolBatch) { throw 'reset' }
    'PASS settings directories and dry run'
} finally {
    $env:LOCALAPPDATA=$oldLocal
    if ([IO.Directory]::Exists($Root) -and [IO.Path]::GetDirectoryName($Root) -eq [IO.Path]::GetTempPath().TrimEnd('\') -and
        [IO.Path]::GetFileName($Root) -match '^TEMP_studio_dirs_[a-f0-9]{32}$') { [IO.Directory]::Delete($Root,$true) }
}
