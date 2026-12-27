# Implementation Plan: Passkey Sign-In

**Branch**: `claude/project-thread-65flkp` | **Date**: 2026-12-26 | **Spec**: [spec.md](spec.md)

## Summary

Keycloak does the work. The dev realm turns on passkeys, and the web app gains one button that sends the
Account to Keycloak's own page to add one. The API and the domain don't change: a token is the same
whether the Account signed in with a password or a passkey.

## Technical Context

- **Identity provider**: Keycloak 26.8, the default image of `Aspire.Hosting.Keycloak` 17.0.2. Passkeys
  are [supported from 26.4](https://www.keycloak.org/2025/09/passkeys-support-26-4) with the default
  browser flow.
- **Web app**: `react-oidc-context`, already in use.
- **Testing**: Vitest, and Playwright's virtual WebAuthn authenticator in the browser suite.
- **New dependencies**: None.

## Decisions

- **D1. Realm settings.** `webAuthnPolicyPasswordlessPasskeysEnabled` is off by default and is turned on.
  `webAuthnPolicyPasswordlessRpEntityName` is set to `MicroCommerce`, the name a device shows. A
  discoverable passkey and user verification (FR-002, FR-003) are already Keycloak's defaults for this
  policy.
- **D2. Adding a passkey.** The button starts a normal sign-in redirect with
  `kc_action=webauthn-register-passwordless`. Keycloak returns with `kc_action_status`, which the web app
  reads to say that the passkey was added.
- **D3. Never forced.** The required action is not a default action, so no Account has to add a passkey.
- **D4. Existing dev realms.** Keycloak imports the realm only when it doesn't have it, so a developer
  deletes the Keycloak container and volume once. The README says so.

## Constitution Check

| Principle | Check | Result |
|-----------|-------|--------|
| **I. Ubiquitous Language** | "Account" throughout. A passkey belongs to the identity provider, not the Marketplace domain, so `CONTEXT.md` doesn't change. | Pass |
| **II. Domain-Centred Design** | No domain change. | N/A |
| **III. Test-First, Fast and Isolated** | Browser tests cover adding, cancelling and signing in. Web unit tests cover the button and the message. | Pass |
| **IV. Secure by Default** | Sign-in stays with the identity provider. The services never see a passkey. | Pass |
| **V. Durable and Idempotent Processes** | Not affected. | N/A |
| **VI. Observable Behaviour** | No logging added. | N/A |
| **VII. Simplicity and Deliberate Dependencies** | Configuration and one button. No new dependency. | Pass |
| **Technology Constraints** | Keycloak is already the identity provider. No amendment. | Pass |

## Project Structure

```text
src/MicroCommerce.AppHost/Realms/micro-commerce-realm.json   # passkeys on
src/MicroCommerce.Web/src/App.tsx                            # "Add a passkey" and the message
tests/MicroCommerce.E2ETests/Journeys/PasskeyTests.cs        # NEW, Journey=SignIn
```

## Try it

1. Delete the Keycloak container and its volume, then run `aspire run`.
2. Sign in at <http://localhost:5173> as `buyer` and choose **Add a passkey**.
3. Sign out, choose **Sign in**, then **Sign in with Passkey**.

Automated: `dotnet test --project tests/MicroCommerce.E2ETests -- --filter-trait "Journey=SignIn"`.
