# Rate limits

The API accepts up to 60 requests per minute from each source IP address.
Requests above that limit receive HTTP `429`. The API also limits request
bodies to 64 KB.

These limits reduce accidental overload during a local demo. They are not a
replacement for authentication. The certificate-management routes are
unauthenticated and must stay on loopback until an access control layer is
added. A reverse proxy may also make all requests appear to come from one IP,
so the limit must be tested again after deployment.
