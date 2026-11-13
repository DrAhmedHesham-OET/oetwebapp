# Unrestricted cart: any courses, packages and add-ons in one order (owner briefs 13-14 Nov 2026)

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
| No combination limits | Superseded the same day by the owner's final decision (`FINAL_Unrestricted_Cart_All_Courses_And_Addons_2026-11-13.pdf`): NO product blocks, replaces or forces the removal of another, so the first release's `FindConflict` overlap rule is deleted. What remains are refusals about the BUYER's own account (a bundle already held / upgrade, Tutor Book already held, profession gate, one currency), all skipped for an order bought for another candidate. The checkout screen explains them and links back to the cart. |
| Discounts | The coupon engine already priced every line of `items`; plan lines are matched by plan code. |
| Checkout session | Saved-quote binding accepts the extra plan codes in `addOnCodes`; profession gate and snapshot-drift check run for every plan. |
| Completion (`ApplyCheckoutCompletionAsync`) | The former inline plan block is now `ApplyPlanLineAsync` (unchanged logic, parameterised). The first plan runs it as before; each extra plan gets its own `Subscription` (id `subx{n}-{quoteId}`, so a replay finds it) and runs the same logic (Pending Verification / manual hand-over / automatic, credits, bundle lots, entitlements). The "replaces the learner's earlier packages" step never cancels packages of the same order. |
| Manual payment approval | A quote with extra plans goes through the shared completion first (`CarriesAddOnLines`), then the ordinary approval of the first plan, then `ActivateOrderExtraPlansAsync` releases every extra package as verified, exactly once. Same for a gateway receipt approved from Orders. |
| Mark as Fulfilled | The replacement step skips the order's own packages. |
| Refund (full) | Both the gateway-webhook path and the admin refund (`RefundService`) cancel every package of the order and reverse the extra plans' wallet credits, gift credits and practice lots. |
| Approval order races | If another order's approval cancelled a package while its own payment waited, approving its own order releases it again. A discount code that shifts dates (free months / trial extension) is applied to every package of the order. |
| Messages | Payment-succeeded / subscription-changed notifications, the WhatsApp text on the return page and the manual-payment message name **every** purchased item. Delivery method reports manual hand-over if any package needs it. |
| Admin | The proof/order screens read the quote's items (all lines). The learner's Access panel marks the extra packages as purchases. |

## Package replacement (changed 13 Nov 2026)

A verified plan purchase used to cancel every other current package of the learner (`replaced_by_verified_plan_purchase`, three places).
That is gone: the owner's brief says "allocate and activate every purchased entitlement without overwriting existing access". One rule,
`PlanReplacement.Replaces`, now decides it for checkout completion, manual approval and Mark as Fulfilled: only a genuine pay-the-difference
upgrade ends the lower tier it upgrades (a higher tier of the same Full / Crash family and category, or the Full bundle that upgrades a
Classic course). Independent packages, add-ons and the hidden stand-alone container are never cancelled, and packages of the same order
never replace each other (the bundle carry-over in `CourseBundleFulfilment` ignores them too).

## Owner checks (not run by the agent)

1. Cart with Writing Crash Course + Recorded Speaking Crash Course + Double Special + 2 Private Speaking Sessions + 3 Writing Letter Assessments + an extra add-on quantity, paid by UK bank transfer: one proof, all three items and the total in the message and on the admin screen, nothing active until Approve, then three active subscriptions on the Access panel.
2. Same cart paid by a gateway: three Pending Verification packages, one receipt row; Approve releases all three.
3. A cart with two levels of one course: the checkout screen explains it, the cart is unchanged, nothing charged.
4. Discount code on a 3-package cart: every eligible line shows its saving, the total matches.
5. Full refund of a 3-package order cancels all three.


## Final decision, 13 Nov 2026 ("Unrestricted cart. No exceptions.")

What changed on top of the first release:

| Area | Behaviour |
| --- | --- |
| Add-ons | Parent-course eligibility never blocks a purchase (`addon_requires_parent`, `addon_incompatible`, `no_eligible_parent` are gone from the quote). An add-on hangs off the order's own course, else the learner's named / qualifying / live course, else the hidden stand-alone container (`StandaloneAddonSubscriptions`). Only a Tutor Book the buyer already holds is still refused (a double charge). |
| Quantities | A code repeated N times in `addOnCodes` is ONE line of quantity N (cart stepper 1-99 for add-ons; a course package is always 1). The add-on's own catalogue maximum (`MaxQuantity`) is the only limit. Fulfilment now multiplies letters and sessions by the quantity (it did not before). |
| Storefront | The Tutor Book and Writing-letter add-ons are no longer hidden unless the learner's course qualifies; the add-on modal always offers checkout. |
| For another candidate | Checkout has "This order is for another candidate" (name, e-mail, note). The order is quoted, paid and receipted like any other, but NOTHING is granted to the buyer: no subscription, balance, credit or add-on (`CartBeneficiary`, `CompleteOrderHeldForBeneficiaryAsync`). The beneficiary lives in the quote snapshot (`validation.beneficiary`, with a pointer to a matching account that is never used automatically). Manual approval confirms the funds only. Admin sees "FOR ANOTHER CANDIDATE: name <email>" in the proof message and an `order.held_for_beneficiary` audit row; assignment is the existing Admin > Users > Access grant tools. |
| Payment security | Untouched: catalogue pricing, authorised discounts, mandatory receipt proof, funds confirmation, audit and fraud checks. |

| Using private Speaking sessions | Owner decision 14 Nov 2026: booking needs NO qualifying course. The `live_tutor_not_eligible` gate and the plan-flag lock on `/private-speaking` and `/speaking` are gone. A booking is gated only by a session credit on the learner's own subscription (found by a direct query, so credits on the hidden stand-alone container count) or, on the PayPal path, by the payment. |

Not built: a one-click "assign this order to user" action (the admin grants each item with the existing tools) and a dedicated admin queue / alert for held orders (they appear as ordinary payment proofs). Other use-time checks (for example Writing letter submission) were not reviewed in this change.
