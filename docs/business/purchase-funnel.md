# Purchase funnel

Since 2026-12-29. Answers, for first-subscription checkouts: which countries pay, which try and can't (and why), on what
device, in the browser or in the installed app, from which marketing channel, and which paper, exam, tutorial or post
the plan was chosen on. The report is `GET admin/dashboard/purchase-funnel` (Admin role only, never delegable: it holds
revenue).

**Analytics only.** The browser sends most of the source values, so nothing may grant, charge, refuse or price anything
from them.

## Two halves

| Part | Tracked by | Why |
|---|---|---|
| Before checkout: plans seen, a plan chosen, checkout started, purchase | Google Analytics' own ecommerce events (`view_item_list`, `select_item`, `begin_checkout`, `purchase`), sent by the frontend | Built in, with its own funnel reports. We store no clicks |
| From checkout on: opened, card tried, paid or refused, why, how much | This backend | Analytics can't see a decline, is blocked by some browsers and doesn't know refunds |

The numbers of the two never match exactly, for those reasons. Money questions are answered here.

## What is stored

Table `CheckoutInsights`, one row per payment:

1. **When the checkout opens** (`PaymentService.CreatePaymentAsync` → `RecordCheckoutAsync`): country, device, platform,
   page, channel, referrer host and utm tags. The frontend sends them in the optional `source` of `plans/{id}/purchase` and
   `checkout-offers/redeem`; the country comes from the edge's country header, never from the body.
   The page is where the plan was chosen; on the subscription page it is the paper, exam, tutorial or post opened just before.
2. **After the payment closes** (hourly job `EnrichCheckouts`, minute 55): whether a card was submitted, the gateway's decline
   code and the card's country. Up to 100 payments a run, newest first, so payments from before this existed are filled in
   too. A checkout the gateway doesn't know is given up after 3 lookups; if the gateway is down the run stops and the
   next one carries on.

Rules, in `CheckoutSourceRules`:

- Recording never fails a purchase: a bad value is dropped or cut, an error is only logged.
- **Never stored:** IP address, query string or fragment (they can hold a token or an email), card details other than the
  issuing country.
- `Device`: `Desktop`, `Mobile`, `Tablet`. `Platform`: `Website`, `Pwa` (installed web app), `AndroidApp` (Play Store app).
- `Channel`, first match wins: `Email` (utm), `AiAssistant`, `Campaign` (any other utm tag), `Direct` (no referrer),
  `Social`, `Search`, `Referral`. It is the visit's first page, not the last click.

## Reading how a checkout ended

`IRecurringPaymentGatewayProvider.GetCheckoutOutcomeAsync`. For Stripe, checked in test mode on 2026-12-29:

- An expired checkout's PaymentIntent is `canceled` and its `last_payment_error` is **erased**. The reason survives only on
  the charge (`latest_charge.outcome.reason`), so it is read from there.
- The session of a subscription checkout never links the PaymentIntent of a declined card; it is found through the
  session's customer. No customer means no card was ever submitted.
- A PaymentIntent without a charge means the bank's 3-D Secure step failed or was left: our code
  `authentication_incomplete`.

The gateway key needs read access to checkout sessions, invoices, payment intents and charges. No new webhook event is needed.

## How it counts

`PurchaseFunnelRules`. The steps count **people**, not tries: someone who opened five checkouts is one person
(`checkouts` counts all five).

- **Checkouts in the report:** `Kind = NewSubscription` payments by the day they were opened. A renewal or plan switch is
  not a funnel step. A payment that failed before the gateway gave it an id is left out: the customer never saw a checkout.
- **Tried a card:** submitted one, or paid.
- **Could not pay:** tried a card and never paid in the range.
- **Paid** includes payments refunded later; **revenue** does not. Revenue is USD, counted like the dashboard's overview.
- **Decline reasons** leave out people who paid in the end.
- **Country** is the visitor's; for older payments, which don't have it, the card's.
- **`totalRevenueUsd`** (countries only) is everything paid in the range, renewals and switches included, by the country of
  the subscription's first checkout. It is null while a device, platform, channel or plan filter is on.
- **`previous`** is the same number of days right before the range, with the same filters.
- **`notChecked`** is closed checkouts not looked up yet; until then "tried a card" is too low.
- A `null` key is "not recorded". Device, platform, channel and source page don't exist for checkouts before the release.

Tests: `CheckoutInsightTests`.
