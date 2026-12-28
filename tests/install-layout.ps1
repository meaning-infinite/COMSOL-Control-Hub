#requires -Version 5.1
$ErrorActionPreference='Stop'
$repo=Split-Path -Parent $PSScriptRoot
. (Join-Path $repo 'driver/InstallLayout.ps1')
$parent=[IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\')
$root=Join-Path $parent ('TEMP_layout_'+[guid]::NewGuid().ToString('N'))
$app=Join-Path $root '安装 位置\COMSOL-Control-Hub'
$work=Split-Path -Parent $app
try {
    [void][IO.Directory]::CreateDirectory($app)
    $entries='ComsolHub.exe','CPU-Check.bat','run.bat','update.bat','update-offline.bat'
    foreach ($entry in $entries) { Copy-Item -LiteralPath (Join-Path $repo $entry) -Destination $app }
    Install-HubLayout $app
    $shell=New-Object -ComObject WScript.Shell
    foreach ($entry in $entries) {
        $shortcut=$shell.CreateShortcut((Join-Path $work ($entry+'.lnk')))
        if ($shortcut.TargetPath -ne (Join-Path $app $entry) -or $shortcut.WorkingDirectory -ne $app) { throw $entry }
    }
    foreach ($name in 'models','output') { if (!(Test-Path -LiteralPath (Join-Path $work $name) -PathType Container)){throw $name} }
    $existing=Join-Path $work 'run.bat.lnk'
    [IO.File]::WriteAllText($existing,'custom')
    Install-HubLayout $app
    if ([IO.File]::ReadAllText($existing) -ne 'custom') {throw 'changed shortcut'}
    'PASS layout, shortcuts, idempotent update'
} finally {
    if ([IO.Path]::GetDirectoryName($root) -eq $parent -and [IO.Path]::GetFileName($root) -like 'TEMP_layout_*') {
        Remove-Item -LiteralPath $root -Recurse -Force
    }
}
