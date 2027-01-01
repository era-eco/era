# AISDOP Intent Contract API (ICA)

**Open specification draft for review** · **Proposed profile `ica/0.1`**

ICA describes how a caller can ask a service to perform a named action, inspect its consequences, obtain any required approval and recover the outcome. A person using an app, a command-line tool and an automated agent can all use the same contract. The service owns the meaning of the action and enforces its rules.

The [accepted direction](../docs/decisions/ICA_AND_FORGE_DIRECTION_2026-12-29.md) gives AISDOP stewardship of the open specification. **ERA will be the first reference implementation.** A service in any other language can conform independently. [ERA Forge](FORGE.md) could optionally generate bindings for selected actions. The contract requires no generator, ERA runtime, package registry, model provider or AISDOP-hosted service.

The protocol and example policies below await owner review. The [archived backend prototype](../archive/Framework/backend/framework.era) predates this proposal. This draft changes no ERA release requirements. **MUST**, **SHOULD** and **MAY** describe requirements within the proposed profile only. Product decisions remain subject to owner review in [the decision register](../docs/decisions/DECISIONS.md).

## 1. A question the contract must answer

Suppose a customer asks an assistant to cancel their latest order. At preview time the latest order is `ord_1042`. Before the customer confirms, another order arrives. A second lookup for “latest” could now cancel the wrong purchase.

ICA proposes a simple rule. **Commit can apply only the exact change the customer reviewed.** In the example policy, a changed selection invalidates the preview. The service returns a conflict and the caller presents a fresh preview for a new decision. It never silently switches orders.

The caller may use natural language to choose an intent. The protocol accepts a registered intent name and validated, structured inputs. Prompt interpretation, model choice, user interface design and implementation of business rules remain outside the protocol.

## 2. Roles and boundaries

| Role | Responsibility |
| --- | --- |
| Caller | Selects a supported contract, supplies inputs, presents effects, preserves retry information and retrieves the outcome. |
| Service | Authenticates the caller, checks authority, resolves targets, evaluates policy, performs the change and records the outcome. |
| Subject | Person or organization on whose behalf the action is requested. |
| Approver | Person or authority allowed by policy to approve these exact effects. The subject may also be the approver. |

The service MUST derive the authenticated actor, tenant, subject and delegation scope from its trusted security context. A body field, a preview identifier, a receipt identifier or an assistant's statement that somebody agreed grants no authority. A service acting for several tenants MUST isolate previews, approvals, retry records and receipts across them.

The proposed core defines five logical operations. Transports may expose them through HTTP, RPC or an in-process interface if they preserve the semantics below.

| Operation | Purpose | Business effects |
| --- | --- | --- |
| `describe` | Discover supported intent versions, inputs, effects and approval requirements visible to the caller. | None |
| `preview` | Validate a request and bind a proposed effect to the current state. | None |
| `approve` | Capture the approver's decision through a trusted interaction when policy requires it. | Records a decision only |
| `commit` | Check the binding, reserve a retry key and start the approved operation. | At most one execution for that preview |
| `lookup` | Recover a pending or final outcome by key or receipt ID. | None |

Preview MAY store an expiring record and an audit event. It MUST NOT reserve inventory, send a message, make a charge, cancel an order or trigger another business effect. A separate intent is required if a reservation itself is the requested action.

## 3. Proposed JSON profile

Messages use UTF-8 JSON objects. Names and identifiers are case-sensitive. Reject duplicate object keys and ambiguous or undeclared inputs. Missing values and explicit `null` are distinct. Timestamps in this profile use UTC with a trailing `Z`. Opaque IDs are strings. A service MUST define units, precision, allowed values and bounds for business fields in the published contract.

Every message includes a `protocol` identifier. A request names an `operation`. Preview also names an `intent` and its exact `intent_version`. After preview, references identify immutable server records. A caller cannot replace the target, actor, input, approval policy or effects in a commit request.

The following is an illustrative `describe` result for one intent. These order rules are examples. Other services choose their own intent names, schemas, authorization requirements and effect vocabulary.

