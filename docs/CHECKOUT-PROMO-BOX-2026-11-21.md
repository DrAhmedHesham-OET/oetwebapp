# Checkout promo box: how to manage it (owner brief 21 Nov 2026)

The promo box is the tap-to-copy code (for example **BLACK15**) next to the "Coupon code" field on the checkout page.
You manage all of it yourself in the Admin Panel. No developer is needed for any change.

**Where:** Admin > Billing > **Pricing** > the **Checkout promo** tab.

## What you can do

| You want to | Do this |
| --- | --- |
| Switch the box on or off | Flip **Show the promo box on the checkout page**, then **Save changes**. |
| Change the code shown | Edit **Promo code** on that campaign (for example BLACK15 to XMAS10), then **Save changes**. |
| Add another campaign | Click **Add campaign**, fill **Promo code** (and, if you like, the name and the text), then **Save changes**. |
| Choose which ONE campaign candidates see | Tick **Featured at checkout** on that campaign, then **Save changes**. Only the ticked campaign is shown. |
| Switch between campaigns | Tick **Featured at checkout** on a different campaign and save. Nothing else changes. |
| Change the words in the box | Edit **Text shown in the box**. It appears above the code. Leave it blank to show only the code. |
| Remove a campaign | Click **Delete** on it, then **Save changes**. |

Each campaign has three fields: **Promo code** (copied exactly as typed, no spaces), **Campaign name** (only you see it, to tell campaigns apart)
and **Text shown in the box** (optional, up to 120 characters).

## Rules the system keeps for you

1. **The code must be a real discount code.** Create it first in Billing > **Coupons** (or Marketing > Discount codes). If you type a code
   that does not exist, Save refuses and says so. This stops a typo from reaching candidates.
2. **The box only shows while that discount is live.** If the featured code is paused, expired, used up or not started, candidates see
   no box (so nobody copies a code that checkout would refuse). Each campaign card shows the discount status, and the
   **Live on the checkout page right now** panel tells you exactly what candidates see, or why they see nothing.
3. **One featured campaign at a time.** To switch the box on you must have a featured campaign.
4. **Updates are automatic.** The checkout page reads this on every load. After you save, the next candidate (or a refresh) sees the change.
5. **Copying still works.** A tap copies the code and also puts it in the Coupon code field; the candidate then taps **Apply**.
6. Up to 20 campaigns can be kept. Every save is recorded in the audit log (Admin > Audit log, search "billing").

## Example: switch from BLACK15 to a new campaign

1. Billing > Coupons: make sure the new code (say XMAS10) exists and is active.
2. Billing > Pricing > **Checkout promo** > **Add campaign**. Type XMAS10, a name such as "Christmas 2026", and the text "Christmas offer: 10% off".
3. Tick **Featured at checkout** on the XMAS10 campaign. The preview on the right shows exactly what candidates will see.
4. Click **Save changes**. Open the checkout page to confirm.

Keep BLACK15 in the list (unticked) if you may use it again; it is not shown to anyone while it is not featured.

## Notes for developers

Mechanics, wire keys and protections are in `docs/BILLING.md` section 13 ("One-tap promo code box").
