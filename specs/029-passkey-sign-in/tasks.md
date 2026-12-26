# Tasks: Passkey Sign-In

**Input**: [spec.md](spec.md), [plan.md](plan.md)

- [X] T001 [US1] [US2] Turn on passkeys in `src/MicroCommerce.AppHost/Realms/micro-commerce-realm.json` (D1).
- [X] T002 [US1] Add the **Add a passkey** button and the "Passkey added" message to
  `src/MicroCommerce.Web/src/App.tsx`, with tests in `App.test.tsx` (D2).
- [X] T003 [US1] [US2] Add `tests/MicroCommerce.E2ETests/Journeys/PasskeyTests.cs`: add a passkey and sign
  in with it, and cancel adding one.
- [X] T004 Update `README.md`: passkey sign-in, and deleting the Keycloak volume once (D4).
