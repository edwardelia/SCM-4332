param([string]$BaseUrl = "http://localhost:5101")

$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Net.Http
$client = [System.Net.Http.HttpClient]::new()
$bookingId = $null
$token = & (Join-Path $PSScriptRoot "New-Token.ps1") -Role admin
$headers = @{ Authorization = "Bearer $token" }

function Read-SoapAvailability {
    param([string]$ResourceId)
    $escapedId = [System.Security.SecurityElement]::Escape($ResourceId)
    $xml = @"
<soap:Envelope xmlns:soap="http://schemas.xmlsoap.org/soap/envelope/">
  <soap:Body><GetAvailability xmlns="urn:scm:events"><resourceId>$escapedId</resourceId></GetAvailability></soap:Body>
</soap:Envelope>
"@
    $request = [System.Net.Http.HttpRequestMessage]::new([System.Net.Http.HttpMethod]::Post, "$BaseUrl/Availability.svc")
    $request.Headers.TryAddWithoutValidation("SOAPAction", '"urn:scm:events/IAvailability/GetAvailability"') | Out-Null
    $request.Content = [System.Net.Http.StringContent]::new($xml, [System.Text.Encoding]::UTF8, "text/xml")
    try {
        $response = $client.SendAsync($request).GetAwaiter().GetResult()
        try {
            return @{
                Status = [int]$response.StatusCode
                Body = $response.Content.ReadAsStringAsync().GetAwaiter().GetResult()
            }
        }
        finally { $response.Dispose() }
    }
    finally { $request.Dispose() }
}

try {
    $before = Read-SoapAvailability "4332-R1"
    if ($before.Status -ne 200) { throw "Initial SOAP request returned HTTP $($before.Status)." }
    [xml]$beforeXml = $before.Body
    $initial = [int]$beforeXml.SelectSingleNode("//*[local-name()='Remaining']").InnerText

    $booking = Invoke-RestMethod -Method Post -Uri "$BaseUrl/transactions" -Headers $headers -ContentType "application/json" -Body '{"resourceId":"4332-R1","seats":2}'
    $bookingId = $booking.id
    $after = Read-SoapAvailability "4332-R1"
    if ($after.Status -ne 200) { throw "SOAP request returned HTTP $($after.Status)." }
    [xml]$afterXml = $after.Body
    $remaining = [int]$afterXml.SelectSingleNode("//*[local-name()='Remaining']").InnerText
    if ($remaining -ne ($initial - 2)) { throw "Expected $($initial - 2) seats, received $remaining." }
    Write-Output "PASS: SOAP reflected the REST booking ($initial to $remaining)."

    $fault = Read-SoapAvailability "INVALID"
    [xml]$faultXml = $fault.Body
    $faultNode = $faultXml.SelectSingleNode("//*[local-name()='Fault']")
    if ($fault.Status -ne 500 -or -not $faultNode) { throw "Expected HTTP 500 with a SOAP Fault." }
    Write-Output "PASS: Unknown resource returned HTTP 500 and a SOAP Fault."
}
finally {
    if ($bookingId) {
        Invoke-RestMethod -Method Delete -Uri "$BaseUrl/transactions/$bookingId" -Headers $headers | Out-Null
        Write-Output "Demo booking cancelled."
    }
    $client.Dispose()
}
