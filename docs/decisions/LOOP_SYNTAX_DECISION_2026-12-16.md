# ERA Loop Syntax for Beginners and Bridging to Other Languages

**Status:** Accepted (Product Owner, 2026-12-16)
**Date:** 2026-12-16
**Approver:** Product Owner
**Extends:** [LANGUAGE_V0_2_DECISION_2026-12-13.md](LANGUAGE_V0_2_DECISION_2026-12-13.md)

## Context

ERA is meant to be a readable first language whose loops also teach the forms used in Java, C, JavaScript, Python and Kotlin. Before this decision ERA had two loop forms: `loop cond { }` and the C-style `loop int i = 0; i < n; i++ { }`. `to` existed only inside call arguments (`Stream.range(1 to 10)`), where it excluded the end value.

## Decisions

1. **Counting loops, two word orders, both accepted:**
   - `loop i from 1 to 10 { }` and `loop int i from 1 to 10 { }`
   - `loop from i = 1 to 10 { }` and `loop from int i = 1 to 10 { }`
2. **`to` includes the end value; `until` excludes it,** everywhere:
   - `loop i from 1 to 3` runs 1, 2, 3; `loop i from 0 until 3` runs 0, 1, 2.
   - In call arguments, `Stream.range(1 to 10)` now includes 10 and `Stream.range(0 until n)` excludes `n`. **This is a breaking change** from `v0.3.0`, where `to` excluded the end.
3. **Custom step:** an optional `step <expr>` on counting loops, for example `loop i from 0 to 10 step 2` or `loop i from 10 to 1 step -1`.
   - The end value and step are evaluated once, before the loop starts.
   - `step 0` is a compile error.
   - Counting down between two literal numbers without a negative step (for example `loop i from 10 to 1`) is a compile error that suggests `step -1`.
4. **For-each:** `loop each name in names { }`, with an optional type: `loop each String name in names { }`. Works on `List` values; the list expression is evaluated once.
5. **Condition loops:** `loop while cond { }` and `while cond { }`. The existing `loop cond { }` stays.
6. **C-style bridges:** `for int i = 0; i < n; i++ { }` and `for (int i = 0; i < n; i++) { }`. The existing `loop int i = 0; i < n; i++ { }` stays.
7. **Keywords:** `for` and `while` become reserved keywords. `from`, `to`, `until`, `step`, `each` and `in` are contextual: they only have meaning inside a loop header or a range argument, so existing names such as a `step` parameter keep working.

## Not adopted

- `loop int i = 0 until n` (mixing the C-style initializer with `until`) is not a loop form. The compiler reports an error that suggests `loop int i from 0 until n`.

## Consequences

- All new forms compile to the existing loop instruction sequence; no bytecode or VM change.
- Tests that relied on `to` excluding the end value were updated, and the change is listed in `CHANGELOG.md`.
- Docs and editor grammars must list the new keywords.
