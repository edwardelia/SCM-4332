# SCM-4332: Events Booking

Assignment 4332 manages event bookings and capacity. A booking can reserve at most three seats.

| Resource | Initial capacity |
|---|---:|
| 4332-R1 | 4352 |
| 4332-R2 | 4357 |
| 4332-R3 | 4362 |

## Architecture and routes

Service A owns booking records and exposes REST, SOAP, and WebSockets. Service B owns the capacity ledger and exposes gRPC through the contract in `Proto/capacity.proto`. State is in memory; restarting either service loses its state. `POST /transactions` creates, `GET /transactions/{id}` reads, `PUT /transactions/{id}` updates, `DELETE /transactions/{id}` cancels, and `POST /admin/reset` restores initial capacity and clears bookings.

Service A listens on port 5101; Service B listens on port 5102. Swagger is at `http://localhost:5101/swagger`; SOAP metadata is at `http://localhost:5101/Availability.svc?wsdl`.

## API security

Set `JWT_SIGNING_KEY` before starting Service A. It must contain at least 32 UTF-8 bytes; startup fails if it is missing or shorter. The issuer and audience come from `JWT_ISSUER` and `JWT_AUDIENCE`, defaulting to `scm-4332-issuer` and `scm-4332-api`. Tokens must use HS256 and pass signature, expiry, issuer, and audience validation, with at most 30 seconds of clock skew.

Generate a process-local key in PowerShell without putting it in source control:

```powershell
$keyBytes = New-Object byte[] 48
[Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($keyBytes)
$env:JWT_SIGNING_KEY = [Convert]::ToBase64String($keyBytes)
$env:JWT_ISSUER = 'scm-4332-issuer'
$env:JWT_AUDIENCE = 'scm-4332-api'
```

For Docker Compose, the same values can be supplied in an ignored `.env` file. Never commit `.env` or a real Kubernetes Secret. The repository contains only `Kubernetes/secret.example.yaml`, with a placeholder.

Create demo tokens with `Scripts/New-Token.ps1`:

```powershell
$userToken = & .\Scripts\New-Token.ps1 -Role user -Subject demo-user
$adminToken = & .\Scripts\New-Token.ps1 -Role admin -Subject demo-admin
$copiedAdminToken = & .\Scripts\New-Token.ps1 -Role admin -Copy
$badToken = & .\Scripts\New-Token.ps1 -Role user -Subject demo-user -BadSignature
$expiredToken = & .\Scripts\New-Token.ps1 -Role user -Expired
$wrongAudienceToken = & .\Scripts\New-Token.ps1 -Role user -WrongAudience
$wrongIssuerToken = & .\Scripts\New-Token.ps1 -Role user -WrongIssuer
```

POST and GET accept either role. PUT, DELETE, and reset require the `admin` role. Missing/invalid tokens return 401; a valid user token on an admin operation returns 403. Swagger remains public and provides a Bearer `Authorize` control. `/ws` requires a valid bearer token in the `Authorization` header before the WebSocket upgrade. SOAP and gRPC have no application authentication and are kept internal by the container and cluster networking configuration.

## Professor demonstration

From a PowerShell terminal at the repository root, start the demo services and generate tokens:

```powershell
.\Scripts\Start-Demo.ps1
```

If no key is available in the environment, the launcher creates a random 48-character key for that PowerShell session only. It never writes the key to a file. Keep the terminal open while using the services and generating tokens. Open `http://localhost:5101/swagger`, click **Authorize**, and paste the printed admin token as-is, without a `Bearer ` prefix.

In Swagger, POST `/transactions` with `{"resourceId":"4332-R1","seats":2}`, copy the returned `id`, GET `/transactions/{id}`, PUT `/transactions/{id}` with `{"resourceId":"4332-R1","seats":3}`, then DELETE `/transactions/{id}`. To demonstrate 401, click **Authorize > Logout** and POST again. To demonstrate 403, authorize with the printed user token and try PUT; user DELETE is also forbidden.

Run the same status sequence from PowerShell with:

```powershell
.\Scripts\Demo-Lifecycle.ps1
```

It prints and checks no-token 401, admin POST 201/GET 200/PUT 200/DELETE 204/final GET 404, four-seat PUT 400, and user PUT/DELETE 403. `Scripts/New-Token.ps1` writes only the raw token to pipeline output; `-Copy` copies the token to the clipboard. Its one-line Swagger hint is host output, not part of the token.

Example REST requests:

```powershell
$headers = @{ Authorization = "Bearer $userToken" }
$booking = Invoke-RestMethod -Method Post -Uri 'http://localhost:5101/transactions' -Headers $headers -ContentType 'application/json' -Body '{"resourceId":"4332-R1","seats":2}'
Invoke-RestMethod -Uri "http://localhost:5101/transactions/$($booking.id)" -Headers $headers
$adminHeaders = @{ Authorization = "Bearer $adminToken" }
Invoke-RestMethod -Method Put -Uri "http://localhost:5101/transactions/$($booking.id)" -Headers $adminHeaders -ContentType 'application/json' -Body '{"resourceId":"4332-R1","seats":3}'
```

The console WebSocket client accepts a token argument or `WS_TOKEN`:

```powershell
$env:WS_TOKEN = $userToken
dotnet run --project Clients/Clients.csproj
dotnet run --project Clients/Clients.csproj -- "$userToken"
```

## Local development

Install the .NET 8 SDK, set `JWT_SIGNING_KEY` as above, and restore/build/test from the repository root:

```powershell
dotnet restore SCM-4332.sln
dotnet build SCM-4332.sln -c Release
dotnet test SCM-4332.sln -c Release
```

