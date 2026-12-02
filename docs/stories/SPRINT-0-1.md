# Stories: Sprint 0 (Foundation) and Sprint 1 (Tenancy and security)
Epic E1 Platform kernel. Written before code, per the owner's rule.

## Sprint 0
### LH-001 Repo and scaffold
As a developer I want a layered solution with CI so every change is built and tested.
AC1 Solution builds clean. AC2 Four layers, dependency rule enforced by an architecture test. AC3 CI runs build and tests on push.
Tests: T1 clean build passes. T2 architecture test fails if Domain references Infrastructure. T3 CI turns red on a deliberately failing test (then reverted).
### LH-002 Bilingual layout shell
As a user I want Arabic RTL and English UI with a language switch.
AC1 Switch persists per user. AC2 RTL mirrors layout. AC3 All shell strings come from resources.
Tests: T1 switch to AR sets dir=rtl. T2 missing-resource test finds no hard-coded shell strings.
### LH-003 Databases and migrations
AC1 Migrations apply from empty. AC2 Every tenant-owned entity has TenantId. AC3 Dev and staging databases are separate.
Tests: T1 migrate from zero. T2 reflection test: tenant entities without TenantId = none.
### LH-004 Docs and templates
AC1 README, BLUEPRINT, two ADRs, story and test-case templates exist. AC2 Each sprint report links the story IDs closed.
Tests: T1 link check on docs.

## Sprint 1
### LH-010 Tenant isolation (RLS)
AC1 App role is non-owner. AC2 RLS policy on all tenant tables. AC3 No tenant context returns zero rows.
Tests: T1 tenant A cannot read B. T2 no context returns none. T3 insert with another TenantId is rejected.
### LH-011 Authentication
AC1 Configurable lockout. AC2 TOTP optional, mandatory per role by setting. AC3 Login rate limit.
Tests: T1 lockout and unlock. T2 wrong TOTP rejected. T3 rate limit returns 429.
### LH-012 Roles and page permissions
AC1 Roles map to pages and actions. AC2 Unauthorized access returns 403 and is audited.
Tests: T1 role without permission gets 403. T2 audit row written.
### LH-013 Platform admin
AC1 Create company seeds roles, approval defaults and chart template. AC2 Suspend blocks login with a reason. AC3 No hard delete.
Tests: T1 seeds present. T2 suspended login blocked. T3 audit entry written.
### LH-014 Plans and quotas by company size band
AC1 Plans define employee-count bands. AC2 Exceeding the band blocks new employees with a clear message.
Tests: T1 at-limit add is blocked. T2 plan change lifts the block.
### LH-015 Audit log
AC1 Create, update, delete and permission events recorded with user, tenant, time. AC2 Log is append-only for tenant users.
Tests: T1 update writes before/after. T2 tenant user cannot delete audit rows.

# Epic E13 Integration with PeopleHub (planned for Sprint 4-5, story-first)
- LH-130 Pairing: link a LedgerHub tenant to a PeopleHub company with a one-time code. AC: wrong or reused code rejected; link audited. Tests: T1 valid pairing; T2 reused code; T3 unlinked tenant call rejected.
- LH-131 Signed webhook receiver with idempotency. AC: bad signature 401; duplicate event id ignored; failures retried then dead-lettered. Tests: T1 bad HMAC; T2 duplicate; T3 poison event reaches DLQ.
- LH-132 Employee and cost-centre sync. AC: PeopleHub employee changes appear as read-only workforce records; cost centres flow back. Tests: T1 create/terminate; T2 cost centre round trip.
- LH-133 Payroll-to-ledger posting. AC: approved run creates one balanced journal by cost centre; replay creates none; reversal reverses; closed period rejected. Tests: T1 balanced journal; T2 replay; T3 reversal; T4 closed period.
- LH-134 Optional SSO via OpenID Connect. AC: linked tenant users sign in with PeopleHub identity; unmapped email denied; local login unaffected. Tests: T1 mapped login; T2 unmapped; T3 local login still works.
- LH-135 Contract tests and schema versioning. AC: both repos run the same schema suite in CI. Tests: T1 breaking change fails CI.