```json
{
  "protocol": "ica/0.1",
  "intent": "cancel_latest_order",
  "intent_version": "1.0",
  "input_schema": {
    "type": "object",
    "properties": {},
    "additionalProperties": false
  },
  "selection": "Latest order belonging to the subject by creation time, then order ID, both descending",
  "preconditions": ["latest_order_unchanged", "order_is_unpaid_and_unshipped"],
  "effect_types": ["order.cancel"],
  "approval": "explicit_human",
  "recovery_window_seconds": 86400
}
```

For this example, the order ID comparison uses descending ASCII order. The service selects the latest order first and checks eligibility second. If that order is ineligible it returns `precondition_failed`. It cannot silently select an earlier eligible order. Contract version `1.0` allows exactly one effect, cancelling an unpaid and unshipped order. Refunds, messages and fees are outside this example.

The descriptor uses a small illustrative schema. A portable implementation must publish the validation rules and effect shapes needed by an independent client. The schema dialect, discovery mechanism, authentication transport and standardized effect vocabulary remain proposals for review.

## 4. Worked exchange

All identifiers, dates and values below are fictional. The deployment supplies authentication separately. In this exchange the caller is delegated to act for a customer, and the customer approves the cancellation.

### 4.1 Preview

The caller asks the service to evaluate the intent.

```json
{
  "protocol": "ica/0.1",
  "operation": "preview",
  "intent": "cancel_latest_order",
  "intent_version": "1.0",
  "input": {}
}
```

The service authorizes access, resolves the target and returns a reviewable proposal.

```json
{
  "protocol": "ica/0.1",
  "status": "awaiting_approval",
  "intent": "cancel_latest_order",
  "intent_version": "1.0",
  "preview_id": "pv_01",
  "expires_at": "2027-02-01T12:05:00Z",
  "target": {
    "type": "order",
    "id": "ord_1042",
    "revision": 7
  },
  "effects": [
    {
      "type": "order.cancel",
      "from": "placed",
      "to": "cancelled"
    }
  ],
  "approval": "explicit_human",
  "summary": "Cancel unpaid order ord_1042. No refund or fee applies."
}
```

The service MUST bind the preview ID to the protocol and contract versions, normalized inputs, actor and delegated subject, tenant, resolved target and revision, selection preconditions, exact effects, policy revision, approval requirement and expiry. The server can keep this record privately. The client need not reconstruct or sign it.

The caller MUST present the target and all material consequences before requesting approval. A summary may supplement structured effects. If a client cannot interpret an effect, it MUST decline to authorize the change. A display string is never an executable instruction.

### 4.2 Approval

The service displays or validates the same bound proposal in a trusted approval flow. After an authorized human approves, the service makes the following result available to the caller.

```json
{
  "protocol": "ica/0.1",
  "status": "approved",
  "preview_id": "pv_01",
  "approval_id": "ap_01",
  "expires_at": "2027-02-01T12:05:00Z"
}
```

The service MUST record who approved, what was shown, when the decision occurred and the binding it covers. An approval expires no later than the preview. It cannot be transferred to another actor, preview, target or set of effects. A denial, withdrawal or expiry before execution blocks a new commit. A fresh preview requires a fresh decision.

The concrete approval channel is a deployment choice. An agent sending `approved: true` is insufficient for this policy. A different contract may explicitly allow an authorized automated flow. The caller cannot downgrade a human approval requirement.

### 4.3 Commit

Before sending, the caller durably retains its chosen key with the preview and approval references. It reuses this exact request when recovering from a timeout.

```json
{
  "protocol": "ica/0.1",
  "operation": "commit",
  "preview_id": "pv_01",
  "approval_id": "ap_01",
  "idempotency_key": "req_87ad3c19"
}
```

The service authenticates the request and checks for an existing operation in the caller's scope. For new work it MUST recheck the actor's current authority, delegation, approval, expiry, policy and business preconditions. In this example the selected latest order must still be `ord_1042` at revision `7`, unpaid and unshipped. These conditions MUST hold when the change is applied, including under concurrent requests.

