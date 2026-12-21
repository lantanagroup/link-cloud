# Persistence (EF Core / SQL Server)

BFF standard. Applies to writing and reviewing code in `nhsn/NHSN-App-BFF`. The Non-negotiables in `non-negotiables.md` always apply. See `README.md` for where each rule lives.

---

# Persistence (EF Core / SQL Server)

## What Belongs in the BFF Database

* **Only state the BFF owns:** onboarding drafts, workflow and task state, acknowledgements, MRN intake records and option sets, onboarding commits.
* **Anything Link owns stays in Link.** Read it through a gateway every time. Never cache or copy facility, FHIR, census, mapping or report data into BFF tables.
* **Authorization state is never persisted.** `NhsnUserContext` is computed from the JWT only and must never depend on `NhsnAppDbContext`.
* **Secrets are never persisted:** not credentials, tokens, or certificate material.

## Entities and Configuration

* Entities live in `Domain/Entities/<Name>.cs` as plain classes with no EF attributes.
* Each entity has one `public class <Name>Configuration : IEntityTypeConfiguration<<Name>>` in `Persistence/Configurations/`. `ApplyConfigurationsFromAssembly` picks it up, so don't register it by hand.
* Each configuration states:
  * `ToTable("<PluralName>")` and `HasKey(x => x.Id)`;
  * `HasMaxLength` on **every** string. The house sizes are `FacilityId` 64, and `UpdatedBy` and user ids 256;
  * `IsRequired()` on non-nullable columns;
  * indexes, with a comment explaining why. A **unique index** is how get-or-create stays safe under concurrency: a duplicate insert fails instead of silently creating a second row. Get-or-create without one is a defect.
* Add the `DbSet<T>` to `NhsnAppDbContext` as `public DbSet<T> Xs { get; set; } = null!;`.

## Queries

* Read-only queries use `.AsNoTracking()`.
* Lookups keyed by facility use `SingleOrDefaultAsync(x => x.FacilityId == facilityId, cancellationToken)`. Use `Single…` rather than `First…` where uniqueness is guaranteed, so a violation shows up.
* Every EF async call (`ToListAsync`, `AnyAsync`, `SaveChangesAsync`, …) gets the `CancellationToken`.
* Filter in the database, not in memory. Project to only the columns you need for list views, and never return an unbounded result set. Avoid N+1 query patterns.
* Every write stamps `UpdatedOn = DateTime.UtcNow` and `UpdatedBy = _userContext.ExternalUserId`. Always use UTC; never local time.
* **Access pattern:** Application services inject `NhsnAppDbContext` directly. Don't add generic repositories or a unit-of-work abstraction. Put a store class (`I<X>Store` / `<X>Store`) in front of an entity only when reading or writing it is non-trivial, such as JSON documents, schema migration or tolerant parsing.

## JSON-Document Columns

When a column holds a JSON document whose shape changes over time:

* Store an `int SchemaVersion` next to it.
* Read through a schema helper that **migrates on read** to `CurrentVersion`. Log at `Information` when a migration happens.
* **Always write at `CurrentVersion`**, never at the version you read.
* Tolerate malformed JSON: log a `Warning` and return an empty default. Throwing would lock a facility out even though its configuration in Link is intact.

## Raw SQL and the Write Lock

* The only raw SQL is the SQL Server application-lock implementation of `IFacilityWriteLock` (`Infrastructure/Concurrency/`): `sp_getapplock` with `@LockOwner = 'Transaction'`, a per-facility resource name, and parameters passed as `DbParameter`s. Reuse `IFacilityWriteLock`; don't write another lock, semaphore or `lock` statement.
* The lock releases on commit, rollback or connection loss, so there are no orphaned locks and no TTL. It holds a pooled connection across the HTTP calls to Link, which is acceptable at onboarding volumes. The timeout is `FacilityWriteLock:TimeoutMs`. Keep work inside the lock to what must be atomic.
* Don't add other raw SQL, stored procedures, triggers or views. If unavoidable, it must be parameterized (never interpolated) and discussed in the PR.

## Migrations

* Every model change ships a migration with a working **`Up` and `Down`**.
* Create it from the repository root with:
  ```
  dotnet ef migrations add <PascalCaseChange> --project nhsn/NHSN-App-BFF/NHSN-App-BFF.csproj
  ```
  The design-time factory nested in `NhsnAppDbContext` supplies a localdb connection.
* Name migrations after the change.
* Commit the migration, its `.Designer.cs`, and the updated `NhsnAppDbContextModelSnapshot.cs` together.
* Never edit or delete a migration that has already been merged. Add a new one instead.
* Data migrations must be safe to run against existing rows. Give columns you add to existing tables a default value or make them nullable.

## Startup and Seeding

* `Program.cs` runs `app.AutoMigrateEF<NhsnAppDbContext>()` (controlled by the `AutoMigrate` setting, default true), then `NhsnAppSeedData.SeedAsync`.
* Seed code must be **idempotent**: check before inserting, and never overwrite rows a user may have changed.
* The database health check (`DatabaseHealthCheck<NhsnAppDbContext>`, registered under the shared SQL Server health-check name) is already registered.
