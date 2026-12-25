# Connecting to a facility's servers

A facility user enters the addresses of their own servers into the NHSN App, and Data Acquisition connects to them:

- **FHIR:** the onboarding connection test requests `{url}/metadata` and checks that a CapabilityStatement comes back.
  Data acquisition then reads and searches the same server, including the patient list queries.
- **SFTP:** the connection test signs in and reads the report directory. Census acquisition then downloads files from
  the same server.

The addresses come from the user, so without limits they could aim Link at its own network (server-side request
forgery). An allowlist of hosts isn't possible: every hospital has its own, and Link doesn't know it until the user
enters it. Contacting an unknown public host is the feature. The limits are on where the connection can go and what
the user is told.

## The limits

| Limit | Where |
| --- | --- |
| Internal addresses are refused: loopback, private, link-local, cloud metadata and similar | `FacilityHostGuard` and `InternalAddress` in `DotNet/Shared` |
| Every connection to a facility's FHIR or SFTP server is checked, in the tests and in acquisition | `FacilityHostGuard.CreateHttpHandler`, used by the `FhirHttpClient` registration, `ReadFhirCommand` and `SearchFhirCommand`; `SftpClientService` |
| FHIR: redirects are not followed, and no proxy is used | `FacilityHostGuard.CreateHttpHandler` |
| FHIR test: the user sees Data Acquisition's reason for a failure, which is fixed copy naming the kind of failure (host not found, unreachable, TLS, timeout, HTTP status, not a CapabilityStatement), never the network error's own text (only an unreadable CapabilityStatement adds the FHIR parser's message); internal addresses fail as "could not be reached", the same as a firewalled public host | `ValidateFhirServerConnectionService` in Data Acquisition, `FhirConfigurationGateway` in the BFF |
| SFTP test: a refused host gets the same message as one that doesn't exist | `SftpConnectionTestService` in Data Acquisition |
| Saving a FHIR URL refuses the same addresses, so the user hears about it straight away | `FacilityAdministrationService.UpdateFhirServerInfoAsync` in the BFF |

The protection is the check at connect time. The check on save only gives earlier feedback: a name can resolve
differently later, and one that doesn't resolve yet is allowed.

Each connection looks up the host's IP addresses, checks them all, and then connects to those same addresses. Checking
the name first and letting the client resolve it again would let the name change in between.

The FHIR test sends no credentials. Acquisition sends the facility's configured FHIR credentials, and the SFTP test and
acquisition send its SFTP credentials, but only to a host that passed the check.

## Allowing internal addresses

`FacilityConnection:AllowInternalAddresses` permits private and loopback addresses, for stacks whose FHIR or SFTP
server is inside the cluster. Cloud metadata and other reserved addresses stay refused. It is off by default and on
for local Docker and Development. Set it the same for Data Acquisition, the Data Acquisition worker and the NHSN App
BFF. Leave it off in production.

## Networks where connections will not work

- **One that only allows outbound traffic through an HTTP proxy.** FHIR connections are made directly.
- **A facility reached over a private network or VPN.** It is refused, because its address is internal.
- **A FHIR server that redirects its API.** The redirect is not followed; the facility needs to enter the final URL.
