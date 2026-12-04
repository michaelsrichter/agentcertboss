# Model content and tool safeguards

Microsoft Agent Framework runs inside the real Foundry hosted process. The
model deployment comes from configuration. Its existing platform content
filters remain enabled. The generic certificate service has no model or
prompt code.

No separate safety evaluation suite is claimed. Continuous integration uses
`FAKE_AI=1` and fake external services, not paid model calls.

## A model cannot grant access

The registered C# tool fixes the chosen asset, certificate and flow in a
closure, a function that keeps those server-controlled values. The model
cannot choose a URL, private key or directory identity. The tool can execute
once per check. The framework loop permits at most two model requests, with
800 output tokens per response. Unknown or repeated tool requests do not
become successful evidence.

Certificate enrollment and directory lifecycle actions are explicit commands.
They do not require a model call. The private key, PFX, password, signed
assertions and bearer tokens are never returned to the model.

The browser escapes the model answer as text. It shows actual HTTP results,
trace IDs and Azure Monitor links separately. An optimistic model sentence
cannot change an Entra or mTLS denial into permission.

Use made-up device data only. Do not put credentials, employee details,
customer data or workplace conversations in prompts. A failed authentication
check can still consume model tokens.
