param(
    [string]$DotnetExe = "dotnet",
    [string]$DockerExe = "docker",
    [string]$KindExe = "kind",
    [string]$KubectlExe = "kubectl",
    [string]$WorkRoot = (Join-Path ([IO.Path]::GetTempPath()) "scm-4332-pipeline")
)

$ErrorActionPreference = "Stop"
$repo = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$log = Join-Path $repo "Evidence/local-pipeline.log"
$work = $null
$locationPushed = $false
$transcriptStarted = $false
$oldPath = $env:PATH
$portForward = $null
$smokeBookingId = $null

function Resolve-Tool {
    param([string]$Tool)
    if (Test-Path -LiteralPath $Tool -PathType Leaf) {
        return (Resolve-Path -LiteralPath $Tool).Path
    }
    $command = Get-Command $Tool -ErrorAction Stop
    return $command.Source
}

function Invoke-Checked {
    param([scriptblock]$Command)
    & $Command
    if ($LASTEXITCODE -ne 0) { throw "Command failed with exit code $LASTEXITCODE." }
}

function Invoke-Logged {
    param([string]$Path, [scriptblock]$Command)
    & $Command 2>&1 | Tee-Object -FilePath $Path -Append
    if ($LASTEXITCODE -ne 0) { throw "Command failed with exit code $LASTEXITCODE." }
}

