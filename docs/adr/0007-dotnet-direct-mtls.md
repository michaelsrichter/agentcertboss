# ADR 0007: Use .NET for direct mTLS

- Status: accepted
- Date: 2026-10-21
- Context: The demo must terminate mTLS at the API and inspect a presented client certificate. Kestrel exposes the certificate directly to the request handler.
- Decision: Use a .NET 10 minimal API for certificate issuance, inventory, token validation, and the mTLS endpoint.
- Consequences:
  - Kestrel can require a client certificate on a dedicated local TLS listener.
  - .NET can create and inspect X.509 certificates without a separate crypto service.
  - Azure hosting still needs a live test to confirm that client certificates reach the app unchanged.
