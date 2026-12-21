param([string]$BaseUrl = "http://localhost:5101")

$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Net.Http
$repo = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$log = Join-Path $repo "Evidence/security-tests.log"
$transcriptStarted = $false
$client = [System.Net.Http.HttpClient]::new()
$id = $null
$admin = $null

function New-DemoToken {
    param([string]$Role = "user", [string[]]$Flags = @())
    $arguments = @{ Role = $Role }
    foreach ($flag in $Flags) { $arguments[$flag.TrimStart('-')] = $true }
    return (& (Join-Path $PSScriptRoot "New-Token.ps1") @arguments | Select-Object -Last 1)
}

function Invoke-Api {
    param([string]$Method, [string]$Path, [string]$Token, [string]$Body)
    $request = [System.Net.Http.HttpRequestMessage]::new([System.Net.Http.HttpMethod]::new($Method), "$BaseUrl$Path")
    if ($Token) { $request.Headers.Authorization = [System.Net.Http.Headers.AuthenticationHeaderValue]::new("Bearer", $Token) }
    if (-not [string]::IsNullOrEmpty($Body)) { $request.Content = [System.Net.Http.StringContent]::new($Body, [Text.Encoding]::UTF8, "application/json") }
    try {
        $response = $client.SendAsync($request).GetAwaiter().GetResult()
        try { return @{ Status = [int]$response.StatusCode; Content = $response.Content.ReadAsStringAsync().GetAwaiter().GetResult() } }
        finally { $response.Dispose() }
    }
    finally { $request.Dispose() }
}

function Assert-Status {
    param([string]$Name, [int]$Expected, [string]$Method, [string]$Path, [string]$Token, [string]$Body)
    $result = Invoke-Api $Method $Path $Token $Body
    if ($result.Status -ne $Expected) { throw "$Name expected HTTP $Expected, received $($result.Status)." }
    Write-Host "PASS: $Name returned HTTP $Expected."
    return $result
}

function Assert-WebSocketStatus {
    param([string]$Name, [string]$Token, [int]$Expected)
    if ($Expected -eq 401) {
        $request = [System.Net.Http.HttpRequestMessage]::new([System.Net.Http.HttpMethod]::Get, "$BaseUrl/ws")
        $request.Headers.TryAddWithoutValidation("Connection", "Upgrade") | Out-Null
        $request.Headers.TryAddWithoutValidation("Upgrade", "websocket") | Out-Null
        $request.Headers.TryAddWithoutValidation("Sec-WebSocket-Version", "13") | Out-Null
        $request.Headers.TryAddWithoutValidation("Sec-WebSocket-Key", [Convert]::ToBase64String([Guid]::NewGuid().ToByteArray())) | Out-Null
        if ($Token) { $request.Headers.Authorization = [System.Net.Http.Headers.AuthenticationHeaderValue]::new("Bearer", $Token) }
        try {
            $response = $client.SendAsync($request).GetAwaiter().GetResult()
            try {
                if ([int]$response.StatusCode -ne $Expected) { throw "$Name expected HTTP $Expected, received $([int]$response.StatusCode)." }
            }
            finally { $response.Dispose() }
        }
        finally { $request.Dispose() }
        Write-Host "PASS: $Name returned HTTP $Expected."
        return
    }

    $socket = [System.Net.WebSockets.ClientWebSocket]::new()
    try {
        if ($Token) { $socket.Options.SetRequestHeader("Authorization", "Bearer $Token") }
        $wsUrl = $BaseUrl -replace '^http', 'ws'
        $null = $socket.ConnectAsync([Uri]"$wsUrl/ws", [Threading.CancellationToken]::None).GetAwaiter().GetResult()
        return $socket
    }
    catch { $socket.Dispose(); throw }
}

try {
    Start-Transcript -Path $log -Force | Out-Null
    $transcriptStarted = $true
    $null = Assert-Status "Missing token" 401 POST "/transactions" $null '{"resourceId":"4332-R1","seats":1}'
    $invalidCases = @(
        @{ Name = "Garbage token"; Token = "not-a-jwt" },
        @{ Name = "Expired token"; Token = (New-DemoToken user @("Expired")) },
        @{ Name = "Wrong audience"; Token = (New-DemoToken user @("WrongAudience")) },
        @{ Name = "Wrong issuer"; Token = (New-DemoToken user @("WrongIssuer")) },
        @{ Name = "Bad signature"; Token = (New-DemoToken user @("BadSignature")) }
    )
    foreach ($case in $invalidCases) {
        $null = Assert-Status $case.Name 401 POST "/transactions" $case.Token '{"resourceId":"4332-R1","seats":1}'
    }

    $user = New-DemoToken
    $admin = New-DemoToken admin
    $created = Assert-Status "User POST" 201 POST "/transactions" $user '{"resourceId":"4332-R1","seats":1}'
    $booking = $created.Content | ConvertFrom-Json
    $id = $booking.id
    $null = Assert-Status "User GET" 200 GET "/transactions/$id" $user $null
    $updateBody = '{"resourceId":"4332-R1","seats":2}'
    $null = Assert-Status "User PUT" 403 PUT "/transactions/$id" $user $updateBody
    $null = Assert-Status "User DELETE" 403 DELETE "/transactions/$id" $user $null
    $null = Assert-Status "Admin PUT" 200 PUT "/transactions/$id" $admin $updateBody
    $null = Assert-Status "Admin DELETE" 204 DELETE "/transactions/$id" $admin $null
    $id = $null

    Assert-WebSocketStatus "WebSocket without token" $null 401 | Out-Null
    Assert-WebSocketStatus "WebSocket invalid token" "not-a-jwt" 401 | Out-Null
    $socket = Assert-WebSocketStatus "WebSocket valid token" $user 101
    Write-Host "PASS: WebSocket valid token returned HTTP 101."
    try {
        $message = [Text.Encoding]::UTF8.GetBytes('{"type":"subscribe","resourceId":"4332-R1"}')
        $null = $socket.SendAsync([ArraySegment[byte]]::new($message), [System.Net.WebSockets.WebSocketMessageType]::Text, $true, [Threading.CancellationToken]::None).GetAwaiter().GetResult()
        $buffer = [byte[]]::new(1024)
        $received = $socket.ReceiveAsync([ArraySegment[byte]]::new($buffer), [Threading.CancellationToken]::None).GetAwaiter().GetResult()
        $ack = [Text.Encoding]::UTF8.GetString($buffer, 0, $received.Count) | ConvertFrom-Json
        if ($ack.type -ne "subscribed") { throw "Expected WebSocket subscribe acknowledgement." }
        Write-Host "PASS: WebSocket valid token received subscribe acknowledgement."
    }
    finally { $socket.Dispose() }
}
catch {
    Write-Output "FAIL: $_"
    throw
}
finally {
    if ($id) {
        try { $null = Invoke-Api DELETE "/transactions/$id" $admin $null }
        catch { Write-Warning "Security demo booking cleanup failed: $_" }
    }
    $client.Dispose()
    if ($transcriptStarted) { Stop-Transcript | Out-Null }
}
