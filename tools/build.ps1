[CmdletBinding()]
param([ValidateSet('win-x64','win-arm64')][string]$Runtime = 'win-x64')
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot
$output = Join-Path $repo "artifacts\$Runtime"
dotnet publish (Join-Path $repo 'src\LanBench.App\LanBench.App.csproj') -c Release -r $Runtime --self-contained true -o $output
if ($LASTEXITCODE -ne 0) { throw 'Publish failed' }
$exe = Join-Path $output 'LanBench.exe'
if (-not (Test-Path $exe)) { throw 'Missing portable executable' }
$extra = @(Get-ChildItem $output -File | Where-Object Name -ne 'LanBench.exe')
if ($extra.Count) { throw "Publish produced companion files: $($extra.Name -join ', ')" }
Get-FileHash $exe -Algorithm SHA256
