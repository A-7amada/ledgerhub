# Accessibility and RTL audit (LH-095)

Date: Dec 5, 2026. Scope: the key pages a user meets first, plus the Arabic/RTL
switch. This is a manual audit backed by one automated checklist test, not a
full WCAG conformance audit. Where a check was not done, it says so below.

## What was checked, and how

`tests/LedgerHub.Tests/AccessibilityTests.cs` (T1) renders each key page in
process and asserts four things:

1. the page declares a language (`lang=`) and a direction (`dir=`);
2. every form control is labelled, meaning it has a `<label for=...>` pointing at
   its `id`, a wrapping `<label>`, or an `aria-label`. Hidden, submit and button
   inputs are exempt because they are not data controls;
3. every table that has rows also has header cells (`<th>`), so a screen reader
   can name the columns;
4. switching the culture to Arabic turns the same page right-to-left
   (`dir="rtl"`), keeps the Arabic text, and still passes checks 1 to 3.

Pages under the automated check: `/Account/Login` (anonymous), `/Sales`,
`/Finance/TrialBalance`, `/Import`, `/Console/Billing`, `/Jobs`, and `/Sales`
again after the language switch.

## What was fixed

| Page | Finding | Fix |
|---|---|---|
| /Sales | the new-invoice form had an unlabelled customer select, date and tax rate; the three line-item rows and the add-customer form used placeholders only | visible labels on customer, date, tax rate, customer code, name and tax id; the three line rows carry `aria-label` with the row number (Description 1..3, Quantity 1..3, Unit Price 1..3) |
| /Finance/TrialBalance | the report's from/to date boxes had no label | visible From and To labels bound by `for` |
| /Account/Login, /Import, /Console/Billing, /Jobs | already labelled | no change; kept under the automated check so they stay that way |

The layout already carried `lang` and `dir` from the current culture, and loads
the RTL build of Bootstrap in Arabic, so no layout change was needed for the
direction switch.

## Known gaps

- 109 form controls in 16 views outside the key pages still have no label
  (they rely on placeholders): Inventory 25, Finance/Returns 16, Trade 16,
  Purchasing 11, Signup 7, Employees 6, Finance/Journals 5, Purchasing/Order 5,
  Notifications 4, WhatsApp 4, Portal 3, Payroll 2, Trade/Order 2,
  Approvals 1, Audit 1, Integration/Mapping 1. Tracked as LH-143 in
  docs/BACKLOG.md.
- Colour contrast was not measured; the pages use stock Bootstrap 5 classes, so
  contrast should pass, but nothing checks it.
- No automated axe or Lighthouse run: the free tier has no browser in CI, so the
  checklist is regex over the rendered HTML instead.
- No screen-reader walkthrough by a person, and no keyboard focus-order audit.
  The layout has no "skip to content" link yet.
- Validation messages are rendered as alert boxes, not tied to their field with
  `aria-describedby`.
- Arabic text in the interface is a translation of the English keys; long labels
  were not checked against the narrow column widths in the item rows.

## How to re-run

```
dotnet test tests/LedgerHub.Tests/LedgerHub.Tests.csproj --filter FullyQualifiedName~AccessibilityTests
```

A failure names the page and the control tag that broke the checklist, which is
enough to find the view.

## Live check notes

The staging pages HTML-encode Arabic as numeric character references
(`&#x627;` and so on), so a `curl` check has to decode the HTML before searching
for Arabic text. `lang`, `dir` and the `for=` attributes are plain text and can
be grepped directly.
