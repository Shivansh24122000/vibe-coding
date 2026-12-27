---
name: Feature / backlog issue
about: Implement or track an HF backlog issue from docs/SprintBacklog.md
title: "[HF-XXX] "
labels: []
assignees: []
---

**Issue:** HF-XXX
**Requirement:** FR-XX / BR-XX (and SR/NFR if applicable)
**Sprint / milestone:** Week N / vX.Y.Z
**Estimate:** Nh (from docs/SprintBacklog.md)

## User story
As [role], I want [action], so that [benefit].

## Acceptance criteria
- Given [state], when [action], then [result].
- Negative case:
- Permission / resource-scope case:
- Concurrency / transaction case (if applicable):

## Tasks
- [ ] Schema / migration (DatabaseDesign §)
- [ ] Domain rules and invariants (BusinessRules §)
- [ ] Application handler and transaction boundaries
- [ ] API contract (APIReference §) with Problem Details and ETag where applicable
- [ ] Angular UI / route / permission-aware navigation
- [ ] Unit tests
- [ ] Integration tests on real SQL Server
- [ ] E2E test (if user-visible)
- [ ] Docs / traceability updated with evidence

## Definition of done
- [ ] Review performed
- [ ] Build, lint and tests pass (evidence linked)
- [ ] No secrets, real PII, salary or evaluation comments in code/logs/seed
- [ ] Migration applies cleanly to a fresh database
- [ ] TODO.md updated and deferrals logged if any
- [ ] PR linked to this issue

Reference conventions: AGENTS.md §10 and the issue's "Done when" criteria in TODO.md.