Run Service B in one terminal and Service A in another. Set the key in the Service A terminal; set `CAPACITY_ADDRESS` only if Service B is not at its default local address.

```powershell
dotnet run --no-launch-profile --project ServiceB/ServiceB.csproj
dotnet run --no-launch-profile --project ServiceA/ServiceA.csproj
```

With both services running, the live demo scripts generate admin tokens and clean up their bookings:

```powershell
.\Scripts\Test-RestLifecycle.ps1
.\Scripts\Test-SoapAvailability.ps1
.\Scripts\Test-WebSocketEvents.ps1
.\Scripts\Test-Security.ps1
```

The security run writes `Evidence/security-tests.log`. The SOAP operation itself sends no token. The exported SOAP contracts are in `Soap/`; refresh them with `Scripts/Export-SoapContract.ps1` while Service A is running.

## Docker Compose

Supply `JWT_SIGNING_KEY` in the host environment or an untracked `.env`, then run:

```powershell
docker compose build
docker compose up -d
docker compose ps
docker compose down
```

The images are `scm-4332-service-a:1.0` and `scm-4332-service-b:1.0`. Only Service A is published, bound to `127.0.0.1:5101`; port 5102 is not published. Verified container and protected REST output is in `Evidence/docker-containers.log` and `Evidence/docker-rest-integration.log`.

## Kubernetes and internal testing

For a kind cluster named `scm-4332`, set `JWT_SIGNING_KEY` and run the local pipeline:

```powershell
kind create cluster --name scm-4332
.\Scripts\Invoke-LocalPipeline.ps1
```

Skip `kind create cluster` if it already exists. The script refuses a missing or short key, archives the committed revision, restores/builds/tests it, builds and loads both images, applies the namespace, creates `scm-4332-jwt` from the environment, deploys, waits for rollouts, and runs an authenticated REST create/delete through port-forward. Tool executable paths can be passed as script parameters. Logs are written to `Evidence/local-pipeline.log`, `Evidence/kubernetes-restart.log`, and `Evidence/kubernetes-pods.log`. All Kubernetes Services are `ClusterIP`; no NodePort, LoadBalancer, or Ingress is used.

For manual SOAP checks, forward Service A in one terminal and target that local port:

```powershell
kubectl --context kind-scm-4332 -n scm-4332 port-forward service/service-a 15101:5101
.\Scripts\Test-SoapAvailability.ps1 -BaseUrl 'http://127.0.0.1:15101'
```

For internal gRPC testing, forward Service B separately. gRPC uses HTTP/2; a generated client can target the forwarded endpoint with `CAPACITY_ADDRESS=http://127.0.0.1:15102`.

```powershell
kubectl --context kind-scm-4332 -n scm-4332 port-forward service/service-b 15102:5102
```

## Verification and remaining work

The full Release test output is `Evidence/tests.log` (32 passed). The refreshed focused outputs are `Evidence/capacity-tests.log` and `Evidence/grpc-failure-tests.log`. The test suite uses `WebApplicationFactory<Program>` and an in-process fake `CallInvoker` backed by `CapacityManager`; it covers REST CRUD/statuses, input and capacity boundaries, gRPC failures, SOAP availability/faults, WebSocket handshake/subscriptions/events, reset, and JWT cases. The three live API scripts and the security matrix have also passed against Compose.

**Required Jenkins handoff:** Configure the Jenkins string credential with ID `scm-4332-jwt-key`, run the `SCM-4332` job with `DEPLOY_LOCAL=true`, and save the complete successful console output to `Evidence/jenkins-success.log`, overwriting the existing skipped-deployment log. Jenkins is not run from this workspace; the controller/agent version is managed by the Jenkins installation. The pipeline defaults tool parameters to commands on `PATH` and supports explicit executable paths.

## Pinned dependencies and tools

All direct NuGet package versions are pinned in the project files:

| Project | Package | Version |
|---|---|---:|
| ServiceA | CoreWCF.Http | 1.7.0 |
| ServiceA | Google.Protobuf | 3.28.3 |
| ServiceA | Grpc.Net.Client | 2.67.0 |
| ServiceA | Grpc.Tools | 2.67.0 |
| ServiceA | Microsoft.AspNetCore.Authentication.JwtBearer | 8.0.22 |
| ServiceA | Swashbuckle.AspNetCore | 6.6.2 |
| ServiceA | System.IdentityModel.Tokens.Jwt | 8.3.0 |
| ServiceB | Grpc.AspNetCore | 2.57.0 |
| Tests | coverlet.collector | 6.0.0 |
| Tests | Microsoft.AspNetCore.Mvc.Testing | 8.0.22 |
| Tests | Microsoft.NET.Test.Sdk | 17.8.0 |
| Tests | xunit | 2.5.3 |
| Tests | xunit.runner.visualstudio | 2.5.3 |

Verified tool versions in the local environment: .NET SDK 8.0.428, Docker 29.10.2, Docker Compose 5.8.1, kubectl client 1.38.0 (Kustomize 5.8.3), kind 0.33.0, and Windows PowerShell 5.1.26100.8521. The Jenkins controller/agent version was not available from this workspace.

## Sources

The assignment specification and `assignment-config.json` define the business rules and initial data. No external application code is copied into this repository; ASP.NET Core, CoreWCF, gRPC/protobuf, JWT, Swashbuckle, and xUnit are consumed as pinned NuGet packages. See their official Microsoft, CoreWCF, gRPC, Swashbuckle, and xUnit documentation for framework/API references.

See `DEMONSTRATION.md` for the presentation outline.






