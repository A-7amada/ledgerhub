# Blueprint (proposal, to be discussed with the owner before implementation)

- Layers: Domain, Application, Infrastructure, Web. Dependencies point inward only, enforced by an architecture test.
- Modules are bounded contexts (Finance, Workforce, Sales, Purchasing, Inventory, Compliance). A module may call another only through Application-layer interfaces. No circular references.
- Tenancy: every tenant-owned table has TenantId. Postgres RLS with a non-owner app role. Tenant context set per request and per job.
- Platform kernel (from PeopleHub concepts): auth, lockout, TOTP, roles and page permissions, approval engine, audit log, notifications, job queue with dead-letter and correlation IDs, export, i18n, field encryption.
- Country settings layer: one active country per company. Egypt first (ETA, VAT, labour rules). KSA and UAE later.
- Infra: free tiers only. CI on every push. Staging before production. Daily encrypted backups.
- Open choice for discussion: copy the kernel into this repo first (proposed) versus extract a shared package after Sprint 3.