The service MUST reserve the key and claim the preview only once. The check and change must be coordinated so two concurrent commits cannot both execute. For a single database, a conditional write and durable outcome in one transaction is one possible design. An implementation involving another service needs a way to reconcile the external operation before it can safely retry.

### 4.4 Receipt

A successful commit returns the recorded outcome. The revision advances from `7` to `8`.

```json
{
  "protocol": "ica/0.1",
  "status": "succeeded",
  "receipt_id": "rc_01",
  "preview_id": "pv_01",
  "approval_id": "ap_01",
  "idempotency_key": "req_87ad3c19",
  "intent": "cancel_latest_order",
  "intent_version": "1.0",
  "target": {
    "type": "order",
    "id": "ord_1042",
    "revision": 8
  },
  "effects": [
    {
      "type": "order.cancel",
      "from": "placed",
      "to": "cancelled"
    }
  ],
  "completed_at": "2027-02-01T12:01:00Z",
  "recoverable_until": "2027-02-02T12:01:00Z"
}
```

A final receipt identifies the original request, records the actual effects and remains stable on replay. A receipt describes the outcome at execution time. A later edit to the order does not rewrite its history. Receipts MUST exclude credentials and disclose only information the reader is authorized to see.

## 5. Idempotency and recovery

Scope an idempotency key to the service, tenant, actor and delegated subject. Bind it to the complete logical commit request, including the protocol, preview and approval references. JSON whitespace and object member order do not change request identity.

| Situation | Required behavior in this draft |
| --- | --- |
| Same key and same request | Return the existing status or final receipt after checking current access to that result. Never repeat the effect. |
| Same key with a changed request | Return `idempotency_conflict`. Leave the original operation unchanged. |
| Different key for an already claimed preview | Return `preview_consumed`. An authorized caller can recover the original outcome. |
| Commit response lost | Use `lookup` with the original key. If needed, resend only the identical commit with that key. |
| Authorization revoked after success | Deny access to the receipt if the reader no longer has permission. Never rerun the operation. |
| Expired preview after success | Permit authorized recovery during the advertised recovery window. Expiry blocks new work only. |

The caller can recover a lost response without knowing the receipt ID.

```json
{
  "protocol": "ica/0.1",
  "operation": "lookup",
  "idempotency_key": "req_87ad3c19"
}
```

An authorized lookup returns the same receipt shown above. A caller that already has `receipt_id` may supply that field instead of the key. Exactly one lookup field is required.

If execution has started but the outcome is uncertain, the service returns `pending` with a stable operation reference and keeps the preview claimed. It MUST reconcile against durable evidence before reporting success, declaring failure or retrying an external effect. The caller MUST NOT create another cancellation to resolve uncertainty. This draft makes no general promise of exactly-once delivery across external systems.

A known terminal failure receives a stable `failed` receipt with an error code and the effects that actually occurred. A service MUST disclose any partial effects and a recovery path. Compensation that creates another business effect requires its own declared authority. A compensated action remains visible in the history.

The proposed example retains final outcomes for at least 86,400 seconds after completion. Pending operations must remain recoverable until resolved. After retention ends, an unknown or unavailable outcome is **not proof of failure**. The client must reconcile with the service before starting a new action. Expired or consumed previews cannot become valid again when an old retry record is removed.

## 6. Rejections and retries

Assume a new order arrived before the commit in section 4.3. This alternative response replaces the success receipt in that scenario. No order was changed.

```json
{
  "protocol": "ica/0.1",
  "status": "rejected",
  "preview_id": "pv_01",
  "error": {
    "code": "stale_preview",
    "message": "Your latest order changed. Review the new selection before cancelling.",
    "next_action": "preview_again"
  }
}
```

`rejected` means execution did not start. Use a stable machine code for control flow. Display text may be localized. A service MUST avoid disclosing another user's resources through errors.

