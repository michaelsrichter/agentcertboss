# Privacy and stored data

The scripted lab uses synthetic identities; the Foundry view uses real Entra
agent object IDs with sample asset IDs. The demo does not ask for
names, email addresses, phone numbers, or other contact details. Sponsor and
owner fields must be non-identifying aliases. The API rejects email addresses
and limits metadata to approved demo values.

The local inventory stores agent and blueprint IDs, certificate details, and
lifecycle events. These IDs may identify objects in a real tenant. Keep the
inventory and client state outside the repository. Do not attach real
employee, customer, or partner information to a test certificate.

The service keeps up to 1,000 lifecycle events. Certificate inventory has no
automatic retention limit yet. Local certificate lifecycle events are not
exported as custom telemetry. The hosted deployment has Application Insights,
Log Analytics and platform console diagnostics; operational logs may include
request metadata and correlation IDs, but must not include credential values.

Foundry receives the synthetic prompt, asset ID, safe tool output, identity
IDs and public certificate fingerprint. Its response state is governed by
the Foundry service's data handling and retention policies. This demonstration
does not implement custom per-conversation deletion or a user-data export
workflow. The browser saves theme preference locally and uses an encrypted
session cookie. See [data flow](../architecture/data-flow.md).
