## Summary
<!-- What changed and why. Keep it scoped to one feature/issue. -->

## Links
- Issue: HF-XXX
- Requirements / rules: FR-XX / BR-XX
- Test cases: TC-XX

## Changes
<!-- Schema, domain, application, API, UI, tests, docs. -->

## Verification (commands actually run and results)
- [ ] Backend build/test:
- [ ] Frontend lint/test/build:
- [ ] Integration tests on real SQL Server (if applicable):
- [ ] E2E / manual checks (if applicable):

## Definition of done (AGENTS.md §10)
- [ ] Actor derived from token; payload, state, permission and resource scope validated server-side.
- [ ] State changes append history/audit and outbox events in the same transaction where applicable.
- [ ] Mutable writes honor ETag/`If-Match`; concurrency paths use constraints/locks with tests.
- [ ] DTO projections only; no confidential fields leaked.
- [ ] Negative, permission and concurrency tests included where applicable.
- [ ] UI accessible and responsive to 360px (if UI changed).
- [ ] No secrets, real PII, salary or evaluation comments in code/logs/seed/evidence.
- [ ] TODO.md, traceability and docs updated only with evidence; deferrals logged.

## Risks / follow-ups
<!-- Known limitations, deferrals, or "none". Do not claim checks you did not run. -->
