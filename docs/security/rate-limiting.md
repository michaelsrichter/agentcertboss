# Request limits

The web APIs limit request rates and reject excess calls with HTTP 429.
Login submissions are capped at ten per minute per host. Request bodies are
limited to 64 KB. Limits are demonstration guardrails, not a distributed
protection service or a substitute for authentication.

The agent portal allows up to 60 API requests per minute in its process.
The hosted runtime serializes credential changes so one process does not
overwrite its own state. Do not run competing controllers or sessions.

The protected credential state permits at most 1,000 model-check attempts per
UTC month. UTC is Coordinated Universal Time. Failed attempts count too.
Each approved tool executes once; the model loop allows two requests with
800 output tokens per response.

Status, enrollment and lifecycle commands do not call the model. They can
still wake metered hosted compute. The UI does not poll hosted status
continuously, and a session suspends after five idle minutes.

The shared password is required for public management. Machine API roles and
the remote maintenance authentication checks remain separate. Only local
issuer development may use unauthenticated loopback access.
