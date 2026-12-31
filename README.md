<div align="center">

# MicroCommerce

**A small online shop that takes distributed systems seriously.**

Seven services in five languages, and none shares its data. Kill Payment, Inventory or Checkout in the middle of a
purchase, and the Order still ends up paid or cancelled, never in between.

[![CI](https://github.com/baotoq/micro-commerce/actions/workflows/ci.yml/badge.svg?branch=master)](https://github.com/baotoq/micro-commerce/actions/workflows/ci.yml)
[![Quality gate](https://sonarcloud.io/api/project_badges/measure?project=baotoq_micro-commerce&metric=alert_status)](https://sonarcloud.io/summary/new_code?id=baotoq_micro-commerce)

[Quick start](#quick-start) · [How it works](#how-it-works) · [What to look at](#what-to-look-at) · [Docs](#docs)

<img alt="A recording of the shop: someone orders a wall clock and pays, Checkout is killed before the money arrives, and once it is back the Order becomes Paid and one clock has left the stock" src="docs/screenshots/readme/demo.gif" width="860">

<sub>One take, at real speed: a real purchase, a real <code>kill -9</code>.</sub>

</div>

## Why

Most microservices samples stop where it gets interesting: the payment that arrives after the Order expired, the last
unit that two people buy at once, the service that dies between "money taken" and "stock updated".

This one starts there. The shop is kept simple on purpose, so that you can read all of it, and the hard parts are real:
they are handled in the code and proven by tests that run on every pull request.

## How it works

```mermaid
flowchart LR
    web["Web app<br/>React"] --> gateway["API gateway<br/>Envoy"] --> services

    subgraph services["Seven services, none shares its data"]
        direction LR
        cart["Cart<br/>C#"]
        checkout["Checkout<br/>Go"]
        catalog["Catalog<br/>Python"]
        inventory["Inventory<br/>C#"]
        payment["Payment<br/>TypeScript"]
        notifications["Notifications<br/>Go"]
        media["Media<br/>Rust"]

        cart --> catalog & inventory
        checkout --> cart & catalog & inventory & payment
        payment -.-> checkout
        checkout -.-> notifications
    end
```

A solid line between services is a gRPC call, for an answer that is needed now. A dotted line is an event, for everything else.

| Service | Does | Written in |
|---------|------|------------|
| [Catalog](specs/038-catalog/spec.md) | Products, search, recommendations | Python, FastAPI |
| [Cart](specs/040-cart/spec.md) | What someone wants to buy | C#, FastEndpoints |
| [Inventory](specs/041-inventory/spec.md) | Stock, and the units held for Orders | C#, FastEndpoints |
| [Checkout](specs/042-checkout/spec.md) | Orders, and the saga that sees each one through | Go, Kratos |
| [Payment](specs/043-payment/spec.md) | Payments and Refunds, with a simulated provider | TypeScript, Fastify |
| [Notifications](specs/044-notifications/spec.md) | The bell and the emails | Go, Kratos |
| [Media](specs/039-media/spec.md) | Product images | Rust, axum |

Underneath: **PostgreSQL** for data, **Temporal** for the saga, **Dapr** on **Redis** for events, **Keycloak** for sign-in with
passkeys, **OpenTelemetry** for traces, and **Aspire** to start it all with one command.

## What to look at

- **A purchase that survives a crash.** The saga holds the stock, waits for the money, and undoes everything if none comes.
  [The tests](src/aspire/MicroCommerce.IntegrationTests/CrashTests.cs) kill Payment, Inventory and Checkout in the middle of it.
- **No overselling.** [A test](src/inventory/MicroCommerce.Inventory.Tests/ReservationTests.cs) lets 200 Orders race for 10 units.
- **Money that comes late, twice or not at all.** The simulated provider can do all three; what isn't owed goes back as a Refund.
- **Search by meaning, on your machine.** Type "winter clothes" and find a wool overcoat, in English or Vietnamese. A small model and pgvector do it,
  [without an AI API or a key](specs/038-catalog/spec.md#how-search-by-meaning-works).
- **Turn a feature off while the shop runs.** Save [one file](src/flags/flags.json), and search by meaning is on for everyone, for 10% of the
  browsers or for nobody. [Try it](docs/running.md#turn-a-feature-flag), with OpenFeature and flagd.
- **One click, one trace.** Follow a click from the browser through the gateway, the services and their databases.
- **Specs first.** [Each service has a spec](specs/README.md) that says what it owns and what it must not know.

![The trace of one placed Order in the Aspire dashboard, through the browser, the gateway and the services](docs/screenshots/readme/trace.png)

## Quick start

You need Docker with 10 GB of memory, and VS Code with the
[Dev Containers](https://marketplace.visualstudio.com/items?itemName=ms-vscode-remote.remote-containers) extension.
The container brings every other tool.

1. Clone the repository, open it in VS Code, and run **Dev Containers: Reopen in Container**.
2. Start everything:

   ```bash
   aspire run
   ```

3. Open the shop at <http://localhost:5173>. The dashboard's address is in the terminal.

The first start takes a few minutes. The shop starts empty: sign in as `admin`, with the password that the dashboard shows
under **Parameters**, and publish a first Product. [Run the shop](docs/running.md) has the rest, including how to run it
without the container.

## Docs

| | |
|---|---|
| [Run the shop](docs/running.md) | Every way to start it: dev container, your own tools, a phone |
| [Development](docs/development.md) | Where things are, tests, static analysis, generated code |
| [Kubernetes](docs/kubernetes.md) | A local cluster with Argo CD; so far for part of the shop |
| [Specs](specs/README.md) | What each service does and why |
| [Vocabulary](CONTEXT.md) | What the words mean, such as Order and Reservation |

## License

[MIT](LICENSE): use it, change it and learn from it as you like.

---

<div align="center">

If this helps you understand microservices, a ⭐ helps others find it.

</div>
