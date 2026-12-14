# Building, running and testing Link Cloud

Commands for the local docker-compose stack, the .NET and Java builds, the test suites and EF migrations. Referenced from `AGENTS.md`.


### Git hooks

```powershell
git config core.hooksPath .githooks   # once per clone
```

The pre-commit hook scans what you stage for secrets with TruffleHog and blocks the commit if it finds one, or if it cannot run the scan. It needs Python 3 on `PATH` (on Windows, a real install, not the Microsoft Store alias) and `curl`, which Git Bash, macOS and Linux all include. The first commit downloads TruffleHog into `.git/tools/`. See [dev-docs/secret-scanning.md](dev-docs/secret-scanning.md).

When `app-config.yaml` is staged, the hook also checks it against its schema, which needs PyYAML in that same Python: `python -m pip install "pyyaml==6.0.*"`. Without PyYAML the hook skips that check and says so; CI still runs it.

### Local stack (required for E2E and most integration work)

```powershell
docker compose up --wait --wait-timeout 300   # bring up the stack and wait for health
docker compose down -v --remove-orphans       # tear everything down (resets volumes)
```

`--wait` implies detached mode, so `-d` is redundant with it. Give it a timeout: without one it waits indefinitely for a service that is never coming up. CI uses `Scripts/check_health.sh` instead — it dumps each unhealthy container's logs to `service-logs/` on timeout, which matters when the runner is gone by the time anyone looks.

SQL Server, MongoDB, Redis and Azurite for this stack are the `x-dev-images` block at the top of `docker-compose.yml`. ServiceTests and the Aspire AppHost read that block (`DotNet/LocalDev/DevStackImages.cs`). The .NET test job's Azurite and SQL Server pre-pull steps read the `sql` and `azurite` lines from the same block. Change a tag there, and only there. The other images in the compose file (Kafka, Grafana, HAPI, the service builds) are not part of it. `mssql_init` stays on `mcr.microsoft.com/mssql-tools`, which is the one-shot client image, not the server.

At the end of a session, `Scripts/docker-compose.disk-cleanup.ps1` (or `Scripts/docker-compose.disk-cleanup.sh`) frees this project's disk. The project name is the compose default for this repository: the directory name, lowercased, with characters outside `[a-z0-9_-]` removed, and it must start with a letter or digit. Every compose command passes that name with `-p` and this repository's compose file with `-f`. The script does not ask compose which name to use. Compose would also read `COMPOSE_PROJECT_NAME` from the process environment and from the repository `.env`, and clearing the process variable does not stop the `.env` value from winning. If either one names a different project, the script prints each name and where it came from. An interactive run asks which project to clean and aborts if you press Enter. A non-interactive run stops unless `-ProjectName` (or `--project-name`) is one of those names. Any other name is refused. It then runs `docker compose down -v --remove-orphans` for that one project, and deletes dangling images that carry that project's label. The Docker build cache is shared by every project on the daemon, so the script asks before `docker builder prune --keep-storage 10GB`. Pass `-PruneBuildCache` (or `--prune-build-cache`) to do that without a prompt, or `-SkipBuildCache` (or `--skip-build-cache`) to skip it. It does not run `docker system prune`, `docker volume prune`, or `docker image prune -a`, and it does not remove named images or another project's volumes. `Scripts/clean-docker.bat` is a different tool: it empties databases, topics and Redis keys inside a stack that is still up. The Aspire AppHost's `link-aspire-*` volumes are not compose volumes; the AppHost readme says how to remove them.

Service ports are listed at the top of `docker-compose.yml` (e.g. fhir 6157, admin-bff 8063, kafka 9092, kafka-ui 9095, loki 3100, grafana 3000, azurite 10000, mssql 1433, mongo 17017). Compose and locally run services read credentials from a root `.env`, which is not committed: copy `.env.example` to `.env` and set its two `CHANGE_ME` passwords (the template says what each needs).

### Aspire AppHost (optional alternative to compose)

```powershell
dotnet run --project DotNet/Link.AspireAppHost --launch-profile http   # dashboard at http://localhost:15190
```

