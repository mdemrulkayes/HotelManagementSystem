#Requires -Version 7.0
<#
.SYNOPSIS
Starts the Hotel Management System on the shared services of the Infrastructure repository. Safe to run again.
.EXAMPLE
./start.ps1
.EXAMPLE
./start.ps1 -BackupConfirmed -ImportImages D:\old\wwwroot\RoomImages
#>
[CmdletBinding()]
param(
    # Folder of the Infrastructure repository. Default: HMS_INFRASTRUCTURE_PATH, else ../Infrastructure.
    [string]$InfrastructurePath,
    # Confirms that an existing database with data was backed up, so that it may be upgraded.
    [switch]$BackupConfirmed,
    # Folder with room images of the old version; copied into the images volume, never overwriting.
    [string]$ImportImages,
    # Also runs the Stripe CLI, which forwards Stripe test-mode events to the API (profile "stripe").
    [switch]$WithStripeCli,
    # For CI, which brings its own temporary services.
    [switch]$SkipInfrastructure
)

$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
. (Join-Path $root "scripts" "DotEnv.ps1")

if (-not $InfrastructurePath) {
    $InfrastructurePath = $env:HMS_INFRASTRUCTURE_PATH ? $env:HMS_INFRASTRUCTURE_PATH : (Join-Path $root ".." "Infrastructure")
}
$infrastructureScript = Join-Path $InfrastructurePath "Start-Infrastructure.ps1"
if (-not $SkipInfrastructure -and -not (Test-Path -LiteralPath $infrastructureScript)) {
    throw "Infrastructure repository not found at '$InfrastructurePath'. Use -InfrastructurePath."
}
if ($ImportImages) { $ImportImages = (Resolve-Path -LiteralPath $ImportImages).Path }

function Invoke-Compose {
    docker compose --project-directory $root -f (Join-Path $root "docker-compose.yml") @args
    if ($LASTEXITCODE -ne 0) { throw "docker compose $($args -join ' ') failed with exit code $LASTEXITCODE." }
}

function New-Secret([int]$Bytes = 48) {
    [Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes($Bytes)).
        Replace('+', '-').Replace('/', '_').TrimEnd('=')
}

# 1. Settings files
$envFile = Join-Path $root ".env"
if (-not (Test-Path $envFile)) {
    Copy-Item (Join-Path $root ".env.example") $envFile
    Write-Host "Created .env."
}
foreach ($name in "auth", "admin") {
    $target = Join-Path $root "config" "$name.env"
    if (-not (Test-Path $target)) { Copy-Item "$target.example" $target }
}

function Set-DotEnvValue([string]$Name, [string]$Value) {
    $lines = @(Get-Content $envFile | Where-Object { $_ -notmatch "^\s*$Name\s*=" })
    Set-Content $envFile ($lines + "$Name='$Value'")
}

$settings = Read-DotEnv $envFile
$generated = @{
    HMS_ADMIN_CLIENT_SECRET = { New-Secret 32 }
    # The suffix satisfies the realm's password policy.
    HMS_DEMO_ADMIN_PASSWORD = { "$(New-Secret 12)aA1!" }
    HMS_DEMO_USER_PASSWORD  = { "$(New-Secret 12)aA1!" }
}
foreach ($name in $generated.Keys) {
    if (-not $settings[$name] -and -not [Environment]::GetEnvironmentVariable($name)) {
        Set-DotEnvValue $name (& $generated[$name])
    }
}

# The committed provider keeps its admin client secret in .env; admin.env points to it. A file from before slice 2
# lacks the line, so it is added. Nothing that is there is changed.
$authFile = Join-Path $root "config" "auth.env"
$adminFile = Join-Path $root "config" "admin.env"
$secretSetting = "Authentication__Providers__keycloak__AdminClientSecret"
if ((Select-String -LiteralPath $authFile -Pattern '^\s*Authentication__Providers__keycloak__' -Quiet) -and
    -not (Select-String -LiteralPath $adminFile -Pattern "^\s*$secretSetting=" -Quiet)) {
    Add-Content -LiteralPath $adminFile -Value "`n$secretSetting=`${HMS_ADMIN_CLIENT_SECRET}"
    Write-Host "Added the Keycloak client secret line to config/admin.env."
}

# Asked once and kept in .env. A value set in the environment is used as it is and not written.
function Request-Secret([string]$Name, [string]$Prompt) {
    if ($settings[$Name] -or [Environment]::GetEnvironmentVariable($Name)) { return }
    if ([Console]::IsInputRedirected) { throw "Set '$Name' in .env or in the environment." }
    $value = Read-Host $Prompt -MaskInput
    if (-not $value -or $value.Contains("'")) { throw "'$Name' must not be empty or contain a single quote." }
    Set-DotEnvValue $Name $value
}
Request-Secret "MSSQL_SA_PASSWORD" "Password of the shared SQL Server (see the Infrastructure repository)"
Request-Secret "KEYCLOAK_ADMIN_PASSWORD" "Password of the Keycloak admin (see the Infrastructure README)"

