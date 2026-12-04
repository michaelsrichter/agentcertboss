# Security boundaries

The generic certificate service signs public requests. The hosted agent owns
its private key. The remote maintenance API decides whether to allow access.
These are separate responsibilities.

Read [authentication](auth.md), [key custody](secrets.md),
[threats](threat-model.md), [request limits](rate-limiting.md),
[privacy](privacy.md) and [model safeguards](content-filtering.md).

Visitors use separate host-only password sessions. The certificate service
also accepts narrow machine roles. The maintenance API separately validates
the child workload token or a real network TLS client certificate.
Neither proof substitutes for the other.

The hosted platform identity is not the assigned user-owned certificate
blueprint/child. The former accesses Azure services; the latter demonstrates
the two API authentication patterns. Hidden platform credentials are not
replaced.

Graph's explicit credential-management permission remains tenant-wide.
The new agent vault's public network endpoint is a tracked Private Link gap,
protected by Entra exact-secret authorization. This demonstration is not
production PKI or a per-person administrative portal.
