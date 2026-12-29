#requires -Version 5.1
# Keep user data and shortcuts outside the replaceable installation.
function Install-HubLayout([string]$Application,[string]$ModelsPath,[string]$OutputPath) {
    $parent=[IO.Path]::GetDirectoryName([IO.Path]::GetFullPath($Application))
    if (!$parent) { return }
    if (!$ModelsPath) { $ModelsPath=Join-Path $parent 'models' }
    if (!$OutputPath) { $OutputPath=Join-Path $parent 'output' }
    if ($script:TeamManaged -or ($env:ProgramData -and [IO.File]::Exists((Join-Path $env:ProgramData 'ComsolHub\team.json')))) {$ModelsPath=$OutputPath=$null}
    foreach ($folder in @($ModelsPath,$OutputPath)) {
        if ([IO.Path]::IsPathRooted($folder)) { [void][IO.Directory]::CreateDirectory($folder) }
    }
    foreach ($entry in 'ComsolHub.exe','CPU-Check.bat','run.bat','update.bat','update-offline.bat') {
        $link=Join-Path $parent ($entry+'.lnk')
        $target=Join-Path $Application $entry
        if (![IO.File]::Exists($target) -or (Test-Path -LiteralPath $link)) { continue }
        if (!('ComsolInstall.Shortcut' -as [type])) {
            Add-Type -Path (Join-Path $PSScriptRoot 'Shortcut.cs')
        }
        $temp=Join-Path $parent ('TEMP_'+[guid]::NewGuid().ToString('N')+'.lnk')
        try {
            [ComsolInstall.Shortcut]::Save($temp,$target,$Application)
            [IO.File]::Move($temp,$link)
        } finally { [IO.File]::Delete($temp) }
    }
    $exe=Join-Path $Application 'ComsolHub.exe'
    $icon=Join-Path $Application 'assets/hub.ico'
    if (![IO.File]::Exists($exe) -or ![IO.File]::Exists($icon)) { return }
    if (!('ComsolInstall.Shortcut' -as [type])) { Add-Type -Path (Join-Path $PSScriptRoot 'Shortcut.cs') }
    $links=@((Join-Path $parent 'ComsolHub.exe.lnk'))
    $programs=[Environment]::GetFolderPath('Programs')
    if ($programs) {
        foreach ($name in 'ComsolHub.lnk','COMSOL Hub.lnk','ComsolHub.exe.lnk') {
            $links+=Join-Path $programs $name
        }
    }
    foreach ($file in $links) {
        try { [void][ComsolInstall.Shortcut]::RefreshIcon($file,$exe,$icon) }
        catch { Write-Verbose $_.Exception.Message }
    }
}
