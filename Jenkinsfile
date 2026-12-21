pipeline {
    agent any

    options {
        skipDefaultCheckout(true)
    }

    parameters {
        booleanParam(
            name: 'DEPLOY_LOCAL',
            defaultValue: true,
            description: 'Deploy to kind cluster scm-4332'
        )
        string(name: 'DOTNET_EXE', defaultValue: 'dotnet', description: 'dotnet executable or PATH command')
        string(name: 'DOCKER_EXE', defaultValue: 'docker', description: 'docker executable or PATH command')
        string(name: 'KIND_EXE', defaultValue: 'kind', description: 'kind executable or PATH command')
        string(name: 'KUBECTL_EXE', defaultValue: 'kubectl', description: 'kubectl executable or PATH command')
    }

    environment {
        JWT_ISSUER = 'scm-4332-issuer'
        JWT_AUDIENCE = 'scm-4332-api'
    }

    stages {
        stage('Checkout') {
            steps {
                checkout scm
            }
        }

        stage('Restore') {
            steps {
                powershell '''
                    & $env:DOTNET_EXE restore SCM-4332.sln
                    exit $LASTEXITCODE
                '''
            }
        }

        stage('Build') {
            steps {
                powershell '''
                    & $env:DOTNET_EXE build SCM-4332.sln --no-restore
                    exit $LASTEXITCODE
                '''
            }
        }

        stage('Test') {
            steps {
                powershell '''
                    & $env:DOTNET_EXE test SCM-4332.sln -c Release --no-restore
                    exit $LASTEXITCODE
                '''
            }
        }

        stage('Build images') {
            steps {
                powershell '''
                    & $env:DOCKER_EXE build -f Docker/ServiceA.Dockerfile -t scm-4332-service-a:1.0 .
                    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

                    & $env:DOCKER_EXE build -f Docker/ServiceB.Dockerfile -t scm-4332-service-b:1.0 .
                    exit $LASTEXITCODE
                '''
            }
        }

        stage('Load images') {
            when {
                expression { params.DEPLOY_LOCAL }
            }

            steps {
                powershell '''
                    $env:PATH = "C:/Users/Edwar/AppData/Local/Programs/DockerDesktop/resources/bin;$env:PATH"

                    & $env:KIND_EXE load docker-image scm-4332-service-a:1.0 scm-4332-service-b:1.0 --name scm-4332
                    exit $LASTEXITCODE
                '''
            }
        }

        stage('Create secret') {
            when {
                expression { params.DEPLOY_LOCAL }
            }

            steps {
                withCredentials([string(credentialsId: 'scm-4332-jwt-key', variable: 'JWT_SIGNING_KEY')]) {
                    powershell '''
                        if ([string]::IsNullOrEmpty($env:JWT_SIGNING_KEY) -or [Text.Encoding]::UTF8.GetByteCount($env:JWT_SIGNING_KEY) -lt 32) {
                            throw 'Jenkins credential scm-4332-jwt-key must contain at least 32 bytes.'
                        }
                        & $env:KUBECTL_EXE --context kind-scm-4332 apply -f Kubernetes/namespace.yaml
                        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
                        $secretYaml = & $env:KUBECTL_EXE --context kind-scm-4332 create secret generic scm-4332-jwt --from-literal="signing-key=$($env:JWT_SIGNING_KEY)" -n scm-4332 --dry-run=client -o yaml
                        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
                        $secretYaml | & $env:KUBECTL_EXE --context kind-scm-4332 apply -f -
                        exit $LASTEXITCODE
                    '''
                }
            }
        }

        stage('Deploy') {
            when {
                expression { params.DEPLOY_LOCAL }
            }

            steps {
                powershell '''
                    & $env:KUBECTL_EXE --context kind-scm-4332 apply -f Kubernetes/local.yaml
                    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

                    & $env:KUBECTL_EXE --context kind-scm-4332 -n scm-4332 rollout restart deployment/service-b
                    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
                    & $env:KUBECTL_EXE --context kind-scm-4332 -n scm-4332 rollout status deployment/service-b --timeout=120s
                    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

                    & $env:KUBECTL_EXE --context kind-scm-4332 -n scm-4332 rollout restart deployment/service-a
                    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
                    & $env:KUBECTL_EXE --context kind-scm-4332 -n scm-4332 rollout status deployment/service-a --timeout=120s
                    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
                    & $env:KUBECTL_EXE --context kind-scm-4332 get pods -n scm-4332 -o wide
                    exit $LASTEXITCODE
                '''
            }
        }

        stage('Smoke test') {
            when {
                expression { params.DEPLOY_LOCAL }
            }

            steps {
                withCredentials([string(credentialsId: 'scm-4332-jwt-key', variable: 'JWT_SIGNING_KEY')]) {
                    powershell '''
                        $forward = Start-Process -FilePath $env:KUBECTL_EXE -ArgumentList @('--context', 'kind-scm-4332', '-n', 'scm-4332', 'port-forward', 'service/service-a', '15101:5101') -PassThru -WindowStyle Hidden
                        try {
                            $ready = $false
                            for ($attempt = 0; $attempt -lt 30; $attempt++) {
                                if ($forward.HasExited) { throw 'kubectl port-forward exited unexpectedly.' }
                                try {
                                    $null = Invoke-WebRequest -UseBasicParsing -Uri 'http://127.0.0.1:15101/swagger/index.html' -TimeoutSec 2
                                    $ready = $true
                                    break
                                } catch { }
                            }
                            if (-not $ready) { throw 'Service A did not become available through port-forward.' }
                            $token = & .\Scripts\New-Token.ps1 -Role admin -Subject jenkins-smoke
                            $headers = @{ Authorization = "Bearer $token" }
                            $booking = Invoke-RestMethod -Method Post -Uri 'http://127.0.0.1:15101/transactions' -Headers $headers -ContentType 'application/json' -Body '{"resourceId":"4332-R1","seats":1}'
                            if (-not $booking.id) { throw 'Protected REST smoke test did not return a booking ID.' }
                            $deleted = Invoke-WebRequest -UseBasicParsing -Method Delete -Uri "http://127.0.0.1:15101/transactions/$($booking.id)" -Headers $headers
                            if ([int]$deleted.StatusCode -ne 204) { throw 'Protected REST cleanup did not return HTTP 204.' }
                            Write-Output 'PASS: JWT-protected REST create and delete through port-forward.'
                        }
                        finally {
                            if (-not $forward.HasExited) { Stop-Process -Id $forward.Id -Force }
                        }
                    '''
                }
            }
        }
    }
}