# Operating the demonstration

Start with [deployment](deploy.md), then use the
[presentation walkthrough](web-demo.md). Read [known issues](known-issues.md)
before a meeting.

The certificate service and agent are independent projects. The green issuer
does not call Foundry or Graph. The purple portal calls the real hosted
Invocations endpoint; it has no local agent fallback. The remote maintenance
target is another deployment role of the agent project.

For each release, verify identity roles, current certificate dates, both
authentication flows, expected denial, cloud trace delivery and the exact code
revision. Health and status checks do not invoke the model. Hosted status
still wakes metered compute, so do not poll it continuously.

Keep the source under `C:\src`. Keep local secrets and operator state ignored.
No helper or intermediate file belongs in OneDrive. Protect the shared password
and clear the clipboard after using the password-copy helper.

Use one controller and one shared Foundry session. Do not edit the blueprint
in the portal during registration or retirement. There is no background renewal
job. A historical `verified` flag is not a current validity check.
