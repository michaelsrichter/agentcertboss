# Health and readiness

A health response says which process can respond. It does not prove that a
model ran or that a certificate has permission.

| Endpoint | Meaning |
|---|---|
| Generic PKI `/health` | Certificate service is running; shared password required remotely |
| Agent portal `/health` | Portal configuration is loaded; no model call |
| Foundry `/readiness` | Hosted .NET process and safe logger configuration are ready |
| Target `/health` | Separate maintenance API process is ready; no model call |
| Agent portal `/v1/agent/status` | An explicit model-free command reached the real hosted process |

Do not poll hosted status continuously. It starts or wakes a metered session.
The public health pages do not schedule model inference. A failed dependency
or certificate check must remain visible, not turn into a canned success.

The release check also tests the intended code revision, current certificate
validity, both actual API paths, an expected denial and actual Monitor rows.
See the [deployment guide](../operations/deploy.md).
