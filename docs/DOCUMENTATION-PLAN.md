# Documentation plan and rules

Rule (owner instruction, Dec 2 2026): documentation stays complete and current. A story is not done until its docs are updated.

## Documents and owners
| Doc | Purpose | Updated when |
|---|---|---|
| README.md | What the product is, status, how to run, links | every sprint close |
| docs/STATUS.md | Backlog status per sprint and story (done, in progress, not started), tests and deploy state | every story close |
| docs/BACKLOG.md and docs/stories/ | Epics, features, stories, ACs, test cases | before code (story-first), and when scope changes |
| docs/BLUEPRINT.md | Architecture overview, layers, modules, tenancy | when architecture changes |
| docs/adr/ | One ADR per architecture decision (status proposed, accepted, superseded) | at every decision, never rewritten, superseded instead |
| docs/MARKET-AND-PLAN.md, GO-TO-MARKET.md | Market research, edge, plans and pricing notes | when the owner decides or research changes |
| docs/api/ (planned S4) | REST API reference (OpenAPI file generated from code), webhook event schemas, auth and rate limits, examples | with each endpoint or event |
| docs/integration/PEOPLEHUB.md (planned S4) | Pairing steps, event contracts, posting rules, troubleshooting | with E13 stories |
| docs/user/ar and docs/user/en (planned S2 onward) | End-user guides per module, bilingual, with screenshots | with each user-facing story |
| docs/admin/ (planned S1) | Platform admin guide: companies, plans, suspension, audit | with E1 stories |
| docs/ops/ (planned S1, S9) | Runbooks: deploy, staging, backup and restore, secrets rotation, alerts | with infra changes |
| docs/compliance/ (planned S5) | ETA e-invoicing notes, what is certified and what is not, labour-law values and their status | with E8 and payroll stories |
| docs/CHANGELOG.md | Release notes by version | every deploy |

## Definition of done additions
1. Story docs updated (ACs match what was built, test case IDs linked to test names).
2. STATUS.md row updated with state and date.
3. User or API doc added or changed if behavior visible to users or integrators changed.
4. ADR written if a decision was made.
5. README status block updated at sprint close.

## Checks
- CI link check on docs.
- OpenAPI file generated in CI and compared to committed docs/api to catch drift.
- Each sprint report lists docs changed.
