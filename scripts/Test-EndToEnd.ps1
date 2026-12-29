#Requires -Version 7.0
<#
.SYNOPSIS
Runs the browser tests against the running stack (architecture section 10). Start it first with ./start.ps1.
.EXAMPLE
./scripts/Test-EndToEnd.ps1 -InstallBrowsers
#>
[CmdletBinding()]
param(
    # Downloads the Playwright browser the tests use. Needed once per Playwright version.
    [switch]$InstallBrowsers,
    # Also installs the browser's system packages (Linux, CI).
    [switch]$WithDependencies,
    # Runs only the test methods whose full name matches, for example "*BookingAndReviewJourneys*".
    [string]$Method
)

$ErrorActionPreference = "Stop"
$root = Join-Path $PSScriptRoot ".."
. (Join-Path $PSScriptRoot "DotEnv.ps1")
$dotenv = Read-DotEnv (Join-Path $root ".env")
$project = Join-Path $root "tests" "HotelManagementSystem.EndToEndTests" "HotelManagementSystem.EndToEndTests.csproj"

# 127.0.0.1: the ports are published on IPv4 only.
foreach ($address in "http://127.0.0.1:5101/health/ready", "http://127.0.0.1:5102/health/ready",
    "http://127.0.0.1:5103/healthz") {
    try { Invoke-WebRequest $address -TimeoutSec 10 | Out-Null }
    catch { throw "The application does not answer at $address. Start it with ./start.ps1." }
}

dotnet build $project -c Release
if ($LASTEXITCODE -ne 0) { throw "The end-to-end tests did not build." }

if ($InstallBrowsers) {
    $installer = Join-Path (Split-Path $project) "bin" "Release" "net11.0" "playwright.ps1"
    $arguments = @("install")
    if ($WithDependencies) { $arguments += "--with-deps" }
    & $installer @arguments chromium
    if ($LASTEXITCODE -ne 0) { throw "The browser could not be installed." }
}

# Process-wide for this run only; the demo users' passwords are never printed.
$settings = @{ HMS_E2E = "true"; HMS_E2E_USER_EMAIL = "demo-user@hms.localhost" }
$password = $env:HMS_DEMO_USER_PASSWORD ? $env:HMS_DEMO_USER_PASSWORD : $dotenv["HMS_DEMO_USER_PASSWORD"]
if ($password) { $settings.HMS_E2E_USER_PASSWORD = $password }
$settings.HMS_E2E_ADMIN_USER_EMAIL = "demo-admin@hms.localhost"
$adminPassword = $env:HMS_DEMO_ADMIN_PASSWORD ? $env:HMS_DEMO_ADMIN_PASSWORD : $dotenv["HMS_DEMO_ADMIN_PASSWORD"]
if ($adminPassword) { $settings.HMS_E2E_ADMIN_USER_PASSWORD = $adminPassword }
$previous = @{}
foreach ($name in $settings.Keys) {
    $previous[$name] = [Environment]::GetEnvironmentVariable($name)
    [Environment]::SetEnvironmentVariable($name, $settings[$name])
}
try {
    $filter = if ($Method) { @("--filter-method", $Method) } else { @() }
    dotnet test --project $project --no-build -c Release @filter
    $result = $LASTEXITCODE
}
finally {
    foreach ($name in $previous.Keys) { [Environment]::SetEnvironmentVariable($name, $previous[$name]) }
}
exit $result
