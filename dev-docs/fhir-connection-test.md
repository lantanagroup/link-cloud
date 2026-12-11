# Testing a facility's FHIR server connection

During onboarding, a facility user types their FHIR server's base URL into the NHSN App and tests it. The NHSN App
BFF passes the URL to Data Acquisition, which requests `{url}/metadata` and checks that a CapabilityStatement comes
back.

The URL comes from the user, so without limits they could aim Link at its own network (server-side request
forgery). An allowlist of hosts isn't possible: every hospital has its own, and Link doesn't know it until the user
types it. Contacting an unknown public host is the feature. The limits are on where the request can go and what
comes back.

## The limits

| Limit | Where |
| --- | --- |
| Internal addresses are refused: loopback, private, link-local, cloud metadata and similar | `FhirHostGuard` and `InternalAddress` in `DotNet/Shared` |
| Redirects are not followed | the `FhirHttpClient` registration in Data Acquisition |
| The user is told only whether the test passed; the reason goes to Data Acquisition's logs | `FhirConfigurationGateway` in the BFF |
| The same addresses are refused when the URL is saved, because nothing makes a user run the test first | `FacilityAdministrationService.UpdateFhirServerInfoAsync` in the BFF |

The test checks the resolved IP address as it connects and then connects to that same address. Checking the name
first and letting the HTTP client resolve it again would let the name change in between.

The test sends no credentials.

## Allowing internal addresses

`FhirServerConnection:AllowInternalAddresses` turns the address check off, for stacks whose FHIR server is inside the
cluster. It is off by default and on for local Docker and Development. Set it the same for Data Acquisition and the
NHSN App BFF. Leave it off in production.

## Networks where the test will not work

- **An outbound HTTP proxy** would stop the test from working. The connection would then go to the proxy, so the
  check would see the proxy's address, and refuse it if internal.
- **A hospital reached over a private network or VPN** is refused, because its address is internal.
