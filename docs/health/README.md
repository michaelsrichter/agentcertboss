# Health check

`GET /health` returns `{"status":"ok"}` when the local API is running. This is
a liveness check only. It does not prove that Microsoft Entra, Microsoft
Foundry, Microsoft Graph, or an Azure resource is reachable.

The endpoint listens on the local HTTP port, `8088`, by default. Hosted health
requires the shared-password session. The health page can show configured
Foundry and credential state without invoking a model or incurring model
tokens; use the Foundry view for an explicit paid live check.
