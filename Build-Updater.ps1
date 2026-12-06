param([string]$OutputPath)
$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$output = Join-Path (Split-Path -Parent $PSScriptRoot) 'BuildRelay.exe'
if ($OutputPath) { $output = $OutputPath }
& $compiler "/resource:$(Join-Path $PSScriptRoot 'Install-LarpRuntime.ps1'),Install-LarpRuntime.ps1" "/resource:$(Join-Path $PSScriptRoot 'Builder.html'),Builder.html" /nologo /target:winexe /optimize+ "/out:$output" (Join-Path $PSScriptRoot 'BuildRelay.cs')
exit $LASTEXITCODE
