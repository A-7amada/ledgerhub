# Sprint 14: signup hardening (found in production smoke, Dec 5)

The production smoke test on Dec 5 found two signup defects. Both are small and both matter because signup is how every real company enters the system.

## Epic E13 Onboarding
- LH-151 signup is atomic and always leaves a usable company. AC: the opening-balance lines and the plan are validated before anything is written, so a bad line or a missing plan leaves no company, no user and no account behind; a valid signup creates the company, its admin, its chart of accounts and, when lines were given, one balanced opening journal; a short name that is already taken still writes nothing; a signup with no plan is refused with a clear message instead of creating a company with no entitlements. AR/EN labels unchanged.
  Test cases written before the code (Dec 5):
  - T1 a bad opening line writes nothing: a signup whose opening text is `0` returns the error page and leaves the tenant, user and account counts unchanged.
  - T2 a good signup provisions the company: with one opening line `1000,5000,0` and `3000,0,5000`, one tenant exists with its admin user, its chart accounts are present, and exactly one journal exists whose debits equal its credits.
  - T3 a taken short name writes nothing: signing up with an existing short name returns the error and leaves the counts unchanged.
  - T4 a signup without a plan is refused: posting no planId returns the error page and creates no tenant.
  - T5 the screen still works: the signup page renders in English and Arabic with the plan list and the opening-balance field.
