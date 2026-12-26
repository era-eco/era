# A solo work session for ERA

Optional routine. Keep the roadmap in [CURRENT_PLAN.md](../CURRENT_PLAN.md) and decisions in the [decision register](../docs/decisions/DECISIONS.md).

## Choose one outcome

Pick a result you can demonstrate in one sitting. For example, a malformed system call should produce an ERA load diagnostic. Write down the test that proves it. Park unrelated ideas until this change is reviewed.

## Get feedback while editing

From the repository root on Windows, use the smallest relevant check. The M1 runner matches any part of a class or method name, ignoring case. Check the reported test names and counts.

| Goal | Command |
| --- | --- |
| Find the available core test groups | `.\check.cmd list` |
| Reproduce the example above | `.\check.cmd Validator_SyscallWithTooFewArguments` |
| Check the surrounding cases | `.\check.cmd AdversarialM2Tests` |
| Run all core tests | `.\check.cmd m1` |
| Run the Windows editor and language server tests | `.\check.cmd ude` |

Filtered runs compile in memory, so you can rerun them without waiting for Windows to release `build/m1/m1_tests.exe`. The full `m1` and `ude` commands use the usual scripts. Run suites one at a time.

Before merging, follow the [build and review checklist](../CONTRIBUTING.md#5-pull-request-checklist). C runtime changes need their own Linux checks.

## Hand off one task

Copy this brief into a coding session and fill in the first two lines.

```text
Outcome I want: ...
Evidence that it works: ...
Read AGENTS.md and check the existing diff. Preserve my edits.
Reproduce the issue, make the smallest change within approved scope,
and run the focused tests. Flag any new decision for me.
Summarize the diff, checks passed or failed, checks skipped and next step.
```

## Leave a restart point

At the end of a session, leave one line in the [daily log](DAILY_LOG/) with the result, the evidence and the first action for next time. Once a week, pick a verified lesson worth sharing from the [engineering journal](ENGINEERING_JOURNAL/).
