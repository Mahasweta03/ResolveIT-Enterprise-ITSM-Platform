<#
.SYNOPSIS
Adds invented incidents (DEMO-0001 and so on) to a development database, or removes them.
.EXAMPLE
./scripts/demo-data.ps1 -Database ResolveIT_DB
.EXAMPLE
./scripts/demo-data.ps1 -Database ResolveIT_DB -Remove
.NOTES
The name must match the configured database. The application refuses outside the Development environment.
#>
param(
    [Parameter(Mandatory)][string]$Database,
    [switch]$Remove
)
$action = if ($Remove) { '--remove-demo-data' } else { '--seed-demo-data' }
# The launch profile is skipped so that this script never sets the environment itself.
if (-not $env:ASPNETCORE_ENVIRONMENT) {
    Write-Error "Set `$env:ASPNETCORE_ENVIRONMENT = 'Development' first. This confirms that the target is not production."
    exit 1
}
dotnet run --project "$PSScriptRoot/../src/ResolveIT.Api" --no-launch-profile -- $action $Database
exit $LASTEXITCODE
