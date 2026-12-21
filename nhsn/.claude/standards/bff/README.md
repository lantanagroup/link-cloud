# NHSN BFF standards

BFF standard. Applies to writing and reviewing code in `nhsn/NHSN-App-BFF`. The Non-negotiables in `non-negotiables.md` always apply. This file says where each rule lives.

Paths are relative to `nhsn/NHSN-App-BFF/` unless they start with `DotNet/`, `Tests/`, `nhsn/` or `/`.

---

# You are working on -> read

Read the file for each area you touch before you write or review. Most changes touch at least three.

| You are working on | Read |
|---|---|
| Any change (always) | `non-negotiables.md` |
| Which layer code belongs in, the request flow, how to find a feature to copy, build order, UI contract safety | `architecture-layers.md` |
| Calling a Link service: ports, adapters, raw clients, mappers, wire types, paging | `link-gateways.md` |
| Routes, route metadata, handlers, status codes, paging, uploads and downloads | `endpoints.md` |
| Application services, facility scoping, onboarding writes, validation, capability flags, models, efficiency | `services-models.md` |
| Settings classes, `appsettings*.json`, `/app-config.yaml`, lifetimes, `ValidateConfiguration` | `configuration-di.md` |
| Entities, queries, JSON columns, the write lock, migrations, seeding | `persistence.md` |
| Exceptions, handlers, status mapping, logging | `errors-logging.md` |
| JWT, identity, facility context, authorization, secrets, input safety, CORS | `auth-security.md` |
| `CancellationToken`, async code | `cancellation.md` |
| Tests | `testing.md` |
| Comments, pull request titles and descriptions | `comments-pull-requests.md` |
| Running the build and tests, the Pre-PR Checklist | `verification.md` |

A section named inside one file may live in another; use this table to find it.

---

# Precedence: standards over existing code

* Copy naming, structure and idiom from neighbouring code. Never copy a defect.
* Where existing code breaks a rule in these standards, follow the standard.
* Do not fix unrelated existing violations in a pull request about something else. Fix one only when you are already changing that code, and report any you noticed in Open Items.

---

# Project facts

* .NET 10 minimal APIs, EF Core on SQL Server, Serilog, LinkSdk.
* Layers: `Presentation/Endpoints`, `Application/{Interfaces,Services,Models}`, `Domain/{Entities,Enums,Exceptions}`, `Infrastructure/{Link,Errors,Concurrency,...}`, `Persistence/`, `Settings/`, `Localization/`.
* Served under `/api/nhsn-app-bff`; dev port 8079.
* Namespace pattern: `LantanaGroup.Link.Nhsn.App.Bff.<Layer>.<Area>.<Feature>`.
* JSON is camelCase and enums serialize by name (`JsonStringEnumConverter`), both set globally in `Program.cs`.
* Link calls use the system token, never the user's JWT.
* Explicit constructors assigning `private readonly` fields; no null guards (nullable reference types and DI cover it); no MediatR; no FluentValidation.
* Tests use xUnit, Moq and FluentAssertions, in `DotNet/ServiceTests`.