Or choose `Link.AspireAppHost` as the startup project in the IDE. It starts the infrastructure in containers and every service with the settings compose would give it, on ports of its own (each service is its compose port plus 10000), so it can run beside the compose stack. Nothing else references it: compose, the Dockerfiles and CI are unaffected. It is in `link-cloud.sln`, though, so restoring the solution downloads Aspire's dashboard and orchestration packages (about 85 MB, cached once per machine) even if you never run it; restore and build only the projects you work on to avoid that. It needs Docker, Maven, a JDK 21 and Node. Set the Terminology data folder and, if `JAVA_HOME` is not a JDK 21, the JDK in its user secrets. See [DotNet/Link.AspireAppHost/README.md](DotNet/Link.AspireAppHost/README.md).

### Thetis packages

`LantanaGroup.Thetis.Generation.Abstractions` and `LantanaGroup.Thetis.Generation.Engine` come from nuget.org. Both are PolyForm Noncommercial 1.0.0; the license file ships inside each package. Restore and `docker compose build` need no extra NuGet source, token, or sign-in.

If a developer machine still has the old private feed in its own NuGet config, remove that source and any password stored with it (`dotnet nuget list source`, then `dotnet nuget remove source <name>`).

### .NET

```powershell
dotnet build link-cloud.sln                                                 # whole solution
dotnet build DotNet/Account/Account.csproj                                  # one service
dotnet test  DotNet/ServiceTests/ServiceTests.csproj                        # all .NET unit + integration tests
dotnet test  DotNet/ServiceTests/ServiceTests.csproj --filter FullyQualifiedName~Tenant   # one area
```

`ServiceTests` contains both unit tests (no infra) and integration tests (Testcontainers spins up SQL Server + Azurite — Docker must be running). xUnit collections keep integration tests serialized while unit tests run in parallel within the same invocation.

### Backend E2E (requires the docker-compose stack already up and healthy)

```powershell
dotnet test Tests/BackendE2ETests/BackendE2ETests.csproj                                          # all suites
dotnet test Tests/BackendE2ETests/BackendE2ETests.csproj --filter FullyQualifiedName~AdhocReportTest
dotnet test Tests/BackendE2ETests/BackendE2ETests.csproj --filter Category=ApiStabilityTest       # CI uses Category=
dotnet test Tests/BackendE2ETests/BackendE2ETests.csproj --logger "console;verbosity=detailed"
```

Endpoints are read from env vars (see `Tests/BackendE2ETests/README.md` and `TestConfig.cs`); defaults match the local docker-compose ports. The UI caller uses `LINK_UI_BASE_URL` when it is set, then `AUTOMATION_UI_BASE_URL`, then `http://localhost:5258` (the `link-ui` compose port). `http://localhost:5280` is the `dotnet run` port. `http://localhost:5256` is the `automation-ui` compose port. Each test seeds deterministic FHIR data and validates with **strict prediction-vs-actual reconciliation** — generated input drives an exact expected count for every downstream layer (manifest, ABS NDJSON, Report/DA/Normalization/Validation DBs), and a deviation in either direction fails the run.

### Java

```bash
cd Java
mvn clean test                                          # build + unit-test all modules (CI does this)
mvn -pl measureeval -am clean package                   # one module + its deps (the `shared` lib)
mvn -P cli -pl measureeval -am clean package            # build measureeval as a CLI jar (FileSystemInvocation main)
```

MeasureEval's tests need Docker running: Testcontainers brings up MongoDB.

### Admin UI

```powershell
cd Web/Admin.UI
npm install
npm start                                               # ng serve on :4200, proxied via proxy.conf.json
npm test                                                # ng test (karma + jasmine)
npm run build
```

### EF Core migrations

Entity changes that persist via EF Core **must** ship a migration that supports both upgrade *and* downgrade. Migrations live alongside each service (e.g. `DotNet/Account/Migrations/`):

```powershell
dotnet ef migrations add <Name> --project DotNet/Account/Account.csproj
dotnet ef database update     --project DotNet/Account/Account.csproj
```
