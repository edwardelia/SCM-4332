param([string]$BaseUrl = "http://localhost:5101")

$ErrorActionPreference = "Stop"
$bookingId = $null
$transactions = "$BaseUrl/transactions"
$token = & (Join-Path $PSScriptRoot "New-Token.ps1") -Role admin
$headers = @{ Authorization = "Bearer $token" }

try {
    $booking = Invoke-RestMethod -Method Post -Uri $transactions -Headers $headers -ContentType "application/json" -Body '{"resourceId":"4332-R1","seats":2}'
    $bookingId = $booking.id
    if (-not $bookingId -or $booking.seats -ne 2) { throw "Create returned an unexpected booking." }
    Write-Output "PASS: POST created a two-seat booking."

    $retrieved = Invoke-RestMethod -Uri "$transactions/$bookingId" -Headers $headers
    if ($retrieved.id -ne $bookingId -or $retrieved.seats -ne 2) { throw "GET returned unexpected data." }
    Write-Output "PASS: GET retrieved the booking."

    $updated = Invoke-RestMethod -Method Put -Uri "$transactions/$bookingId" -Headers $headers -ContentType "application/json" -Body '{"resourceId":"4332-R1","seats":3}'
    if ($updated.seats -ne 3) { throw "PUT returned an unexpected seat count." }
    Write-Output "PASS: PUT updated the booking to three seats."

    try {
        Invoke-RestMethod -Method Put -Uri "$transactions/$bookingId" -Headers $headers -ContentType "application/json" -Body '{"resourceId":"4332-R1","seats":4}' | Out-Null
        throw "Four seats were unexpectedly accepted."
    }
    catch {
        if (-not $_.Exception.Response -or [int]$_.Exception.Response.StatusCode -ne 400) { throw }
    }
    $unchanged = Invoke-RestMethod -Uri "$transactions/$bookingId" -Headers $headers
    if ($unchanged.seats -ne 3) { throw "Rejected update changed the booking." }
    Write-Output "PASS: Four-seat update returned 400 and preserved the booking."

    $deleted = Invoke-WebRequest -UseBasicParsing -Method Delete -Uri "$transactions/$bookingId" -Headers $headers
    $bookingId = $null
    if ([int]$deleted.StatusCode -ne 204) { throw "DELETE returned an unexpected status." }
    Write-Output "PASS: DELETE returned 204."

    try {
        Invoke-RestMethod -Uri "$transactions/$($booking.id)" -Headers $headers | Out-Null
        throw "Cancelled booking was unexpectedly found."
    }
    catch {
        if (-not $_.Exception.Response -or [int]$_.Exception.Response.StatusCode -ne 404) { throw }
    }
    Write-Output "PASS: Cancelled booking returned 404."
}
finally {
    if ($bookingId) {
        try { Invoke-RestMethod -Method Delete -Uri "$transactions/$bookingId" -Headers $headers | Out-Null }
        catch { Write-Warning "Demo booking cleanup failed: $_" }
    }
}
