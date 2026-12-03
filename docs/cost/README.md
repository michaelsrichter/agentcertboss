# Running costs

**Plan on roughly USD 30–42 per month at light use.** This is an estimate,
not an invoice or a hard spending cap. It includes the new hosted-agent compute
allowance. The earlier USD 25–35 estimate was for the prompt-agent version and
must not be treated as an unchanged guarantee.

The two code projects have several deployment roles. Three small web apps
share the existing Linux B1 plan; they do not each create a new paid plan.
The hosted Foundry sandbox is separate, usage-based compute.

## Cost parts

| Part | Planning amount |
|---|---:|
| One Central US Linux B1 plan | USD 13.14 for 730 hours |
| Existing private endpoint | USD 7.30 for 730 hours |
| Existing private DNS zone | USD 0.50 |
| Small vault, network and DNS operations | About USD 1–2 |
| Existing monitoring, 30-day retention | USD 3–5 allowance |
| Model tokens, up to 1,000 bounded checks | USD 1–5 allowance |
| Hosted sandbox at light use | About USD 1–6 |
| **Rounded planning total with headroom** | **USD 30–42** |

The fixed web/network rates came from Azure's Retail Prices API on 28 October
2026. Other allowances are assumptions, not measured charges. Tax, your Azure
offer, price changes and unrelated subscription workloads are not included.

## Hosted-agent compute, with current rate evidence

The Azure Retail Prices API was queried on **3 December 2026** for East US 2,
product **Foundry Agents**, SKU **Hosted**, in USD. It returned:

| Meter | Retail rate |
|---|---:|
| Hosted vCPU Usage | USD 0.0994 per CPU-hour |
| Hosted Memory Usage | USD 0.0118 per GiB-hour |

A CPU runs code; a GiB measures memory. The deployed sandbox reserves
0.5 CPU and 1 GiB. Its compute planning rate is:

```text
0.5 × 0.0994 + 1 × 0.0118 = USD 0.0615 per running hour
10 running hours = USD 0.615
100 running hours = USD 6.15
730 running hours = USD 44.895
```

These are resource-time calculations, not a subscription-specific invoice.
Model tokens and tools are separate. See [official pricing](https://azure.microsoft.com/pricing/details/foundry-agent-service/)
and the [Retail Prices API](https://prices.azure.com/api/retail/prices).

The session suspends after five idle minutes. The portal uses one assigned
shared session and does not continuously poll it. Status and certificate
management do not call the model, but waking their hosted session still uses
compute. A kept-busy sandbox running all month could take the total above
USD 50. Do not assume scale-to-idle is a hard budget.

## Model costs

A token is a piece of text. The configured GPT-4.1 mini assumptions are
USD 0.40 per million input tokens and USD 1.60 per million output tokens.
Confirm the effective offer rate in Azure. The model deployment comes from
configuration, not a model name embedded in C#.

One check uses the Agent Framework tool loop. The approved tool can run once;
a repeat is rejected. Each model response has an 800-token output maximum.
The persisted monthly allowance permits at most 1,000 check attempts. Failed
attempts count. Direct use outside the portal is not covered by that control.

## Controls and limits

The resource-group USD 40 budget sends alerts; it does not stop resources.
The workspace has a 0.05 GB daily target cap, which can overshoot. Logs contain
small approved facts, not model content or credentials. The new agent vault
adds no hourly compute worker.

Stop idle test sessions after release checks. To end recurring fixed charges,
remove only the owned demo resource group after saving needed public evidence.
Stopping an individual website does not stop the B1 plan or private endpoint
charge. Never delete shared corporate resources.

The personal USD 150 monthly credit is a billing benefit, not a discount in
these calculations. Other applications also consume that credit.