# Payments use Stripe in test mode only. This warns and refuses nothing.
$stripeKey = if ($settings["STRIPE_API_KEY"]) { $settings["STRIPE_API_KEY"] } else { $env:STRIPE_API_KEY }
if (-not $stripeKey) {
    Write-Host "Note: STRIPE_API_KEY is empty. The apps start, but checkout answers that payment is unavailable." -ForegroundColor Yellow
}
elseif ($stripeKey -notmatch '^(sk|rk)_test_') {
    Write-Host "WARNING: STRIPE_API_KEY is not a test key (sk_test_... or rk_test_...). Use test mode on this machine." -ForegroundColor Yellow
}
$stripeProfile = @()
if ($WithStripeCli) {
    if ($stripeKey) { $stripeProfile = @("--profile", "stripe") }
    else { Write-Host "The Stripe CLI was not started: it needs STRIPE_API_KEY." -ForegroundColor Yellow }
}

# 2. Docker engine and shared services
if (-not $SkipInfrastructure) {
    & $infrastructureScript "mssql,keycloak,mail"
    if ($LASTEXITCODE -ne 0) { throw "The shared services did not start." }
}

# 3. Keycloak realm
& (Join-Path $root "scripts" "Set-KeycloakRealm.ps1") -EnvFile $envFile

# 4. Images and database
Invoke-Compose build

if ($ImportImages) {
    Invoke-Compose run --rm --no-deps -v "${ImportImages}:/import:ro" --entrypoint sh hms-db-setup -c `
        'for f in /import/*; do [ -f "$f" ] || continue; [ -e "/data/images/${f##*/}" ] || cp "$f" /data/images/ || exit 1; done'
}

$previousConfirmation = $env:HMS_BACKUP_CONFIRMED
try {
    if ($BackupConfirmed) {
        # Old apps must not write to the database while it is upgraded.
        Invoke-Compose stop hms-api hms-admin hms-guest
        $env:HMS_BACKUP_CONFIRMED = "true"
    }
    docker compose --project-directory $root -f (Join-Path $root "docker-compose.yml") run --rm hms-db-setup
    $setupExit = $LASTEXITCODE
}
finally {
    $env:HMS_BACKUP_CONFIRMED = $previousConfirmation
}
# Exit codes of --setup: 0 success, 1 failure, 2 backup confirmation required.
if ($setupExit -eq 2) {
    Write-Host ""
    Write-Host "BACKUP REQUIRED: the database holds data and must be upgraded. Nothing was changed, no app was started." -ForegroundColor Yellow
    Write-Host "1. Stop the apps if they run:  docker compose stop" -ForegroundColor Yellow
    Write-Host "2. Run the backup command printed above." -ForegroundColor Yellow
    Write-Host "3. Run:  ./start.ps1 -BackupConfirmed" -ForegroundColor Yellow
    exit 2
}
if ($setupExit -ne 0) {
    Write-Host "Database setup failed (exit code $setupExit); the apps were not started. See the log above." -ForegroundColor Red
    exit 1
}

# 5. Apps
Invoke-Compose @stripeProfile up -d --wait --wait-timeout 180

Write-Host ""
Write-Host "Guest site  http://localhost:5103"
Write-Host "Admin site  http://localhost:5102"
Write-Host "API         http://localhost:5101"
Write-Host "Mail inbox  http://localhost:8025"
if ($stripeProfile.Count) {
    Write-Host "Stripe CLI  running. Its signing secret (whsec_...): docker compose logs hms-stripe-cli. Put it in STRIPE_WEBHOOK_SECRET in .env and run ./start.ps1 -WithStripeCli again."
}
Write-Host "Demo sign-ins: demo-admin and demo-user; passwords are HMS_DEMO_ADMIN_PASSWORD and HMS_DEMO_USER_PASSWORD in .env."
# The report exists only after an upgrade step was recorded. It can hold email addresses, so it is not printed here.
docker compose --project-directory $root -f (Join-Path $root "docker-compose.yml") run --rm --no-deps `
    --entrypoint test hms-db-setup -f /data/reports/upgrade-report.md *> $null
if ($LASTEXITCODE -eq 0) {
    Write-Host "Upgrade report: volume hms-reports, show it with"
    Write-Host "  docker compose run --rm --no-deps --entrypoint cat hms-db-setup /data/reports/upgrade-report.md"
}
exit 0
