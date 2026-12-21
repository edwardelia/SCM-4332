param(
    [ValidateSet("user", "admin")]
    [string]$Role = "user",
    [string]$Subject = "demo-user",
    [ValidateRange(1, 525600)]
    [int]$ExpiresInMinutes = 60,
    [switch]$Copy,
    [switch]$Expired,
    [switch]$WrongAudience,
    [switch]$WrongIssuer,
    [switch]$BadSignature
)

$ErrorActionPreference = "Stop"
$key = [Environment]::GetEnvironmentVariable("JWT_SIGNING_KEY")
if ([string]::IsNullOrEmpty($key) -or [Text.Encoding]::UTF8.GetByteCount($key) -lt 32) {
    throw "JWT_SIGNING_KEY must be set and contain at least 32 bytes."
}

function ConvertTo-Base64Url([byte[]]$Bytes) {
    return [Convert]::ToBase64String($Bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_')
}

$now = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
$expires = if ($Expired) { $now - 60 } else { $now + ($ExpiresInMinutes * 60) }
$issuer = if ($WrongIssuer) { "wrong-issuer" } else { $env:JWT_ISSUER }
$audience = if ($WrongAudience) { "wrong-audience" } else { $env:JWT_AUDIENCE }
if ([string]::IsNullOrEmpty($issuer)) { $issuer = "scm-4332-issuer" }
if ([string]::IsNullOrEmpty($audience)) { $audience = "scm-4332-api" }

$header = @{ alg = "HS256"; typ = "JWT" } | ConvertTo-Json -Compress
$payload = @{
    sub = $Subject
    role = $Role
    iss = $issuer
    aud = $audience
    iat = $now
    exp = $expires
} | ConvertTo-Json -Compress
$unsigned = "$(ConvertTo-Base64Url ([Text.Encoding]::UTF8.GetBytes($header))).$(ConvertTo-Base64Url ([Text.Encoding]::UTF8.GetBytes($payload)))"
$signingKey = if ($BadSignature) { [Text.Encoding]::UTF8.GetBytes("${key}-invalid") } else { [Text.Encoding]::UTF8.GetBytes($key) }
$hmac = [Security.Cryptography.HMACSHA256]::new($signingKey)
try {
    $signature = ConvertTo-Base64Url ($hmac.ComputeHash([Text.Encoding]::UTF8.GetBytes($unsigned)))
}
finally { $hmac.Dispose() }
$token = "$unsigned.$signature"
if ($Copy) {
    Set-Clipboard -Value $token
    Write-Host "Token copied. Paste the raw token into Swagger Authorize."
}
else {
    Write-Host "Paste the raw token into Swagger Authorize."
}
Write-Output $token
