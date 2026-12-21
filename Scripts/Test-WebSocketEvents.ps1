param([string]$BaseUrl = "http://localhost:5101")

$ErrorActionPreference = "Stop"
$socket = [System.Net.WebSockets.ClientWebSocket]::new()
$timeout = [System.Threading.CancellationTokenSource]::new([TimeSpan]::FromSeconds(60))
$bookingId = $null
$token = & (Join-Path $PSScriptRoot "New-Token.ps1") -Role admin
$headers = @{ Authorization = "Bearer $token" }

function Receive-Event {
    $buffer = [byte[]]::new(4096)
    $stream = [System.IO.MemoryStream]::new()
    try {
        do {
            $result = $socket.ReceiveAsync(
                [System.ArraySegment[byte]]::new($buffer),
                $timeout.Token
            ).GetAwaiter().GetResult()
            if ($result.MessageType -eq [System.Net.WebSockets.WebSocketMessageType]::Close) {
                throw "WebSocket closed before the expected event."
            }
            $stream.Write($buffer, 0, $result.Count)
        } while (-not $result.EndOfMessage)
        return [System.Text.Encoding]::UTF8.GetString($stream.ToArray()) | ConvertFrom-Json
    }
    finally { $stream.Dispose() }
}

function Assert-BookingEvent {
    param([string]$Type, [string]$Id)
    $event = Receive-Event
    if ($event.eventType -ne $Type -or $event.transactionId -ne $Id -or
        $event.resourceId -ne "4332-R1" -or $null -eq $event.remainingCapacity) {
        throw "Unexpected WebSocket event: $($event | ConvertTo-Json -Compress)"
    }

    return $event.remainingCapacity
}

try {
    $wsUrl = $BaseUrl -replace '^http', 'ws'
    $socket.Options.SetRequestHeader("Authorization", "Bearer $token")
    $socket.ConnectAsync([Uri]"$wsUrl/ws", $timeout.Token).GetAwaiter().GetResult() | Out-Null
    $bytes = [System.Text.Encoding]::UTF8.GetBytes('{"type":"subscribe","resourceId":"4332-R1"}')
    $socket.SendAsync(
        [System.ArraySegment[byte]]::new($bytes),
        [System.Net.WebSockets.WebSocketMessageType]::Text,
        $true,
        $timeout.Token
    ).GetAwaiter().GetResult() | Out-Null
    $ack = Receive-Event
    if ($ack.type -ne "subscribed" -or $ack.resourceId -ne "4332-R1") {
        throw "Unexpected subscription acknowledgement."
    }
    Write-Output "PASS: Subscription acknowledged."

    $url = "$BaseUrl/transactions"
    $booking = Invoke-RestMethod -Method Post -Uri $url -Headers $headers -ContentType "application/json" -Body '{"resourceId":"4332-R1","seats":2}'
    $bookingId = $booking.id
    $createdRemaining = Assert-BookingEvent "created" $bookingId
    Write-Output "PASS: Created event, remaining capacity $createdRemaining."

    Invoke-RestMethod -Method Put -Uri "$url/$bookingId" -Headers $headers -ContentType "application/json" -Body '{"resourceId":"4332-R1","seats":3}' | Out-Null
    $updatedRemaining = Assert-BookingEvent "updated" $bookingId
    Write-Output "PASS: Updated event, remaining capacity $updatedRemaining."
    if ($updatedRemaining -ne ($createdRemaining - 1)) { throw "Unexpected updated capacity." }

    Invoke-RestMethod -Method Delete -Uri "$url/$bookingId" -Headers $headers | Out-Null
    $cancelledId = $bookingId
    $bookingId = $null
    $cancelledRemaining = Assert-BookingEvent "cancelled" $cancelledId
    Write-Output "PASS: Cancelled event, remaining capacity $cancelledRemaining."
    if ($cancelledRemaining -ne ($createdRemaining + 2)) { throw "Unexpected cancelled capacity." }
    Write-Output "PASS: All events arrived on the same connection."
}
finally {
    if ($bookingId) {
        try { Invoke-RestMethod -Method Delete -Uri "$BaseUrl/transactions/$bookingId" -Headers $headers | Out-Null }
        catch { Write-Warning "Demo booking cleanup failed: $_" }
    }
    $socket.Dispose()
    $timeout.Dispose()
}


