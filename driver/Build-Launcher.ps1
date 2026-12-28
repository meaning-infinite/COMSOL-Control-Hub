#requires -Version 5.1
# The launcher has its own stable version. Rebuild only for launcher or icon changes.
[CmdletBinding()]
param()
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
$compiler=Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$destination=Join-Path $root 'ComsolHub.exe'
$stage=Join-Path $root ('TEMP_launcher_'+[guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($stage)
$binary=Join-Path $stage 'ComsolHub.exe'
try {
    & $compiler /nologo /target:winexe /platform:anycpu /optimize+ /codepage:65001 /reference:System.Windows.Forms.dll "/out:$binary" "/win32icon:$root\assets\waveguide.ico" "$PSScriptRoot\HubLauncher.cs"
    if ($LASTEXITCODE -ne 0 -or ![IO.File]::Exists($binary)) { throw '无法编译桌面启动器' }
    [IO.File]::Copy($binary,$destination,$true)
} finally {
    [IO.File]::Delete($binary)
    [IO.Directory]::Delete($stage)
}
