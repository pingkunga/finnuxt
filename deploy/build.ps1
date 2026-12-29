# Build (and optionally push) the production images. Run from anywhere.
#   ./deploy/build.ps1 -Registry registry.example.com/me -Version 1.0.0          # build only
#   ./deploy/build.ps1 -Registry registry.example.com/me -Version 1.0.0 -Push    # build + push
#   ./deploy/build.ps1 -Registry pingkunga -Version 0.1.20 -Push
# Use -Platform linux/amd64 when building on ARM for an x86 server.
param(
    [Parameter(Mandatory)][string]$Registry,
    [string]$Version = 'latest',
    [string]$Platform,
    [switch]$Push
)
$ErrorActionPreference = 'Stop'
Set-Location (Split-Path $PSScriptRoot -Parent)

$platformArgs = if ($Platform) { @('--platform', $Platform) } else { @() }
$api = "$Registry/finnuxt-api:$Version"
$web = "$Registry/finnuxt-web:$Version"

function Invoke-Docker {
    docker @args
    if ($LASTEXITCODE -ne 0) { throw "docker $($args[0]) failed (exit $LASTEXITCODE)" }
}

Invoke-Docker build @platformArgs -f deploy/backend.Dockerfile -t $api backend
Invoke-Docker build @platformArgs -f deploy/frontend.Dockerfile --build-context deploy=deploy -t $web frontend

if ($Push) {
    Invoke-Docker push $api
    Invoke-Docker push $web
}