| Example code | Caller behavior |
| --- | --- |
| `invalid_input`, `unsupported_version` | Correct the input or negotiate a supported version before preview. |
| `unauthorized`, `forbidden` | Resolve access through the service's authentication or permission flow. |
| `approval_required`, `approval_denied` | Obtain a valid decision if allowed. Respect a denial and stop. |
| `expired_preview`, `stale_preview`, `precondition_failed` | Stop the commit. Reevaluate eligibility and request a fresh review if appropriate. |
| `idempotency_conflict`, `preview_consumed` | Retrieve the original operation and reconcile before any new action. |
| `outcome_unavailable` | Escalate for reconciliation when lookup cannot establish what happened. |

Transport failures are distinct from service rejections. A timeout alone never establishes whether a change was applied.

## 7. Compatibility and independent conformance

Protocol versions and intent versions evolve separately. Clients and services MUST agree on both before preview and retain that pair through commit and recovery. This draft uses exact version matching. There is no implicit upgrade to “latest.”

An optional descriptive field can be added if ignoring it preserves the meaning of every existing request and effect. A change to target selection, required input, monetary units, effect semantics or approval requirements needs a new intent version. A change to replay, binding or failure semantics needs a new protocol version. Unknown required features, effects and outcome states must stop automatic execution. An old preview cannot be reinterpreted under a new version.

An independent implementation should be testable with a fixture service, two identities, a controllable clock and an observable order store. No ERA-specific classes, generated files or private AISDOP service should be necessary. The following are proposed acceptance checks for this profile.

| Check | Observable result |
| --- | --- |
| Discovery and validation | A client discovers the intent and version. An extra input field or unsupported version fails before any business change. |
| Read-only preview | Repeated previews leave the order, inventory and notifications unchanged. |
| Binding and consent | A missing approval, a decision for another preview or a different actor cannot cancel the order. |
| Stale state | Insert a newer order or change revision `7` before commit. Neither order is cancelled. |
| Revocation and expiry | Revoke delegation or advance the clock to expiry. A new commit is rejected. |
| Successful exchange | The section 4 flow changes exactly one order to revision `8` and produces one stable receipt. |
| Concurrent retries | Race identical requests and then reuse the same preview with a new key. Only one order transition occurs. |
| Conflicting key | Reuse the key with another approved preview. The service rejects it without changing either recorded result. |
| Lost response and restart | Interrupt delivery after execution and restart the service. Authorized lookup returns the original receipt, including after preview expiry within retention. |
| Uncertain external effect | Simulate an unavailable downstream outcome. The service reports pending until reconciled and does not blindly repeat the effect. |
| Independent interoperability | A separately written caller and service complete the exchange using only the published contract. Compare semantic values and observable effects, allowing different opaque IDs and timestamps. |

Conformance evidence should name the protocol and intent versions, test fixtures, participating implementations, observed results and any unsupported capabilities. Passing a generated client against its own generator's server is insufficient evidence of independent interoperability. These are proposed checks. No implementation or test result is claimed here.

## 8. Decisions still open

- **Protocol scope.** Decide whether the first interoperable release standardizes only the logical operations or also a specific transport, discovery format and schema dialect.
- **Policy.** Decide which intents require human review, who may approve delegated actions and which changes invalidate outstanding decisions. The order example uses a conservative policy.
- **Recovery and privacy.** Define retention, minimum audit fields, redaction and escalation ownership for each deployment. The sample's one-day window is illustrative.
- **Governance.** Choose the publication and licensing terms, version review process and procedure for accepting independent conformance evidence before declaring a stable open specification.

## 9. Stateless controller pattern (in-process ERA reference)

To keep services simple and familiar to developers coming from Java's stateless `@RestController` pattern, handlers hold **zero request-scoped mutable state** — every operation receives explicit store references and returns a deterministic JSON response:

- Runnable example: [examples/ica_stateless_demo.era](../examples/ica_stateless_demo.era) (`OrderIcaController` over `web.router`)
- Covers: `describe`, read-only `preview`, explicit `approve`, stale-preview rejection (`409 stale_preview` when a newer order arrives), fresh `commit`, idempotent retry returning the exact original receipt, and `lookup` recovery.
- **Boundary:** Executes in process via `web.router` with in-memory collections. A live HTTP listener, authenticated actor/tenant context, persistent database storage, and crash-safe recovery remain separate approvals.
