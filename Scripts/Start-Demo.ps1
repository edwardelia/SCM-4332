param([string]$DotnetExe = "dotnet")

$ErrorActionPreference = "Stop"
$repo = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$serviceAAlreadyRunning = $false
$generatedSessionKey = $false

if ([string]::IsNullOrEmpty($env:JWT_SIGNING_KEY)) {
    $userKey = [Environment]::GetEnvironmentVariable("JWT_SIGNING_KEY", "User")
    if (-not [string]::IsNullOrEmpty($userKey)) {
        $env:JWT_SIGNING_KEY = $userKey
    }
}

if ([string]::IsNullOrEmpty($env:JWT_SIGNING_KEY)) {
    $keyBytes = New-Object byte[] 36
    $random = [Security.Cryptography.RandomNumberGenerator]::Create()
    try { $random.GetBytes($keyBytes) }
    finally { $random.Dispose() }
    $env:JWT_SIGNING_KEY = [Convert]::ToBase64String($keyBytes)
    $generatedSessionKey = $true
}

if ([Text.Encoding]::UTF8.GetByteCount($env:JWT_SIGNING_KEY) -lt 32) {
    throw "JWT_SIGNING_KEY must contain at least 32 bytes."
}

if ([string]::IsNullOrEmpty($env:JWT_ISSUER)) { $env:JWT_ISSUER = "scm-4332-issuer" }
if ([string]::IsNullOrEmpty($env:JWT_AUDIENCE)) { $env:JWT_AUDIENCE = "scm-4332-api" }

if (Test-Path -LiteralPath $DotnetExe -PathType Leaf) {
    $dotnetPath = (Resolve-Path -LiteralPath $DotnetExe).Path
}
else {
    $dotnetCommand = Get-Command $DotnetExe -ErrorAction Stop
    $dotnetPath = $dotnetCommand.Source
}

function Test-TcpPort {
    param([int]$Port)
    $client = [System.Net.Sockets.TcpClient]::new()
    try {
        $connection = $client.ConnectAsync("127.0.0.1", $Port)
        return $connection.Wait(1000) -and $client.Connected
    }
    catch { return $false }
    finally { $client.Dispose() }
}

function Wait-TcpPort {
    param([int]$Port, [int]$TimeoutSeconds = 60)
    $deadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
    while ([DateTime]::UtcNow -lt $deadline) {
        if (Test-TcpPort $Port) { return }
        [Threading.Thread]::Sleep(250)
    }
    throw "Timed out waiting for port $Port."
}

if (Test-TcpPort 5102) {
    Write-Host "Service B is already answering on port 5102."
}
else {
    Write-Host "Starting Service B in a new window..."
    Start-Process -FilePath $dotnetPath `
        -ArgumentList @("run", "--no-launch-profile", "--project", "ServiceB/ServiceB.csproj") `
        -WorkingDirectory $repo | Out-Null
    Wait-TcpPort 5102
    Write-Host "Service B is answering on port 5102."
}

$serviceAAlreadyRunning = Test-TcpPort 5101
if ($serviceAAlreadyRunning -and $generatedSessionKey) {
    throw "Service A is already running, but this script generated a different session key. Stop Service A and run this script again."
}

if ($serviceAAlreadyRunning) {
    Write-Host "Service A is already answering on port 5101."
}
else {
    Write-Host "Starting Service A in a new window with the same JWT environment..."
    Start-Process -FilePath $dotnetPath `
        -ArgumentList @("run", "--no-launch-profile", "--project", "ServiceA/ServiceA.csproj") `
        -WorkingDirectory $repo | Out-Null
    Wait-TcpPort 5101
    Write-Host "Service A is answering on port 5101."
}

$adminToken = & (Join-Path $PSScriptRoot "New-Token.ps1") -Role admin -Subject demo-admin
$userToken = & (Join-Path $PSScriptRoot "New-Token.ps1") -Role user -Subject demo-user
if ($adminToken -isnot [string] -or $userToken -isnot [string]) {
    throw "Token generation failed."
}

if ($generatedSessionKey) {
    Write-Host "Generated a temporary 48-character JWT_SIGNING_KEY for this PowerShell session only; it was not written to a file."
}
Write-Host "Swagger: http://localhost:5101/swagger"
Write-Host "Admin token (paste raw into Authorize): $adminToken"
Write-Host "User token (paste raw into Authorize): $userToken"
Write-Host "Run .\Scripts\Demo-Lifecycle.ps1 in this same PowerShell session for the lifecycle checks."
