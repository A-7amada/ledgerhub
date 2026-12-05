# Sprint 15: the counter after the sale (from the Sprint 14 gaps)

Two gaps were recorded when LH-149 and LH-150 closed. Both are in the counter flow a cashier uses every day, and both are small.

## Epic E12 Counter
- LH-152 finish an over-threshold counter sale from the counter screen.
  Outcome (Dec 5): implemented. A sale that stops at the threshold now records a `pos_tickets` row (migration `Sprint15PosTickets`, RLS and app-role grants at the end of `Up()`), so the items and the warehouse are remembered; `/Pos` lists the waiting sales with their approval state and offers Finish once approved; `PosService.FinishAsync` posts the approved invoice through `SalesService.PostApprovedAsync`, issues the stock that was rung, takes the cash into the till and allocates it, then removes the ticket. Four service tests (T6 to T9 in PosTests, 7 of 7 green) and two screen tests (T5 permissions, and the waiting list rendering, PosUiTests 9 of 9 green). Live on staging at commit 9a5d353: the deploy succeeded and the counter screen opens at 200 for an admin on the new build. The stop, the waiting list and the finish are proven by the six tests rather than live, because the staging probe company has no items and no second approver, so a real over-threshold sale and its approval cannot be run there; the live approval needs a second user in the company, the same gap LH-103 recorded.
  The gap: a counter sale over the company's invoice approval threshold stops with the invoice waiting, and the cashier has no way to finish it. Somebody has to go to /Sales, post it there, then come back, and the cash and the stock were never taken.
  AC1 the counter page lists the sales waiting for approval with their number, customer, total and age.
  AC2 once the approval is approved, the same row offers Post, and posting runs exactly the normal counter path: the invoice posts, the stock is issued for each line and the cash goes into the till account with the receipt allocated to the invoice.
  AC3 a sale whose approval is still pending refuses to post with a message naming the approval, and changes nothing.
  AC4 a sale whose approval was rejected shows as rejected and cannot be posted; the invoice stays as it is, so the cashier can see why.
  AC5 the page needs `finance.post` to post and `finance.view` to open, AR/EN labels, and every post is audited with the user who did it.
  Test cases written before the code (Dec 5):
  - T1 the waiting list shows the sale: after a counter sale of 2 units at 150 plus 14 percent VAT (342.00) with the approval threshold set at 300, the counter page lists the invoice with its number, the customer and 342.00, and no stock move and no receipt exist yet.
  - T2 posting after approval completes the sale: once the approval is approved, posting from the counter screen posts the invoice, issues 2 units, writes the till receipt for 342.00 allocated to the invoice, and the row leaves the waiting list.
  - T3 a pending approval refuses and changes nothing: posting a sale whose approval is still pending returns the message naming the approval and leaves the invoice unposted, the stock untouched and no receipt.
  - T4 a rejected approval cannot be posted: after the approver rejects, the row shows as rejected, posting is refused, and the invoice is still not posted.
  - T5 permissions and companies: a role without `finance.post` gets 403 on the post action, and another company's waiting sale is not listed and cannot be posted by id.

- LH-153 order the counter's recent sales by number, not by text.
  The gap: invoice numbers are text, so the recent list puts INV-100010 below INV-99999 once a company passes a thousand invoices.
  AC1 the recent list and the receipt list order by the numeric part of the invoice number, so INV-100010 comes after INV-99999.
  AC2 invoice numbers stay text and are never renumbered; a number that is not in the INV-number form sorts last instead of breaking the page.
  AC3 the list still shows the same ten most recent sales it shows today, with their receipt links.
  Outcome (Dec 5): implemented. The counter query still orders by date then text so the database returns a small window, and the newest 100 are re-ordered by the number's numeric part (`PosController.NumberRank`) before the page takes its ten. Invoice numbers stay text and are never renumbered; a number with no digits ranks below every numbered invoice. Three tests (T1, T2, T3) pass with the POS screen suite (7 of 7). Live on staging at commit 6469062: the deploy succeeded and the counter screen opens for an admin at 200 with the counter sale form.
  Test cases written before the code (Dec 5):
  - T1 numeric order: with invoices INV-99999 and INV-100010 both posted, the counter page lists INV-100010 first, and INV-99999 after it.
  - T2 a number in another shape does not break the page: an invoice numbered by hand without the INV prefix appears last and the page still returns 200 with its receipt link.
  - T3 the list is still ten: with twelve counter sales posted, the page lists ten, the newest first, each with a receipt link.
