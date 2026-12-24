#Requires -Version 7.0
<#
.SYNOPSIS
Creates or updates the Keycloak realm "hms" from infra/keycloak/hms-realm.json. Safe to run again.
.DESCRIPTION
Updates realm settings, roles, clients, mappers and identity providers by name. Never deletes anything, touches only
its own realm, and never changes the password of an existing user. Google sign-in is on only while both
GOOGLE_CLIENT_ID and GOOGLE_CLIENT_SECRET are set; otherwise it is disabled. Secrets come from environment variables or ../.env:
KEYCLOAK_ADMIN_USERNAME, KEYCLOAK_ADMIN_PASSWORD, HMS_ADMIN_CLIENT_SECRET, HMS_DEMO_ADMIN_PASSWORD,
HMS_DEMO_USER_PASSWORD, KEYCLOAK_SMTP_HOST (empty turns mail, email verification and password reset off).
#>
[CmdletBinding()]
param(
    # 127.0.0.1, not localhost: the port is published on IPv4 only, and trying ::1 first costs two seconds a request.
    [string]$KeycloakUrl = "http://127.0.0.1:8180",
    [string]$EnvFile = (Join-Path $PSScriptRoot ".." ".env"),
    [string]$RealmFile = (Join-Path $PSScriptRoot ".." "infra" "keycloak" "hms-realm.json")
)

$ErrorActionPreference = "Stop"
. (Join-Path $PSScriptRoot "DotEnv.ps1")
$dotenv = Read-DotEnv $EnvFile

function Get-Setting([string]$Name) {
    $value = [Environment]::GetEnvironmentVariable($Name)
    if ($null -eq $value) { $value = $dotenv[$Name] }
    return $value
}

function Get-Required([string]$Name) {
    $value = Get-Setting $Name
    if (-not $value) { throw "Setting '$Name' is required. Run start.ps1, or set it in .env." }
    return $value
}

$adminUser = Get-Setting "KEYCLOAK_ADMIN_USERNAME"
if (-not $adminUser) { $adminUser = "admin" }
$adminPassword = Get-Setting "KEYCLOAK_ADMIN_PASSWORD"
if (-not $adminPassword) {
    if ([Console]::IsInputRedirected) { throw "Setting 'KEYCLOAK_ADMIN_PASSWORD' is required." }
    $adminPassword = Read-Host "Password of the Keycloak admin '$adminUser' (see the Infrastructure README)" -MaskInput
}

$realmDefinition = Get-Content $RealmFile -Raw | ConvertFrom-Json -AsHashtable
$realm = $realmDefinition.realm

# The admin sign-in of the master realm lasts 60 seconds, less than a first run on a busy machine, so it is renewed.
$session = @{ Token = $null; Age = [Diagnostics.Stopwatch]::new() }
function Get-AdminToken {
    if (-not $session.Token -or $session.Age.Elapsed.TotalSeconds -gt 30) {
        $session.Age.Restart()
        $session.Token = (Invoke-RestMethod -Method Post -Uri "$KeycloakUrl/realms/master/protocol/openid-connect/token" -Body @{
                grant_type = "password"; client_id = "admin-cli"; username = $adminUser; password = $adminPassword
            }).access_token
    }
    return $session.Token
}

function Invoke-Keycloak([string]$Method, [string]$Path, $Body) {
    $request = @{
        Method = $Method; Uri = "$KeycloakUrl/admin/realms$Path"
        Headers = @{ Authorization = "Bearer $(Get-AdminToken)" }
    }
    if ($null -ne $Body) {
        $request.Body = ConvertTo-Json -InputObject $Body -Depth 10
        $request.ContentType = "application/json"
    }
    # Through a variable, so that a JSON array is enumerated and an empty one counts as nothing.
    $response = Invoke-RestMethod @request
    $response
}

# Realm
$exists = (Invoke-Keycloak Get "") | Where-Object { $_.realm -eq $realm }
if (-not $exists) {
    Invoke-Keycloak Post "" @{ realm = $realm; enabled = $true } | Out-Null
    Write-Host "Created realm $realm."
}

$settings = @{}
foreach ($key in $realmDefinition.Keys | Where-Object { $_ -notin "roles", "clients", "users", "identityProviders" }) {
    $settings[$key] = $realmDefinition[$key]
}
# One mail switch (architecture 4.8).
$smtpHost = Get-Setting "KEYCLOAK_SMTP_HOST"
if ($null -eq $smtpHost) { $smtpHost = "mailpit" }
if ($smtpHost) {
    $settings.smtpServer.host = $smtpHost
} else {
    $settings.smtpServer = @{}
}
$settings.verifyEmail = [bool]$smtpHost
$settings.resetPasswordAllowed = [bool]$smtpHost
Invoke-Keycloak Put "/$realm" $settings | Out-Null

