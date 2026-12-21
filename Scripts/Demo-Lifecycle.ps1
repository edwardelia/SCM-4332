param(
    [string]$BaseUrl = "http://localhost:5101",
    [string]$AdminToken,
    [string]$UserToken
)

$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Net.Http
$client = [System.Net.Http.HttpClient]::new()
$failureCount = 0
$bookingId = $null
$bookingDeleted = $false

function Invoke-Api {
    param(
        [string]$Method,
        [string]$Path,
        [string]$Token,
        [string]$Body
    )

    $request = [System.Net.Http.HttpRequestMessage]::new(
        [System.Net.Http.HttpMethod]::new($Method),
        "$BaseUrl$Path")
    if (-not [string]::IsNullOrEmpty($Token)) {
        $request.Headers.Authorization = [System.Net.Http.Headers.AuthenticationHeaderValue]::new("Bearer", $Token)
    }
    if (-not [string]::IsNullOrEmpty($Body)) {
        $request.Content = [System.Net.Http.StringContent]::new($Body, [Text.Encoding]::UTF8, "application/json")
    }

    try {
        $response = $client.SendAsync($request).GetAwaiter().GetResult()
        try {
            return [pscustomobject]@{
                Status = [int]$response.StatusCode
                Content = $response.Content.ReadAsStringAsync().GetAwaiter().GetResult()
            }
        }
        finally { $response.Dispose() }
    }
    finally { $request.Dispose() }
}

function Check-Status {
    param([string]$Name, [int]$Actual, [int]$Expected)
    if ($Actual -eq $Expected) {
        Write-Host "PASS: $Name returned HTTP $Actual."
    }
    else {
        Write-Host "FAIL: $Name returned HTTP $Actual; expected HTTP $Expected."
        $script:failureCount++
    }
}

try {
    if ([string]::IsNullOrEmpty($AdminToken)) {
        $AdminToken = & (Join-Path $PSScriptRoot "New-Token.ps1") -Role admin -Subject demo-admin
    }
    if ([string]::IsNullOrEmpty($UserToken)) {
        $UserToken = & (Join-Path $PSScriptRoot "New-Token.ps1") -Role user -Subject demo-user
    }

    $createBody = '{"resourceId":"4332-R1","seats":2}'
    $response = Invoke-Api -Method POST -Path "/transactions" -Token "" -Body $createBody
    Check-Status "POST without token" $response.Status 401

    $response = Invoke-Api -Method POST -Path "/transactions" -Token $AdminToken -Body $createBody
    Check-Status "Admin POST" $response.Status 201
    if ($response.Status -eq 201) {
        try { $bookingId = ($response.Content | ConvertFrom-Json).id }
        catch { $bookingId = $null }
        if (-not $bookingId) {
            Write-Host "FAIL: Admin POST returned 201 without a transaction id."
            $failureCount++
        }
    }

    if ($bookingId) {
        $response = Invoke-Api -Method GET -Path "/transactions/$bookingId" -Token $AdminToken
        Check-Status "Admin GET" $response.Status 200

        $response = Invoke-Api -Method PUT -Path "/transactions/$bookingId" -Token $AdminToken -Body '{"resourceId":"4332-R1","seats":3}'
        Check-Status "Admin PUT to 3 seats" $response.Status 200

        $response = Invoke-Api -Method PUT -Path "/transactions/$bookingId" -Token $AdminToken -Body '{"resourceId":"4332-R1","seats":4}'
        Check-Status "Admin PUT to 4 seats" $response.Status 400

        $response = Invoke-Api -Method PUT -Path "/transactions/$bookingId" -Token $UserToken -Body '{"resourceId":"4332-R1","seats":2}'
        Check-Status "User PUT" $response.Status 403

        $response = Invoke-Api -Method DELETE -Path "/transactions/$bookingId" -Token $UserToken
        Check-Status "User DELETE" $response.Status 403

        $response = Invoke-Api -Method DELETE -Path "/transactions/$bookingId" -Token $AdminToken
        Check-Status "Admin DELETE" $response.Status 204
        $bookingDeleted = $response.Status -eq 204

        $response = Invoke-Api -Method GET -Path "/transactions/$bookingId" -Token $AdminToken
        Check-Status "GET after DELETE" $response.Status 404
    }

    if ($failureCount -gt 0) {
        Write-Host "Demo lifecycle completed with $failureCount failed check(s)."
        exit 1
    }
    Write-Host "Demo lifecycle completed: all status checks passed."
}
finally {
    if ($bookingId -and -not $bookingDeleted -and -not [string]::IsNullOrEmpty($AdminToken)) {
        try { $null = Invoke-Api -Method DELETE -Path "/transactions/$bookingId" -Token $AdminToken }
        catch { Write-Warning "Demo booking cleanup failed: $_" }
    }
    $client.Dispose()
}
