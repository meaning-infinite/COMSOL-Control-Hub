#requires -Version 5.1
$ErrorActionPreference='Stop'
$repo=Split-Path -Parent $PSScriptRoot
. (Join-Path $repo 'driver/InstallLayout.ps1')
$parent=[IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\')
$root=Join-Path $parent ('TEMP_layout_'+[guid]::NewGuid().ToString('N'))
$app=Join-Path $root '安装 位置\COMSOL-Hub'
$work=Split-Path -Parent $app
try {
    [void][IO.Directory]::CreateDirectory($app)
    $managed=Join-Path $root '受管计算端\Hub'
    [void][IO.Directory]::CreateDirectory($managed)
    $script:TeamManaged=$true
    try {Install-HubLayout $managed} finally {$script:TeamManaged=$false}
    foreach ($folder in 'models','output','Teams') {
        if (Test-Path -LiteralPath (Join-Path (Split-Path -Parent $managed) $folder)) {throw 'created implicit team directories'}
    }
    $entries='ComsolHub.exe','CPU-Check.bat','run.bat','update.bat','update-offline.bat'
    foreach ($entry in $entries) { Copy-Item -LiteralPath (Join-Path $repo $entry) -Destination $app }
    Install-HubLayout $app
    foreach ($entry in $entries) {
        $shortcut=[ComsolInstall.Shortcut]::Read((Join-Path $work ($entry+'.lnk')))
        if ($shortcut[0] -ne (Join-Path $app $entry) -or $shortcut[1] -ne $app) { throw $entry }
    }
    foreach ($name in 'models','output') { if (!(Test-Path -LiteralPath (Join-Path $work $name) -PathType Container)){throw $name} }
    $existing=Join-Path $work 'run.bat.lnk'
    [IO.File]::WriteAllText($existing,'custom')
    Install-HubLayout $app
    if ([IO.File]::ReadAllText($existing) -ne 'custom') {throw 'changed shortcut'}
    $icon=Join-Path $app 'assets/hub.ico'
    [void][IO.Directory]::CreateDirectory((Split-Path -Parent $icon))
    Copy-Item -LiteralPath (Join-Path $repo 'assets/hub.ico') -Destination $icon
    $link=Join-Path $work 'ComsolHub.exe.lnk'
    $exe=Join-Path $app 'ComsolHub.exe'
    if([ComsolInstall.Shortcut]::RefreshIcon($link,($exe+'.other'),$icon)){throw 'Rewrote foreign installation'}
    if(![ComsolInstall.Shortcut]::RefreshIcon($link,$exe,$icon)){throw 'Legacy icon not migrated'}
    if([ComsolInstall.Shortcut]::RefreshIcon($link,$exe,$icon)){throw 'Repeated icon change'}
    if([ComsolInstall.Shortcut]::RefreshIcon($link,$exe,(Join-Path $repo 'assets/hub.ico'))){throw 'Overwrote custom icon'}
    'PASS layout, shortcuts, idempotent update'
} finally {
    if ([IO.Path]::GetDirectoryName($root) -eq $parent -and [IO.Path]::GetFileName($root) -like 'TEMP_layout_*') {
        Remove-Item -LiteralPath $root -Recurse -Force
    }
}
