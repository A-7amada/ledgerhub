# Sprint 14: signup hardening (found in production smoke, Dec 5)

The production smoke test on Dec 5 found two things about signup. Both are small and both matter because signup is how every real company enters the system.

## Epic E13 Onboarding
- LH-151 signup is atomic, and a company's plan can be set after it exists.
  AC1 the opening-balance lines are parsed and validated before anything is written, so a bad line (too few fields, or an amount that is not a number) shows the error and leaves no company, no user and no account behind; a valid signup creates the company, its admin, its chart of accounts and one balanced opening journal.
  AC2 a short name that is already taken still writes nothing.
  AC3 a plan stays optional at signup: no plan means no module restriction, which is the documented rule in EntitlementService, so this stays allowed and is now covered by a test instead of being assumed.
  AC4 a platform operator can put an existing company on a plan from /Console, which is audited like every other tenant transition. Before this there was no route at all: the plan could only be given at signup, so a company created without one could never get one, and no company could ever change plan except by paying through /Billing.
  AC5 both screens keep their English and Arabic labels.

  Test cases, written before the code (Dec 5):
  - T1 the wizard completes and seeds the company (already existed).
  - T2 a bad opening line writes nothing: `0` and `1100,abc,0` each show the error and leave no tenant and no user.
  - T3 a taken short name writes nothing: the second signup is refused and the first company keeps its one user.
  - T4 a signup without a plan is allowed and unrestricted: the tenant has no plan and its admin opens /Sales and /Payroll.
  - T5 the signup screen renders in English and Arabic with the plan list and the opening-balance field.
  - T6 an operator sets a company plan from the console: the plan is stored and `tenant.plan` is audited.

  Outcome (Dec 5): implemented in `SignupController` (lines parsed and validated before anything is written: at least two lines, debits equal credits, every code in the starting chart; amounts that are not numbers get their own message), `ConsoleController.SetPlan` using the existing audited `PlatformService.ChangePlanAsync` (`tenant.plan.change`), a plan select and Set plan button on /Console, and the `SetPlan` label in both resource files. OnboardingTests: 6 of 6 pass.
  Second gap found while checking the fix on staging: a single valid opening line parsed fine but the journal was refused after the company existed ("A journal needs at least two lines"). That is why the pre-create validation covers the journal shape and the codes, not only the parse.