try {
    Start-Transcript -Path $log -Force | Out-Null
    $transcriptStarted = $true
    if ([string]::IsNullOrEmpty($env:JWT_SIGNING_KEY) -or [Text.Encoding]::UTF8.GetByteCount($env:JWT_SIGNING_KEY) -lt 32) {
        throw "JWT_SIGNING_KEY must be set and contain at least 32 bytes."
    }
    $DotnetExe = Resolve-Tool $DotnetExe
    $DockerExe = Resolve-Tool $DockerExe
    $KindExe = Resolve-Tool $KindExe
    $KubectlExe = Resolve-Tool $KubectlExe
    $env:PATH = "$(Split-Path $DockerExe -Parent);$(Split-Path $KubectlExe -Parent);$oldPath"
    $commit = & git -C $repo rev-parse HEAD
    if ($LASTEXITCODE -ne 0) { throw "Could not read the Git commit." }
    Write-Output "Building Git commit $commit"

    New-Item -ItemType Directory -Path $WorkRoot -Force | Out-Null
    $root = (Resolve-Path -LiteralPath $WorkRoot).Path
    $work = Join-Path $root ([guid]::NewGuid().ToString())
    New-Item -ItemType Directory -Path $work | Out-Null
    $archive = Join-Path $work "source.zip"
    Invoke-Checked { git -C $repo archive --format=zip --output=$archive $commit }
    $source = Join-Path $work "source"
    Expand-Archive -LiteralPath $archive -DestinationPath $source
    Push-Location -LiteralPath $source
    $locationPushed = $true

    Write-Output "Restore"
    Invoke-Checked { & $DotnetExe restore SCM-4332.sln }
    Write-Output "Build"
    Invoke-Checked { & $DotnetExe build SCM-4332.sln -c Release --no-restore }
    Write-Output "Test"
    Invoke-Checked { & $DotnetExe test SCM-4332.sln -c Release --no-build --no-restore }

    Write-Output "Build images"
    Invoke-Checked { & $DockerExe build -f Docker/ServiceA.Dockerfile -t scm-4332-service-a:1.0 . }
    Invoke-Checked { & $DockerExe build -f Docker/ServiceB.Dockerfile -t scm-4332-service-b:1.0 . }

    Write-Output "Load images into kind"
    Invoke-Checked { & $KindExe load docker-image scm-4332-service-a:1.0 scm-4332-service-b:1.0 --name scm-4332 }
    Invoke-Checked { & $KubectlExe --context kind-scm-4332 apply -f Kubernetes/namespace.yaml }

    Write-Output "Create Kubernetes JWT Secret"
    $secretYaml = & $KubectlExe --context kind-scm-4332 create secret generic scm-4332-jwt --from-literal="signing-key=$($env:JWT_SIGNING_KEY)" -n scm-4332 --dry-run=client -o yaml
    if ($LASTEXITCODE -ne 0) { throw "Secret manifest generation failed with exit code $LASTEXITCODE." }
    $secretYaml | & $KubectlExe --context kind-scm-4332 apply -f -
    if ($LASTEXITCODE -ne 0) { throw "Secret apply failed with exit code $LASTEXITCODE." }

    Write-Output "Deploy"
    Invoke-Checked { & $KubectlExe --context kind-scm-4332 apply -f Kubernetes/local.yaml }

    $restartLog = Join-Path $repo "Evidence/kubernetes-restart.log"
    Set-Content -Path $restartLog -Value "Kubernetes rolling restart $(Get-Date -Format o)"
    Invoke-Logged $restartLog { & $KubectlExe --context kind-scm-4332 -n scm-4332 rollout restart deployment/service-b }
    Invoke-Logged $restartLog { & $KubectlExe --context kind-scm-4332 -n scm-4332 rollout status deployment/service-b --timeout=120s }
    Invoke-Logged $restartLog { & $KubectlExe --context kind-scm-4332 -n scm-4332 rollout restart deployment/service-a }
    Invoke-Logged $restartLog { & $KubectlExe --context kind-scm-4332 -n scm-4332 rollout status deployment/service-a --timeout=120s }

    $podsLog = Join-Path $repo "Evidence/kubernetes-pods.log"
    & $KubectlExe --context kind-scm-4332 get pods -n scm-4332 -o wide 2>&1 | Tee-Object -FilePath $podsLog
    if ($LASTEXITCODE -ne 0) { throw "Pod status command failed with exit code $LASTEXITCODE." }

    Write-Output "Smoke test through kubectl port-forward"
    $forwardOut = Join-Path $work "port-forward.stdout.log"
    $forwardErr = Join-Path $work "port-forward.stderr.log"
    $portForward = Start-Process -FilePath $KubectlExe -ArgumentList @(
        "--context", "kind-scm-4332", "-n", "scm-4332", "port-forward", "service/service-a", "15101:5101"
    ) -RedirectStandardOutput $forwardOut -RedirectStandardError $forwardErr -PassThru -WindowStyle Hidden
    $ready = $false
    for ($attempt = 0; $attempt -lt 30; $attempt++) {
        if ($portForward.HasExited) { throw "kubectl port-forward exited unexpectedly." }
        try {
            $null = Invoke-WebRequest -UseBasicParsing -Uri "http://127.0.0.1:15101/swagger/index.html" -TimeoutSec 2
            $ready = $true
            break
        }
        catch { }
    }
    if (-not $ready) { throw "Service A did not become available through port-forward." }

    $smokeToken = & (Join-Path $source "Scripts/New-Token.ps1") -Role admin -Subject "local-pipeline-smoke"
    $smokeHeaders = @{ Authorization = "Bearer $smokeToken" }
    $smokeBooking = Invoke-RestMethod -Method Post -Uri "http://127.0.0.1:15101/transactions" -Headers $smokeHeaders -ContentType "application/json" -Body '{"resourceId":"4332-R1","seats":1}'
    $smokeBookingId = $smokeBooking.id
    if (-not $smokeBookingId) { throw "Protected REST smoke test did not return a booking ID." }
    $smokeDelete = Invoke-WebRequest -UseBasicParsing -Method Delete -Uri "http://127.0.0.1:15101/transactions/$smokeBookingId" -Headers $smokeHeaders
    if ([int]$smokeDelete.StatusCode -ne 204) { throw "Protected REST cleanup returned HTTP $($smokeDelete.StatusCode)." }
    $smokeBookingId = $null
    Write-Output "PASS: JWT-protected REST create and delete through port-forward."
    Write-Output "Pipeline completed successfully."
}
finally {
    if ($portForward -and -not $portForward.HasExited) { Stop-Process -Id $portForward.Id -Force }
    if ($smokeBookingId) { Write-Warning "Smoke booking $smokeBookingId may need cleanup." }
    if ($locationPushed) { Pop-Location }
    $env:PATH = $oldPath
    if ($work -and (Test-Path -LiteralPath $work)) {
        $resolved = (Resolve-Path -LiteralPath $work).Path
        $rootResolved = (Resolve-Path -LiteralPath $WorkRoot).Path
        if ((Split-Path $resolved -Parent) -eq $rootResolved -and (Split-Path $resolved -Leaf) -match '^[0-9a-f-]{36}$') {
            Remove-Item -LiteralPath $resolved -Recurse -Force
        }
    }
    if ($transcriptStarted) { Stop-Transcript | Out-Null }
}
