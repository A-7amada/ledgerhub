# Sprint 14: Point of sale (Epic E12 Counter)

Ahmed's expansion candidates list POS as a later candidate (docs/stories/EXPANSION-2026-12-04.md, "Later candidates"). This is the smallest version that gives a shop something usable: one screen that takes a counter sale and leaves the ledger and the stock right.

## Epic E12 Counter
- LH-149 POS counter sale. AC: one screen takes a counter sale for a customer and a warehouse: pick items with a quantity and a price, and the sale posts a posted sales invoice, issues the stock for each line and takes the cash into the till account with the receipt allocated to the invoice. The approval control stays: a sale over the company's invoice approval threshold does not post, it stops with a message naming the approval and leaves the invoice waiting, with no stock move and no receipt written. An unknown item, a quantity of zero or less, or a sale with no lines is refused with a clear message. AR/EN labels, and the screen needs `finance.post`.
  Test cases written before the code (Dec 5):
  - T1 a counter sale posts, issues and takes the cash: with stock of 10 units received at 100 and a sale of 2 units at 150 plus 14 percent VAT, the invoice reads Posted with total 342.00, nothing is outstanding on it, the warehouse holds 8 units, and the till account 1000 is 342.00 higher than before the sale.
  - T2 a sale over the approval threshold stops cleanly: with an approval chain for `sales_invoice` at 1000 and a sale of 10 units at 150, the sale is refused with a message that names the approval, the invoice is left PendingApproval, and no stock move and no receipt were written for it.
  - T3 bad input writes nothing: an unknown item, a quantity of zero and a sale with no lines each fail with a clear message and leave the invoice count, the stock and the till untouched.
  - T4 the counter screen opens and takes a sale: the signed-in admin sees the screen with the items listed, and posting two units at 150 plus 14 percent VAT leaves a Posted invoice for 342.00 and 8 units in the warehouse.
  - T5 the counter needs finance.post: a Viewer gets 403 on the sale and no invoice is written.

Outcome (Dec 5): LH-149 Done. PosService.SellAsync posts the invoice through the normal submit path, so the approval threshold still applies, then issues each line and takes the cash into 1000 with the receipt allocated. /Pos is the counter screen behind finance.view to open and finance.post to sell, with AR/EN labels and a nav link. Five tests green (T1-T5). Live on staging at commit 6951502: a counter sale on the nile company posted INV-100006 for 171.00, the trial balance shows 171.00 debit on 1000 and 171.00 credit on 1100 for Dec 5, and IT-LIVE reads 5 units at WH-LIVE after the one unit was issued. Gap: a sale over the threshold leaves the invoice waiting for approval, and a cashier cannot retry it from the counter screen, so the invoice is finished on /Sales once approved.

- LH-150 printed counter receipt. AC: after a counter sale the cashier can open a printable receipt for that invoice and hand it to the customer; it shows the invoice number and date, the customer, each line with its quantity, price, net and VAT, and the net, VAT and total. A receipt for an invoice that does not exist, or that belongs to another company, is not found. AR/EN labels, and the receipt needs `finance.view`.
  Test cases written before the code (Dec 5):
  - T6 the receipt shows the sale: after a counter sale of 2 units at 150 plus 14 percent VAT, the receipt page returns 200 and carries the invoice number, the customer, the line, net 300.00, VAT 42.00 and total 342.00.
  - T7 an unknown receipt is not found: the receipt page for an invoice id that does not exist returns 404.
