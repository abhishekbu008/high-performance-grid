<#
.SYNOPSIS
    Applies all HighPerformanceGrid database scripts in order to a SQL Server instance.

.DESCRIPTION
    Execution order:
      1. schema/01_create_database.sql          (creates DB + enables RCSI, runs on master)
      2. schema/02_create_tables.sql            (source tables + RegistrationGrid)
      3. indexes/01_create_indexes.sql          (all indexes, purpose-commented)
      4. procedures/01_registration_procedures.sql      (registration write path)
      5. procedures/02_main_entity_procedures.sql       (MainEntity fan-out update)
      6. procedures/03_child_transaction_procedures.sql (aggregate delta maintenance)
      7. seed/01_seed_reference_and_demo_data.sql
      8. seed/02_rebuild_registration_grid.sql  (includes consistency assertions)
      9. schema/03_join_explosion_demo.sql      (naive vs optimized demonstration)
     10. verification/01_verify_read_model_maintenance.sql (procedure invariants; -SkipVerification to omit)

    Credentials are NEVER hardcoded: pass -Password or set the
    HPG_SQL_PASSWORD environment variable (see .env.example).

.EXAMPLE
    .\database\apply-all.ps1 -Server 'localhost,1433' -User sa
#>
param(
    [string]$Server   = 'localhost,1433',
    [string]$User     = 'sa',
    [string]$Password = $env:HPG_SQL_PASSWORD,
    [switch]$SkipSeed,
    [switch]$SkipDemo,
    [switch]$SkipVerification
)

$ErrorActionPreference = 'Stop'

if ([string]::IsNullOrWhiteSpace($Password)) {
    throw 'No password supplied. Pass -Password or set HPG_SQL_PASSWORD (see .env.example). Never commit credentials.'
}

$dbName = 'HighPerformanceGrid'
$root   = $PSScriptRoot

function Invoke-SqlScript {
    param(
        [Parameter(Mandatory)] [string]$Path,
        [Parameter(Mandatory)] [string]$Database
    )
    Write-Host ("--> {0} (db: {1})" -f (Split-Path $Path -Leaf), $Database) -ForegroundColor Cyan
    & sqlcmd -S $Server -U $User -P $Password -d $Database -b -i $Path
    if ($LASTEXITCODE -ne 0) {
        throw "sqlcmd failed (exit code $LASTEXITCODE) for $Path"
    }
}

Invoke-SqlScript -Path (Join-Path $root 'schema\01_create_database.sql')   -Database 'master'
Invoke-SqlScript -Path (Join-Path $root 'schema\02_create_tables.sql')     -Database $dbName
Invoke-SqlScript -Path (Join-Path $root 'indexes\01_create_indexes.sql')   -Database $dbName
Invoke-SqlScript -Path (Join-Path $root 'procedures\01_registration_procedures.sql')      -Database $dbName
Invoke-SqlScript -Path (Join-Path $root 'procedures\02_main_entity_procedures.sql')       -Database $dbName
Invoke-SqlScript -Path (Join-Path $root 'procedures\03_child_transaction_procedures.sql') -Database $dbName

if (-not $SkipSeed) {
    Invoke-SqlScript -Path (Join-Path $root 'seed\01_seed_reference_and_demo_data.sql') -Database $dbName
    Invoke-SqlScript -Path (Join-Path $root 'seed\02_rebuild_registration_grid.sql')    -Database $dbName
}

if (-not $SkipDemo -and -not $SkipSeed) {
    Invoke-SqlScript -Path (Join-Path $root 'schema\03_join_explosion_demo.sql')        -Database $dbName
}

if (-not $SkipSeed -and -not $SkipVerification) {
    Invoke-SqlScript -Path (Join-Path $root 'verification\01_verify_read_model_maintenance.sql') -Database $dbName
}

Write-Host 'Database setup complete.' -ForegroundColor Green