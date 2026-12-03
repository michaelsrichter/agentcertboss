# Telemetry and evidence

[Lifecycle events](events.md) enumerate the public certificate events stored
in the JSON inventory. They are not automatically exported as custom Azure
Monitor events.

The hosted environment provisions Application Insights and Log Analytics and
sets the platform connection string. App Service platform/console logs help
diagnose startup and API failures. This code does not claim custom page-view,
model-selection, AI-cost or distributed-trace instrumentation.

Foundry invocation returns safe response/tool IDs and measured input/output
token counts to the authorized browser. These are execution evidence, not a
billing export. Authentication denials and upstream failures are explicitly
logged with correlation IDs. Passwords, bearer tokens, assertions and private
keys must not be logged or copied into documentation.

See [cost attribution](../cost/README.md) before treating resource-group
monitoring or a budget as a complete solution bill.
