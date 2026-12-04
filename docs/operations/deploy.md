# Deploy the two projects

Deployment publishes code and its Azure settings. These steps are for an
authorized operator. Website visitors only need the shared demo password.
The approved subscription is **Richter Cloud 150Credit** in the personal
tenant. Do not copy corporate credentials or change corporate issuer policy.

## What is deployed

| Code project | Deployment |
|---|---|
| AgentCertBoss.Api | Existing green certificate portal and generic API, Central US |
| CertificateAgent, `foundry` mode | Real .NET Microsoft Agent Framework agent in Foundry Agent Service, East US 2 |
| CertificateAgent, `portal` mode | Purple web portal; forwards commands to the hosted endpoint |
| CertificateAgent, `target` mode | Separate remote maintenance API; validates tokens and network client certificates |

The three web roles share the existing Linux B1 plan, not a new paid plan per
site. The Foundry sandbox is separate, metered compute. It uses 0.5 CPU, 1 GiB
memory and a five-minute idle timeout. See [costs](../cost/README.md).

## Operator setup

Use .NET 10, Node.js 24, PowerShell 7 and Azure Developer CLI (azd) 1.36 or
newer with the Foundry agents extension. The current task used azd 1.40.1 and
extension 1.3.0. The installed machine-wide azd 1.25.5 was incompatible.
The compatible copy is task-local, not a replacement of shared machine tools.

Azure CLI and azd can have different signed-in accounts. The corporate azd
account could not access the personal subscription. An isolated
`AZD_CONFIG_DIR` with the documented `auth.useAzCliAuth` option reused the
already signed-in personal Azure CLI. It did not perform a new login or
change global authentication.

The root `azure.yaml` describes **hosted .NET code**, Invocations protocol
2.0. It targets the existing `certboss-personal-foundry/certboss` project and
the configured `gpt-4.1-mini` deployment. No prompt-agent fallback is present.

The ignored azd environment must hold the exact project resource ID, endpoint,
tenant, subscription, deployment name, generic PKI API audience, workload
blueprint and child ID, maintenance URL, agent vault and Monitor destination.
Use supported existing-source initialization to populate Foundry's reserved
deployment state. Do not invent identity or session IDs.

## Release commands

```powershell
.\tools\configure-split-identity.ps1
.\tools\project.ps1 test
.\tools\project.ps1 lint
.\tools\deploy-split.ps1 -DeployHosted
```

Initial resource setup uses `infra/web-demo/split-apps.bicep`; it reuses the
existing plan, private password vault and monitoring workspace. After Foundry
returns the runtime's actual principal ID, `configure-split-access.ps1`
reconciles its application roles and exact-resource Azure roles. The new
agent vault must contain an initialized empty state secret before first use.
Never overwrite an existing credential secret with an empty initializer.

Build only after the final public commit so both HTML code tours link to that
revision. `deploy-split.ps1` builds independent packages, verifies the active
hosted agent, checks it without a model call, updates role-specific
settings, then stops each site before replacing its binaries. Upload is
asynchronous, followed by bounded read-only polling of its exact deployment
ID. The site starts only after Kudu confirms completion. An uncertain upload
is not repeated, and the site remains stopped until reconciled. A ZIP receipt
is not functional verification.

The portal creates its own Foundry session with its managed identity. It saves
only that public handle and version in portal storage. An operator-created
session cannot be handed to the portal: Foundry rejects a different caller.
When the active agent version changes, the portal creates a new session.

The first issuer cutover backs up the public inventory and changes legacy
owner fields to the generic owner contract. The stopped-site migration uses
an ETag, a version marker that blocks an unexpected overwrite. It preserves
certificate bytes and the original CA. It does not import old private keys
into the new hosted runtime.

## Prove the release

1. Both portals show their intended design and the exact source revision.
2. Anonymous management calls return 401; no visitor Entra login is required.
3. Generic PKI read-only machine access cannot issue or retire certificates.
4. Enroll, register and verify a new hosted credential.
5. Run both flows through the purple portal. Inspect each actual status and
   trace link, not only the model's answer.
6. Confirm the linked trace/span rows in Azure Monitor after ingestion delay.
7. Verify a replacement, retire the first key and prove the expected denial.
8. Send a fake credential marker in caller headers and search the complete
   stored test trace. Do not send a real credential as a test marker.
9. Check phone/desktop and light/dark screenshots before final publication.

The operator helper `tools/agent-operator.ps1` uses the purple portal's own
password form. Status, enrollment and lifecycle operations do not call the
model. Only `-Action Run` invokes the Agent Framework.

## Access and network limits

The hosted platform identity and the assigned certificate workload identity
are different. The former accesses Azure services; the latter demonstrates
certificate-backed T1/T2 authentication. Never register the demo key as a
replacement for Foundry's hidden platform credential.

The agent's exact Key Vault secret uses public HTTPS plus Entra role checks,
because the old private issuer vault is not reachable from the default hosted
sandbox. This Private Link gap is tracked in [security](../security/secrets.md).
Graph's credential-only permission is tenant-wide, not blueprint-scoped.
Use one controller and one shared session; no distributed writer lock exists.
