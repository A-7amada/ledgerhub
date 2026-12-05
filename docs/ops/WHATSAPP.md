# WhatsApp bot: what the free tier allows (LH-072)

Checked December 5, 2026 against Meta's own pricing and Cloud API docs.

## The limit that matters

Meta's Cloud API **test number** is free and needs no payment method, but it can only message
recipients that you add and confirm with a code in the app dashboard. The documented cap was five
numbers; Meta's current page no longer states a number, older docs say five. Sending to anyone else
fails. So the test number proves the bot works, it cannot reach real employees.

On a real business number:

- Business-initiated messages must be pre-approved templates and are charged per message.
- Free-form replies are only allowed inside a 24-hour customer service window that the user's own
  message opens.
- Since October 1, 2026 each business number gets **1,000 free service messages a month** (no
  rollover). After that they are charged, and with no payment method on file Meta delivers within the
  free tier only.
- A real number needs a WhatsApp Business Account, a registered business number and, for production
  use, business verification.

Sources:
- https://developers.facebook.com/documentation/business-messaging/whatsapp/pricing
- https://developers.facebook.com/docs/whatsapp/cloud-api/get-started

## What LedgerHub does today

- A number counts only after the user verifies it with a one-time code (15 minute expiry, stored as a
  SHA-256 hash). An unverified number is refused.
- Commands: `payslip`, `leave`, `approve` (lists what is waiting with a short reference),
  `approve <ref>`, `reject <ref>`, `yes`, `no`.
- An approve or reject never commits on the first message: the bot asks and waits for `YES` within
  10 minutes.
- Every bot action writes an audit row (`whatsapp.link.started`, `whatsapp.link.verified`,
  `whatsapp.approve.requested`, `whatsapp.approve`, and the reject equivalents), and the whole
  conversation is stored in `whatsapp_messages`.
- No provider is connected, so on `/WhatsApp` the one-time code is shown on the page instead of being
  sent on WhatsApp, and the conversation box stands in for the phone. Both notes are on the screen.

## Turning it on later

Set the Cloud API phone number id and token as environment variables and point the Meta webhook at
`/api/v1/whatsapp/webhook`; the bot logic, verification and confirm step do not change. Expect the
1,000 service messages a month free tier per number, and template approval for anything the bot sends
first.
