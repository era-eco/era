# ERA Forge

**AISDOP product plan for owner review.** The [owner's direction](../docs/decisions/ICA_AND_FORGE_DIRECTION_2026-12-29.md) sets the target order and independence of ICA. The design, commands, file formats and delivery stages below are proposals. No Forge implementation, deployment or release is authorized by this document.

## What a developer should be able to do

Describe an order service once. Generate the repetitive backend code. Add a custom cancellation rule in an ordinary source file. A month later, add discounts and invoices, inspect the changes and regenerate the service. The original rule should still run, existing orders should still be readable, and the developer should be able to account for every changed file and database operation.

ERA Forge is planned as an independent AISDOP product. **ERA is the first target.** Java and Python follow once the ERA workflow is proven. A developer choosing Java or Python should be able to use their normal build tools, runtime and deployment process. The order between those two targets and their frameworks remains open.

The [AISDOP Intent Contract API (ICA)](ICA.md) is a separate open specification. ERA gets the first reference implementation. Anyone should be able to implement ICA without Forge or ERA. Forge could generate an ICA adapter for explicitly selected actions. Ordinary services should be possible without ICA. Forge does not define the protocol, control conformance or require a central service.

The [ERA 1.0 release plan](../docs/decisions/RELEASE_1_0_PLAN_2026-12-27.md) and [private trial](../examples/trial/TRIAL_GUIDE.md) retain their existing scope. Forge adds no release gate, hosted backend requirement or mandatory compiler dependency.

## What exists today

| Evidence in this repository | What it provides | What remains to demonstrate |
| --- | --- | --- |
| [Active toolchain](../CURRENT_PLAN.md) and [archived backend experiment](../archive/Framework/backend/framework.era) | The experiment listened on a socket and discovered services by reflection. Its `_net_listen`, `_type_is_service` and `_type_new_default` calls belong to the [frozen stage 0 compiler](../compiler/stage0/TypeInferrer.cs) and [ERE runtime](../runtime/ere/X64NativeConverter.cs). | A supported way to accept requests and issue responses on the active `.erab` toolchain. Do not assume those intrinsics exist there. |
| [HTTP codec](../edk/modules/era.data/http_codec.era) and [ERA Router](../nebulae/web.router/facades/router.era) | Request parsing, response serialization, routing and in-process dispatch provide a starting point for contract tests. | Real socket transport, request limits, timeouts, shutdown, local HTTPS and a tested production hosting boundary. |
| [ERA JSON](../edk/modules/era.data/json.era), [TOML](../edk/modules/era.data/toml.era) and [managed JSON](../loader/NebulaManifest.cs) readers | Existing code can help evaluate input formats. | A versioned Forge schema, precise source diagnostics, repeatable generation and upgrade compatibility. |

The first useful demonstration could pass a synthetic request through an ERA handler and check its response without opening a port. A separate network test must pass before claiming that a generated backend runs as a service. Two options for review are a small transport host with a documented interface to ERA, or supported socket APIs in the active runtime. The former introduces another component to package. The latter changes the runtime and needs its own architecture approval. A generated route table could avoid the archived reflection dependency.

### Try the ERA Router starter

With `web.router` selected in the [Forge preview](../website/forge.html), extract the starter and run the commands in `scripts/run-local.txt` from its root using the current ERA source preview. The entry point imports `Router`, registers `GET /health` and prints the in-process response status `200`. Deselecting the package removes the import, route and load step for Router.

For a custom import, run `era load router as api` separately and change the import to `use api`. Calls still use `Router.app` and `Router.okJson`. No HTTP server or Python environment is required.

## Authoring the service

The proposed input describes the developer's intent. It should be readable in source control, validate locally and support a review before generation. The following is **illustrative JSON**, with field names and syntax still open.

```json
{
  "schemaVersion": 1,
  "service": "orders",
  "target": "era",
  "entities": [
    {
      "name": "Order",
      "fields": [
        { "name": "id", "type": "string", "primaryKey": true },
        { "name": "customer_id", "type": "string", "required": true },
        { "name": "created_at", "type": "timestamp", "required": true },
        { "name": "status", "type": "string", "required": true },
        { "name": "paid", "type": "boolean", "required": true },
        { "name": "shipped", "type": "boolean", "required": true },
        { "name": "revision", "type": "integer", "required": true }
      ],
      "operations": ["read", "list"],
      "actions": [
        { "name": "cancel", "permission": "order.cancel", "hook": "canCancel" }
      ]
    }
  ]
}
```

Only declared operations would be exposed. The sample omits an identity provider, database connection and environment configuration. Validation should flag missing required settings before a service starts. A declared permission must have an enforceable policy. User credentials and production secrets stay outside the specification.

| Input option | Advantage | Question to resolve |
| --- | --- | --- |
| JSON | Existing readers handle nested objects and arrays. A compact first example can exercise entities, policies and actions. | How should diagnostics point to individual fields, and how should large integer defaults retain precision across readers? |
| TOML | Comments and small settings files are easy to read. | The existing reader covers a limited subset. Can it represent lists of entities and relations without substantial parser work? |
| YAML | Familiar to many backend teams writing deployment files. | Which parser and supported features would keep interpretation reproducible across targets? |

Evaluate one format on the same order service before committing to multiple syntaxes. Keep the input format separate from the generator implementation language. An ERA output target does not force a particular generator implementation.

### From a schema to running code

1. **Read and validate.** Check schema version, identifiers, duplicate names, types, defaults, uniqueness, relation targets, permissions and route conflicts. Report the exact field, reason and suggested correction. Reject unsupported features before writing files.
2. **Build a common model.** Resolve entity references, stable field identities, validation rules, allowed queries, action policies and hook signatures. Distinguish an explicit rename from a dropped column followed by a new column.
3. **Plan changes.** Compare the model with the previously reviewed snapshot. List API changes, hook incompatibilities, generated file changes and proposed database operations separately. Surface a change in permissions even if no route changed.
4. **Render for one target.** The ERA generator would produce explicit route bindings, typed inputs and outputs, validation, storage interfaces, a consistent error response, OpenAPI and tests. A target must report any unsupported operation or policy.
5. **Check and release.** Compile in isolation, run contract and custom behavior tests, inspect migrations and build the service with its own toolchain. Deployment remains a separate human-controlled action.

### Proposed project ownership

```text
orders/
  forge.json                Developer-authored specification, illustrative filename
  src/
    hooks/                  Custom validation, permission and business rules
    services/               Domain logic, integrations and storage implementations
    routes/                 Explicitly registered custom endpoints
  tests/                    Developer-owned regression tests
  migrations/               Append-only, reviewed database history
  generated/
    models/                 Types, request validation and serialization
    routes/                 Routing, policy checks and calls into hooks
    storage/                Target-specific data access code
    contracts/              OpenAPI and optional ICA adapter descriptions
    tests/                  Generated contract tests
  .forge/
    manifest.json           Prior file hashes, target and generator/template versions
    schema.snapshot.json    Prior normalized schema for comparison
  Dockerfile                Optional starter, developer-owned after creation
  compose.yaml              Optional local development setup
```

The developer owns the specification, `src/`, custom tests and infrastructure. Initial scaffolding could offer missing files after showing a preview. Subsequent runs leave those paths untouched. The generator would own only recorded outputs and its bookkeeping. Migration proposals have a separate review and acceptance process.

## Daily workflow and regeneration

These command names illustrate the intended interactions. There is no installed Forge command in this plan.

| Proposed action | Expected behavior |
| --- | --- |
| `forge init` | Offer a starter specification and empty extension points. Report conflicts in an existing project. |
| `forge validate` | Check the input and target capabilities without changing the project. |
| `forge diff` | Preview exact additions, edits, removals, API changes and migration SQL. Leave the working tree and database unchanged. |
| `forge generate` | Stage and verify the reviewed changes. Refuse stale previews, unexpected modifications and operations requiring separate approval. |
| `forge check` | Reproduce expected output in isolation for CI. Report drift, missing hooks, modified migrations and unsupported settings. Leave the project unchanged. |

### Protecting existing work

- Pin the generator, templates, target and schema versions. Sort emitted definitions consistently and exclude timestamps, machine paths and secrets. A second run with unchanged inputs should produce an empty diff.
- Compare actual files with the previous manifest. Stop on edits to generated files, unknown files in destination paths, a missing manifest in a populated project, path escapes, symlinks crossing the project boundary or concurrent writers. Report each affected path and preserve the original.
- Render into a fresh staging directory. Check signatures, build and run isolated tests before replacement. Recheck the input and output hashes immediately before applying the approved preview. Require explicit approval for removals. Never erase an entire directory merely because it is called `generated/`.
- Keep the previous generation and its matching metadata recoverable until the new version is consistent. An interrupted update should recover the old pair or finish the reviewed update. A failure must leave a clear recovery report.
- Keep database execution outside generation. Save a proposed migration separately for review. Once accepted, append a new numbered migration with a checksum under `migrations/`. Never rewrite accepted history. Regenerating the same change must not propose duplicate migrations.
- Require a reviewed mapping for renames and a backfill strategy for new required fields. Flag destructive changes and table rewrites. Test a backup and restoration or forward repair plan against a populated disposable database before release.

### Business logic and hooks

For the order example, a developer writes `canCancel` in `src/hooks/`. A generated handler authenticates the caller, checks permission and resource ownership, validates the request and passes the current order plus caller context to the hook. The hook can reject a shipped order. It cannot grant a permission that the caller lacks. A missing or incompatible required hook should fail the build.

The proposed storage layer checks the order revision when committing the change. A competing update should leave the order untouched and return a conflict. Hook interfaces are part of the compatibility check when fields change.

### Optional ICA adapter

A developer could bind the cancellation rule to the [ICA draft](ICA.md) example `cancel_latest_order` version `1.0`. The service author supplies the selection rule, authorization policy and permitted effects. Forge would generate bindings for declared intents only. A CRUD route would never automatically become an intent.

1. Select the customer's latest order by creation time and then ID, both descending. Reject a paid or shipped order without selecting an earlier one.
2. Present preview `pv_01` for `ord_1042`, revision `7`. Require explicit human approval for the single transition from `placed` to `cancelled`.
3. Recheck the caller, selection, revision and eligibility at commit. If the latest order changed, reject the stale preview and request a new one. Never redirect approval to another order.
4. Record receipt `rc_01` for the committed change. Verify that a retry or lookup returns the same outcome without repeating the effect. This example permits no refund, fee or message.

An independently written service and a generated adapter should pass the same ICA conformance examples.

## Delivery and verification

Each stage below is a proposed review point. A passing example provides evidence for the next decision. It does not authorize a release.

| Stage | Work to demonstrate | Evidence for review |
| --- | --- | --- |
| 1. ERA in-process example | Generate the order types, route table and hook interface. Dispatch against test storage. | Active ERA toolchain builds the example. Valid requests succeed, malformed requests fail, and a shipped order cannot be cancelled. A repeat run changes zero bytes. |
| 2. ERA service | Choose an approved transport and database. Exercise authenticated requests, persistence, bounded pagination, allowlisted filters and sorting, and field validation. | Start locally, issue real requests, restart, read persisted orders and verify authorization failures. Test malformed input, request limits, timeouts and clean shutdown. |
| 3. ERA upgrade | Add `discount_cents` and an `Invoice` relation to a populated service. Keep the original cancellation hook. | Compare before and after hashes, run the original hook tests, verify existing rows and check that only one new migration was accepted. |
| 4. ERA release candidate | Review identity integration, secrets, CORS, error responses, logs, health and readiness checks, OpenAPI, contract tests, local HTTPS and optional container packaging. | A second developer builds the service in a clean environment, upgrades it and recovers from a failed rollout using the documented procedure. |
| 5. Java and Python | Choose a supported framework per language, then implement each generator against the same model. Spring Boot, FastAPI, Flask and Django are candidates. | Reuse the order scenarios with each target's own build and test tools. Compare public API behavior, policy enforcement, migration outcomes and preserved custom code. |

### Failure cases to keep in the test suite

| Scenario | Pass condition |
| --- | --- |
| A developer edits a generated handler or creates an untracked file in its path | The preview identifies the conflict. No file is overwritten. |
| A template upgrade changes a required hook signature | The developer sees the incompatible signature before replacing output. The previous build remains usable. |
| Generation loses power between writing output and writing the manifest | Recovery yields one consistent generation and matching hashes. |
| Two developers propose migrations from the same baseline | The second change reports the stale baseline and needs a fresh preview. Earlier migration checksums stay intact. |
| A user requests another user's order or supplies an unsupported sort field | The service refuses the request without disclosing private data or internal errors. |
| A stale cancellation request arrives after shipment | The revision check prevents the change. No duplicate side effect occurs on retry. |
| ICA support is disabled | The ordinary service builds and runs without an ICA dependency. |

## Decisions still needed

Before implementation, the product owner should review the first ERA demonstration, schema format, generator implementation and distribution, transport boundary, persistence and identity providers, and approval process for changes. The Java and Python framework choices, compatibility policy and release schedule can follow evidence from the ERA example. Any accepted change to ERA architecture, security, hosting or release scope belongs in the [decision register](../docs/decisions/DECISIONS.md).
