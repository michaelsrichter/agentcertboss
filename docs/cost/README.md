# Running costs and usage planning

**Plan on USD 25-35 per month for this demo at light usage, before tax.**
That is below the requested USD 50 target. It is an estimate, not a measured
invoice or a guaranteed spending cap. Other applications in the subscription
are not included.

**Terms in this estimate:** A tenant is an organization directory. Microsoft
Foundry hosts the model and agent instructions. A managed identity is an
Azure-managed identity used by the server. A Personal Information Exchange
(PFX) file holds a certificate and private key. A virtual network (VNet) and
private endpoint provide private service access. Domain Name System (DNS)
resolves service names to network addresses. A virtual machine (VM) is a
software-based computer. An application programming interface (API) handles
software requests. Tokens per minute (TPM) limits how much model text can be
processed each minute. UTC means Coordinated Universal Time.

## Current personal deployment

The October 2026 migration uses **Richter Cloud 150Credit** in a separate
personal Entra tenant. The website is Linux B1 in **Central US**; its dedicated
Foundry account and GPT-4.1 mini deployment are in **East US 2**.
All Azure resources for this demo are in `rg-certboss-personal-web`, including
Foundry, so its resource-group budget covers both hosting and model use.
No corporate passwords, PFX files, sessions or directory identities are reused.

The original corporate version used a shared Foundry account and a different
budget scope. Do not use that account's whole bill to estimate this deployment.
See [deployment status and evidence](../operations/known-issues.md).

## Monthly estimate

Public fixed-service rates were read from the
[Azure Retail Prices API](https://prices.azure.com/api/retail/prices)
on **28 October 2026**. The first three rows below are rate-based calculations.
The other rows are conservative planning allowances, not verified rate quotes.

| Component | Calculation or assumption | Monthly amount |
|---|---|---:|
| Linux B1, Central US | USD 0.018/hour x 730 hours; one worker | USD 13.14 |
| Standard private endpoint | USD 0.01/hour x 730 hours; one Key Vault endpoint | USD 7.30 |
| Private DNS zone | First-zone list rate, one zone | USD 0.50 |
| **Fixed subtotal** | Hosting and private vault connectivity | **USD 20.94** |
| Key Vault, DNS queries and small network transfers | Low-volume demonstration allowance | USD 1 |
| Diagnostics and logs | Small demo volume, 30-day retention; ingestion controls below | USD 3-5 |
| Foundry inference | Up to 1,000 bounded app checks/month, GPT-4.1 mini | USD 1-5 |
| **Planning total** | Rounded, with headroom | **USD 25-35** |

For a 31-day month (744 hours), the fixed subtotal is USD 21.33. There is no
extra hosted-agent VM, container registry, database, paid search tool or
provisioned model-throughput reservation in this design. Managed identities
and the VNet itself do not add a per-agent compute bill here.

Private endpoint data processing, DNS queries, vault operations, logs, model
tokens, outgoing network traffic and any future license charges still depend on usage and
applicable service terms. Tax, currency conversion, regional changes and your
subscription offer may change the total.

## Model costs in plain language

A token is a piece of text. Azure charges for the text the model reads and
the text it writes. One **Run Foundry check** uses two model requests: first
to request the tool, then to interpret the tool result.

The configured GPT-4.1 mini planning rates are USD 0.40 per million input
tokens and USD 1.60 per million output tokens. These are assumptions in
`config/models.json`, not a live subscription-price lookup. Confirm the
effective rate in the [Azure pricing calculator](https://azure.microsoft.com/pricing/calculator/)
and [Azure OpenAI pricing](https://azure.microsoft.com/pricing/details/azure-openai/).

```text
Model charge =
  total input tokens / 1,000,000 * input price
  + total output tokens / 1,000,000 * output price
```

For 1,000 checks with a combined 4,000 input tokens per check and the app's
combined 1,100 output-token maximum, that formula gives USD 3.36. Real usage
appears in each check's technical evidence; do not estimate from message count
alone. Failed authentication and failed model attempts can still incur charges.

The former GPT-4o mini version rejected new deployments as deprecating during
migration. GPT-4.1 mini was successfully provisioned instead. Both are model
names, not guarantees of permanent price or availability.

## Cost controls actually implemented

The verified Graph rotation/removal path reuses the existing hosting managed
identity. Its credential-only directory permission adds no Azure hosting
resource or paid license in this deployment. The USD 25-35/month light-use
estimate is unchanged; certificate-only lifecycle operations do not invoke the
model, but the live Foundry checks used to demonstrate them do.

The safe request logger reuses the existing Application Insights resource
and workspace. It sends a few small records per agent check, not prompts,
answers or credentials. Reading the fixed log view does not call the model.
No new paid service or hosting worker was added. The existing USD 3-5
monitoring allowance is still a planning estimate, not a measured log bill.

| Control | What it does | What it does not do |
|---|---|---|
| One Linux B1 worker | Avoids autoscale and larger-host costs | Stopping the website alone does not stop App Service plan charges |
| Persistent 1,000-attempt monthly model limit | Reserves a check before invoking Foundry; failed attempts count; restart does not reset it; resets at the UTC calendar month | Does not limit direct use of the Foundry account outside this app |
| Maximum output tokens: 500 + 600 | Bounds generated tokens across the two model calls | Input context and token rates still matter |
| Low model TPM quota | Limits request throughput; Global Standard is pay-per-token | Is not a monthly spending cap or prepaid reservation |
| Log Analytics daily target: 0.05 GB | Reduces the potential ingestion volume | Azure caps are delayed and can overshoot; some ingestion categories may be exempt |
| USD 40 resource-group budget | Alerts at 80% actual and 100% forecast, covering the dedicated Foundry account too | Does not automatically turn off resources or prevent spending |
| Shared password and request limits | Reduces anonymous access and accidental repeated use | Every password holder can change shared demo state |

Once the monthly model allowance is exhausted, the API returns HTTP 429 with
`foundry_monthly_limit`. Documentation, certificate management and the
independent scripted mutual Transport Layer Security (mTLS) demo remain
available. mTLS checks certificates on both sides of a secure connection. This is intentionally a
single-worker demonstration, not a distributed quota service.

The monthly allowance is a cost control, not a promise that Azure can never
bill USD 50. Resource changes, direct model calls, log spikes and unrelated
workloads must still be monitored.

## The USD 150 credit

The credit is a billing benefit, not a discount in the estimate above. If the
offer covers these services and sufficient credit remains, this demo would
use approximately USD 25-35 of the monthly credit. Existing applications
also consume that credit. Verify the offer's spending-limit and credit-reset
behavior in Azure; this app does not change subscription billing settings.

## How to verify the bill and stop costs

1. In Azure Cost Management, select **Richter Cloud 150Credit** and filter to
   `rg-certboss-personal-web`. Group by resource and service.
2. Compare actual daily hosting charges with the fixed rates above; include
   all days in the month and allow for billing-data delay.
3. Check model token use and the Foundry TPM configuration. Do not allocate
   another project's inference to this demo.
4. Review the budget notification email and daily log ingestion. Do not use
   a budget alert as a substitute for checking actual costs.
5. To end recurring costs, remove the owned demo resource group after saving
   any required public evidence. Stopping only the app leaves plan, endpoint
   and DNS resources allocated.

Do not delete shared resources used by other applications. Corporate history
and any remaining shared account are outside this personal resource group.
