# ADR 0010: Separate the PKI mock from the real agent workspace

- Status: accepted
- Date: 2026-12-03
- Context: Visitors need to understand how a certificate reaches an agent and
  how the same private key supports two authentication paths. A single mixed
  screen hides the difference between certificate issuance, directory
  registration and resource authorization.
- Decision: Use an original **Agent Cert Boss** PKI console and a visually
  separate agent workspace. Show key/CSR generation, CA issuance, encrypted
  runtime custody and public-key blueprint registration before the two flows.
  Link build-extracted code and the API/SDK inventory from the journey.
- Consequences: The local demonstration CA is real cryptography but mocked
  enterprise PKI. EJBCA is not installed or integrated. The user's explicit
  request permits a narrow public product reference to EJBCA Enterprise,
  overriding the inherited no-partner-names rule only for this reference.
  Use no proprietary UI, logos, private discussions or endorsement claims.
  Foundry, Entra Agent ID, blueprint credentials and actual call results remain
  clearly distinguished from illustrative explanations.
