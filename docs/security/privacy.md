# Privacy and saved data

Use made-up device names and non-identifying owner aliases. No name, email,
contact detail, customer data or workplace conversation is needed.

The generic certificate service saves public certificates and lifecycle events.
It does not save a consumer's private key or an Entra identity record. The
separate agent saves its protected credential state in its own Key Vault secret.
The maintenance API saves public certificate mappings.

Both portals keep only their host's protected visitor cookie. There is no
tracking, session replay, advertising or browser model credential.

The request logger sends a fixed list of safe facts to Azure Monitor:
time, trace ID, flow, step, HTTP status, duration, outcome and release.
It does not accept credentials, request content, prompts, model replies or raw
exception messages. Automatic broad HTTP and console exports are disabled.
See the [complete telemetry contract](../telemetry/events.md).

An Azure Monitor link includes only a workspace resource address and a query
for a random trace/span ID. It contains no Azure token. Opening it still
requires Azure sign-in and workspace read permission. Finding the actual row,
not merely showing an ID, proves storage.

The workspace retains logs for 30 days. A synthetic marker check proves only
the tested release and query window; it is not a promise about every future
change or every old Azure log. Delete owned demo resources to end their data
retention, subject to Azure's Key Vault soft-delete rules.
