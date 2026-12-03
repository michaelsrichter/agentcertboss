# Security boundaries

The hosted demo uses shared-password sessions for visitors. The maintenance
API separately validates a workload token or a real TLS client certificate.
Neither is a substitute for the other.

Read [authentication](auth.md), [private-key handling](secrets.md),
[threats](threat-model.md), [rate limits](rate-limiting.md),
[privacy](privacy.md) and [model/tool safeguards](content-filtering.md).

Local development management is unauthenticated and loopback-only. Hosted
management requires the shared-password cookie. Only the exact token-protected
maintenance route and the separate loopback mTLS route have workload-auth
exceptions; arbitrary identity headers do not bypass visitor authentication.

The real Agent ID certificate is registered in the personal tenant and both
authentication paths succeeded. Automatic Graph rotation/removal is also verified.
The hosting identity's explicit credential-only Graph grant is tenant-wide,
not scoped to this blueprint. Unverified credentials fail closed. This is a
proof of concept, not a production CA, HSM, identity-governance system or
per-person administrative portal.
