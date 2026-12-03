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
exported as custom telemetry.

The hosted app sends a small set of approved request facts to Azure Monitor:
time, random trace ID, fixed step and flow names, result, duration and release.
Its logger never receives private keys, passwords, certificates, tokens,
signed assertions, request content, prompts, answers, or raw error text.
Broad App Service HTTP, console and authentication exports are disabled.
Resource audit records and metrics are separate from these safe request logs.

The [Request logs view](/monitor) reads approved columns back from the dedicated
workspace through the server. It does not give visitors Azure tokens or let
them write queries. Local prepared events are clearly separate from cloud
rows. The workspace keeps data for 30 days. See [the field list and delivery
checks](../telemetry/events.md), including limits of the credential-marker test.

Foundry receives the synthetic prompt, asset ID, safe tool output, identity
IDs and public certificate fingerprint. Its response state is governed by
the Foundry service's data handling and retention policies. This demonstration
does not implement custom per-conversation deletion or a user-data export
workflow. The browser saves theme preference locally and uses an encrypted
session cookie. See [data flow](../architecture/data-flow.md).
