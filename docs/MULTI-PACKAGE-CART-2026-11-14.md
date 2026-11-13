# Several course packages in one cart / one order (owner brief 14 Nov 2026)

Status: built, **not tested by the agent** (owner QA, see `AGENTS.md` "NO AUTOMATED QA ANYWHERE").

## What changed

Before: the cart (and the quote) held ONE course package (`plan`) plus add-ons; a second package was refused with a "Replace package" toast,
and every verified plan purchase cancelled the learner's other current subscriptions.

Now a cart holds any number of independent packages and add-ons. Nothing is swapped or dropped when another is added.

| Layer | Behaviour |
| --- | --- |
| Cart (`lib/cart/*`) | `addItem` only refuses a duplicate. No `plan_conflict`, no `replacePlan`. |
| Checkout URL (`lib/cart/checkout.ts`) | First plan = `priceId`; every other plan **and** add-on = repeated `addOnCodes` (the server tells them apart). |
| Quote (`LearnerService.Quotes.cs`) | `SplitCartPlanCodesAsync` + `AppendCartPlanItemsAsync`: each extra plan is a `plan` line (price x 1) with the same refusals as a single plan purchase (published, profession, bundle owned / lower / upgrade, Tutor Book owned, same currency). Extra plans + their immutable version ids live in the quote snapshot (`catalog.extraPlans`). `quote.PlanCode` stays the first plan; `quote.AddOnCodesJson` stays add-ons only. |
| Incompatible packages | `CartPlanOrder.FindConflict` (pure): two levels of one Full / Crash course, a Classic course + its upgrade, two Full Crash courses, a Tutor-Book bundle + the stand-alone Tutor Book, Ultimate + the Basic English gift. Refused with `cart_plans_incompatible` (and `cart_item_requires_own_checkout`, `cart_currency_mismatch`); the checkout screen explains it and links back to the cart. Independent products never conflict. |
| Discounts | The coupon engine already priced every line of `items`; plan lines are matched by plan code. |
| Checkout session | Saved-quote binding accepts the extra plan codes in `addOnCodes`; profession gate and snapshot-drift check run for every plan. |
| Completion (`ApplyCheckoutCompletionAsync`) | The former inline plan block is now `ApplyPlanLineAsync` (unchanged logic, parameterised). The first plan runs it as before; each extra plan gets its own `Subscription` (id `subx{n}-{quoteId}`, so a replay finds it) and runs the same logic (Pending Verification / manual hand-over / automatic, credits, bundle lots, entitlements). The "replaces the learner's earlier packages" step never cancels packages of the same order. |
| Manual payment approval | A quote with extra plans goes through the shared completion first (`CarriesAddOnLines`), then the ordinary approval of the first plan, then `ActivateOrderExtraPlansAsync` releases every extra package as verified, exactly once. Same for a gateway receipt approved from Orders. |
| Mark as Fulfilled | The replacement step skips the order's own packages. |
| Refund (full) | Both the gateway-webhook path and the admin refund (`RefundService`) cancel every package of the order and reverse the extra plans' wallet credits, gift credits and practice lots. |
| Approval order races | If another order's approval cancelled a package while its own payment waited, approving its own order releases it again. A discount code that shifts dates (free months / trial extension) is applied to every package of the order. |
| Messages | Payment-succeeded / subscription-changed notifications, the WhatsApp text on the return page and the manual-payment message name **every** purchased item. Delivery method reports manual hand-over if any package needs it. |
| Admin | The proof/order screens read the quote's items (all lines). The learner's Access panel marks the extra packages as purchases. |

## Deliberately unchanged (owner decision needed)

A verified plan purchase still ends the learner's **earlier** current packages (`replaced_by_verified_plan_purchase`, three places: checkout
completion, manual approval, Mark as Fulfilled). That rule predates this brief and is what makes a pay-the-difference upgrade replace the
lower tier. It never touches packages bought in the same order. Whether an independent package (for example Speaking) should also stop
replacing an older, unrelated package is a separate owner decision.

## Owner checks (not run by the agent)

1. Cart with Writing Crash + a Speaking package + a third eligible package, paid by UK bank transfer: one proof, all three items and the total in the message and on the admin screen, nothing active until Approve, then three active subscriptions on the Access panel.
2. Same cart paid by a gateway: three Pending Verification packages, one receipt row; Approve releases all three.
3. A cart with two levels of one course: the checkout screen explains it, the cart is unchanged, nothing charged.
4. Discount code on a 3-package cart: every eligible line shows its saving, the total matches.
5. Full refund of a 3-package order cancels all three.
