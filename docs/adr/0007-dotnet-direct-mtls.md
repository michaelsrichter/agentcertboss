# ADR 0007: Use .NET for direct mTLS

This architecture decision record (ADR) explains the server choice.
Transport Layer Security (TLS) protects a connection. Mutual TLS (mTLS)
checks certificates on both sides. An application programming interface (API)
handles requests from software. Kestrel is the .NET web server. It lets the
API inspect a caller's certificate directly.

- Status: Historical; the shared issuance/API process and local listener are superseded by [ADR 0011](0011-two-project-boundary.md). .NET remains the client and validation language.
- Date: 2026-10-21
- Context: The secure mTLS connection must end at the API so it can inspect the caller's certificate. Kestrel exposes that certificate to the request handler.
- Decision: Use a .NET 10 minimal API for certificate issuance, inventory, token validation, and the mTLS endpoint.
- Consequences:
  - Kestrel can require a client certificate on a dedicated local TLS listener.
  - .NET can create and inspect X.509 certificates without a separate crypto service.
  - Azure hosting still needs a live test to confirm that client certificates reach the app unchanged.
