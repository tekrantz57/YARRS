[CmdletBinding()]
param([switch]$Publish, [switch]$Offline)
$ErrorActionPreference = 'Stop'
Push-Location (Split-Path $PSScriptRoot -Parent)
try {
    $out = Join-Path $PWD 'artifacts/verify'
    $options = @('-m:1','-nodeReuse:false','-p:UseSharedCompilation=false','--artifacts-path',$out)
    if ($Offline) {
        $packages = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { Join-Path $HOME '.nuget/packages' }
        $options += @('--source',$packages,'-p:NuGetAudit=false')
    }
    dotnet build YARRS.slnx -c Release @options
    if ($LASTEXITCODE) { throw 'Build failed' }
    dotnet "$out/bin/Yarrs.Tests/release/Yarrs.Tests.dll"
    if ($LASTEXITCODE) { throw 'Tests failed' }
    dotnet "$out/bin/Yarrs.DeskTests/release/Yarrs.DeskTests.dll"
    if ($LASTEXITCODE) { throw "Desk tests failed" }
    if ($Publish) {
        foreach ($rid in 'win-x64','win-arm64') {
            dotnet publish src/Yarrs.Win -c Release --runtime $rid --self-contained false @options --output "$out/packages/$rid"
            if ($LASTEXITCODE) { throw "Publish failed for $rid" }
            foreach ($file in 'Yarrs.Win.exe','e_sqlite3.dll','System.IO.Ports.dll') {
                if (!(Test-Path "$out/packages/$rid/$file")) { throw "Missing $rid $file" }
            }
        }
    }
}
finally { Pop-Location }
