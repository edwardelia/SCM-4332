param(
    [string]$Endpoint = "http://localhost:5101/Availability.svc",
    [string]$OutputDirectory = (Join-Path $PSScriptRoot "../Soap")
)

$ErrorActionPreference = "Stop"
New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null
$baseUri = [Uri]$Endpoint
$rootUri = [Uri]("$Endpoint" + "?wsdl")
$pending = [System.Collections.Generic.Queue[Uri]]::new()
$files = @{}
$files[$rootUri.AbsoluteUri] = "Availability.wsdl"
$pending.Enqueue($rootUri)

while ($pending.Count -gt 0) {
    $uri = $pending.Dequeue()
    $response = Invoke-WebRequest -UseBasicParsing -Uri $uri.AbsoluteUri
    $xml = [System.Xml.XmlDocument]::new()
    $xml.PreserveWhitespace = $true
    $xml.LoadXml($response.Content)

    $references = $xml.SelectNodes("//*[local-name()='import' or local-name()='include' or local-name()='redefine']/@location | //*[local-name()='import' or local-name()='include' or local-name()='redefine']/@schemaLocation")
    foreach ($reference in $references) {
        $target = [Uri]::new($uri, $reference.Value)
        if ($target.Host -eq "0.0.0.0" -and $target.Port -eq $baseUri.Port -and $target.AbsolutePath -eq $baseUri.AbsolutePath) {
            $target = [Uri]::new($baseUri, $target.Query)
        }
        if ($target.Scheme -ne $baseUri.Scheme -or $target.Authority -ne $baseUri.Authority -or $target.AbsolutePath -ne $baseUri.AbsolutePath) {
            throw "Unexpected external metadata reference: $target"
        }
        $key = $target.AbsoluteUri
        if (-not $files.ContainsKey($key)) {
            if ($target.Query -match '^\?wsdl=(wsdl[0-9]+)$') {
                $name = "$($Matches[1]).wsdl"
            }
            elseif ($target.Query -match '^\?xsd=(xsd[0-9]+)$') {
                $name = "$($Matches[1]).xsd"
            }
            else { throw "Unrecognized metadata reference: $target" }
            $files[$key] = $name
            $pending.Enqueue($target)
        }
        $reference.Value = $files[$key]
    }

    foreach ($address in $xml.SelectNodes("//*[local-name()='address']/@location")) {
        if ($address.Value -match '^http://0\.0\.0\.0(?::[0-9]+)?/Availability\.svc$') {
            $address.Value = $Endpoint
        }
    }
    $path = Join-Path $OutputDirectory $files[$uri.AbsoluteUri]
    $settings = [System.Xml.XmlWriterSettings]::new()
    $settings.Encoding = [System.Text.UTF8Encoding]::new($false)
    $settings.Indent = $true
    $writer = [System.Xml.XmlWriter]::Create($path, $settings)
    try { $xml.Save($writer) }
    finally { $writer.Dispose() }
    Write-Output "Saved $($files[$uri.AbsoluteUri])"
}

