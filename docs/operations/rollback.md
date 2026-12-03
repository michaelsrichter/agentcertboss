# Rollback

Rollback means returning to a known working version. Changing the code back
does not undo certificate changes or directory permissions.

**Terms:** An application programming interface (API) handles software requests.
A certificate authority (CA) signs certificates. Entra manages directory
identities; Graph manages the directory records. A tenant is an organization
directory. A blueprint is the parent record that holds the agent's public
certificate. Key Vault stores the passwords used by this demo.

The current personal Central US App Service receives successive application
deployments. There is no automated release promotion or rollback pipeline.
Retain a known-good publish
package before later releases. To redeploy one, use Entra-authenticated ZIP
deployment to the existing site; keep shared-password mode enforced and recheck anonymous
denials before and after publication.

Do not delete the Key Vault CA password or `/home/data/certboss` to roll back
code. They hold the issuing authority and inventory; source rollback does not
restore certificate lifecycle state. Resource deletion requires a separate
decision. There is no visitor Entra sign-in application in the current design.

Pin the prior Foundry agent version in subscription-scoped operator state
and redeploy its matching website configuration if an agent definition is
rolled back. Never delete the historical corporate shared Foundry account;
other projects use it. The personal account is dedicated. Code rollback does not undo Graph credentials or
role assignments. Check and repair those separately through the operator process.

For local testing, stop the API and use the certificate revoke route for any
certificate that should no longer be trusted. The local inventory and
certificate files are stored outside the repository and are not removed by
reverting source changes.
