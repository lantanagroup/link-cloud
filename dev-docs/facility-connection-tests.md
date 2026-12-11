# Testing a facility's connections

During onboarding, a facility user enters the address of their own server into the NHSN App and tests it:

- **FHIR:** the NHSN App BFF passes the URL to Data Acquisition, which requests `{url}/metadata` and checks that a
  CapabilityStatement comes back.
- **SFTP:** the BFF passes the host, port and credentials to Data Acquisition, which signs in and reads the report
  directory.

The address comes from the user, so without limits they could aim Link at its own network (server-side request
forgery). An allowlist of hosts isn't possible: every hospital has its own, and Link doesn't know it until the user
enters it. Contacting an unknown public host is the feature. The limits are on where the connection can go and what
the user is told.

## The limits

| Limit | Where |
| --- | --- |
| Internal addresses are refused: loopback, private, link-local, cloud metadata and similar | `FacilityHostGuard` and `InternalAddress` in `DotNet/Shared` |
| FHIR: redirects are not followed, and no proxy is used | the `FhirHttpClient` registration in Data Acquisition |
| FHIR: the user is told only whether the test passed; the reason goes to Data Acquisition's logs | `FhirConfigurationGateway` in the BFF |
| FHIR: the same addresses are refused when the URL is saved, because nothing makes a user run the test first | `FacilityAdministrationService.UpdateFhirServerInfoAsync` in the BFF |
| SFTP: a refused host gets the same message as one that doesn't exist | `SftpConnectionTestService` in Data Acquisition |

Both tests check the IP addresses the host resolves to and then connect to those same addresses. Checking the name
first and letting the client resolve it again would let the name change in between.

The FHIR test sends no credentials. The SFTP test sends the ones the user entered or saved for that server.

## Allowing internal addresses

`FacilityConnection:AllowInternalAddresses` permits private and loopback addresses, for stacks whose FHIR or SFTP
server is inside the cluster. Cloud metadata and other reserved addresses stay refused. It is off by default and on
for local Docker and Development. Set it the same for Data Acquisition and the NHSN App BFF. Leave it off in
production.

## Networks where the tests will not work

- **One that only allows outbound traffic through an HTTP proxy.** The FHIR test connects directly.
- **A hospital reached over a private network or VPN.** It is refused, because its address is internal.
