# Model content and tool safeguards

The Foundry view invokes a real managed prompt agent using the existing model
deployment configured in `config/models.json`. The separate scripted lab has
no model call. Foundry inference is subject to the existing deployment's
platform content filters; no filter policy was disabled for this demo.

The observed live model response contained platform content-filter results.
That is not a claim that every attack was evaluated or that a custom safety
evaluation suite was run.

## Tools are not trusted instructions

The runtime accepts exactly one approved `check_maintenance` function call.
It checks the tool name, count and exact synthetic asset before execution.
The model cannot choose an outbound URL, invoke arbitrary code, register a
tenant identity or download a private key.

The final model answer is escaped as text. Actual authentication outcomes
are displayed separately from that answer. An optimistic sentence cannot
convert an Entra or mTLS denial into access.

Use synthetic prompts only. Do not place credentials, employee details,
customer information or private certificate keys in prompts. Model requests
incur usage charges even when the subsequent authentication attempt fails.
