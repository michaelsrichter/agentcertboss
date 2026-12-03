# Lifecycle events

The local service writes certificate lifecycle events to its JSON inventory.
It does not send these events to Azure Monitor or another telemetry service.

| Event | When it is written | Stored properties |
|---|---|---|
| `enrolled` | A CSR is accepted and a certificate is issued. | Time, certificate ID, agent identity ID, fixed event detail. |
| `downloaded` | Public certificate data is downloaded. | Time, certificate ID, agent identity ID, output format. |
| `renewed` | A replacement certificate is issued. | Time, new certificate ID, agent identity ID, fixed event detail. |
| `revoked` | A certificate is revoked for compromise or withdrawn privilege. | Time, certificate ID, agent identity ID, fixed reason. |
| `retired` | A certificate is retired or superseded. | Time, certificate ID, agent identity ID, fixed reason. |
| `expired` | A read detects an expired certificate. | Time, certificate ID, agent identity ID, fixed event detail. |

The service does not store a CSR or private key in its event log. Events do
include tenant object IDs, so keep the inventory outside source control.