# Roles
$existingRoles = @(Invoke-Keycloak Get "/$realm/roles")
foreach ($role in $realmDefinition.roles.realm) {
    if ($existingRoles.name -ccontains $role.name) {
        Invoke-Keycloak Put "/$realm/roles/$($role.name)" $role | Out-Null
    } else {
        Invoke-Keycloak Post "/$realm/roles" $role | Out-Null
        Write-Host "Created role $($role.name)."
    }
}

# Clients and their mappers
foreach ($client in $realmDefinition.clients) {
    $mappers = $client.protocolMappers
    $client.Remove("protocolMappers")
    if (-not $client.publicClient) { $client.secret = Get-Required "HMS_ADMIN_CLIENT_SECRET" }

    $query = "/$realm/clients?clientId=$($client.clientId)"
    $current = @(Invoke-Keycloak Get $query)
    if ($current.Count -eq 0) {
        Invoke-Keycloak Post "/$realm/clients" $client | Out-Null
        Write-Host "Created client $($client.clientId)."
        $current = @(Invoke-Keycloak Get $query)
    } else {
        $client.id = $current[0].id
        Invoke-Keycloak Put "/$realm/clients/$($client.id)" $client | Out-Null
    }

    $mapperPath = "/$realm/clients/$($current[0].id)/protocol-mappers/models"
    $existingMappers = @(Invoke-Keycloak Get $mapperPath)
    foreach ($mapper in $mappers) {
        $match = $existingMappers | Where-Object { $_.name -ceq $mapper.name }
        if ($match) {
            $mapper.id = $match.id
            Invoke-Keycloak Put "$mapperPath/$($match.id)" $mapper | Out-Null
        } else {
            Invoke-Keycloak Post $mapperPath $mapper | Out-Null
        }
    }
}

# Identity providers. Google needs both keys; without them it is switched off, never deleted (architecture 4.8).
$googleId = Get-Setting "GOOGLE_CLIENT_ID"
$googleSecret = Get-Setting "GOOGLE_CLIENT_SECRET"
$currentProviders = @(Invoke-Keycloak Get "/$realm/identity-provider/instances")
foreach ($identityProvider in $realmDefinition.identityProviders) {
    $alias = $identityProvider.alias
    if ($alias -cne "google") { throw "The script has no key settings for identity provider '$alias'." }

    $current = $currentProviders | Where-Object { $_.alias -ceq $alias }
    $path = "/$realm/identity-provider/instances"
    if ($googleId -and $googleSecret) {
        $identityProvider.enabled = $true
        $identityProvider.config.clientId = $googleId
        $identityProvider.config.clientSecret = $googleSecret
        if ($current) {
            Invoke-Keycloak Put "$path/$alias" $identityProvider | Out-Null
        } else {
            Invoke-Keycloak Post $path $identityProvider | Out-Null
        }
        Write-Host "Google sign-in is on."
    } else {
        if ($current -and $current.enabled) {
            # The stored settings are sent back; Keycloak keeps a masked secret as it is.
            $current.enabled = $false
            Invoke-Keycloak Put "$path/$alias" $current | Out-Null
        }
        Write-Host "Google sign-in is off: GOOGLE_CLIENT_ID and GOOGLE_CLIENT_SECRET are not both set."
    }
}

# Demo users: created once, unless HMS_SEED_DEMO is set to something else than true. Password and roles are never
# changed afterwards: a demo user can be deleted, and anyone may then register that name.
$seedDemo = Get-Setting "HMS_SEED_DEMO"
$demoUsers = (-not $seedDemo -or $seedDemo -eq "true") ? $realmDefinition.users : @()
$passwordSettings = @{ "demo-admin" = "HMS_DEMO_ADMIN_PASSWORD"; "demo-user" = "HMS_DEMO_USER_PASSWORD" }
foreach ($user in $demoUsers) {
    $roleNames = $user.realmRoles
    $user.Remove("realmRoles")
    $query = "/$realm/users?exact=true&username=$($user.username)"
    $current = @(Invoke-Keycloak Get $query)
    if ($current.Count -eq 0) {
        $user.credentials = @(@{
                type = "password"; temporary = $false; value = Get-Required $passwordSettings[$user.username]
            })
        Invoke-Keycloak Post "/$realm/users" $user | Out-Null
        Write-Host "Created user $($user.username)."
        $current = @(Invoke-Keycloak Get $query)
        $roles = @($roleNames | ForEach-Object { Invoke-Keycloak Get "/$realm/roles/$_" })
        Invoke-Keycloak Post "/$realm/users/$($current[0].id)/role-mappings/realm" $roles | Out-Null
    }
}

Write-Host "Keycloak realm '$realm' is up to date."
