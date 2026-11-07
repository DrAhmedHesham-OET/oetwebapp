# C - Source and clinical exceptions

Nothing here was guessed. Each row needs a person: the owner, or a clean copy of the original page. Reviewer wording and the proposed letters are in the working folder, not this repository.

## Held: the corrected text is NOT live (17)

The source page is damaged or contradictory, or the recipient is unclear, so no letter can be settled yet. The older text stays live and these source-note corrections are not applied. The register records them as needing review.

| Letter | Kind | What a person must settle |
|---|---|---|
| Dietetics - Urgent Referral - Sarah Mitchell | source | The task does not show whether this GP knows the patient: treat as new, or as known? |
| WR-0002 | clinical | The plan's purpose clause reads clinically doubtful ('to prevent future osteoporosis'). |
| WR-0079 | source | The discharge dressing is both 'daily' and 'every 4-7 days' on the page. |
| WR-0205 | clinical | The admission and discharge dates, the age and the lung history do not fit one timeline. |
| WR-0148 | source | The DOB, an earlier condition and part of the plan are unreadable on the only copy. |
| WR-0230 | source | The printed appointment date is before the injury, and the parents' address is unreadable. |
| WR-0214 | source | The page is damaged and its findings do not fit the printed diagnosis. |
| WR-0021 | source | The page is corrupted and lacks the diagnosis; a clean original is needed. |
| WR-0232 | source | The operation year (2008 or 2009) and the letter date cannot be settled. |
| WR-0190 | clinical | 'Atacand Plus 32/12.5 25mg/day' and the letter date need a person. |
| WR-0023 | source | The age is both 30 and 24 with no DOB, and symbols are lost. |
| WR-0106 | source | 'Risperidone 4g' on the page, and the destination (care home or apartment) conflicts. |
| WR-0120 | source | Medicine lines on the page are corrupted; a clean original is needed. |
| WR-0147 | source | The recipient address and the end of the task are damaged. |
| WR-0189 | source | The DOB, the medicines and a key status are unreadable; a clean original is needed. |
| WR-0131 | source | The task, recipient and three history lines are cut off; a clean original is needed. |
| WR-0226 | clinical | 'by 2 units q.i.d.' on nightly insulin, and the addressee's first name, conflict on the page. |

## Live with a question open (21)

The two reviewers approved each letter as better than the text it replaces, and the questioned value stays exactly as the source prints it. The state is `reviewed_exception_open`, and the owner's sign-off refuses these until the question is closed by a new sign-off.

| Letter | Text changed | Question |
|---|---|---|
| WR-0006 | yes | Clonidine '100 mg' and amlodipine 'BD' as printed. |
| WR-0050 | yes | 'stabilise severity' as printed: left out of the letter until settled. |
| WR-0103 | no | Discharge valproate and Navane doses as printed. |
| WR-0081 | yes | Haemoglobin in g/dL as printed: 72 and 112 cannot be g/dL. |
| WR-0203 | yes | 'Lovan 200g' and 'Mogodol' as printed: not stated in the letter until settled. |
| WR-0116 | yes | The antidepressant and its dose ('200g') as printed. |
| WR-0082 | yes | Insulin '(1 wk.)': does it limit one dose or the whole regimen? |
| WR-0229 | yes | Insulin '(1 wk.)': does it limit one dose or the whole regimen? |
| WR-0115 | yes | The page's date format: 10 November or 11 October 2012. |
| WR-0020 | yes | 'Oral' ceftriaxone in a child with a penicillin allergy, and the swab organism, as printed. |
| WR-0196 | yes | The address, and an unreadable past-history line. |
| WR-0013 | yes | The lump size is corrupted ('S5cm'), and whether this doctor knows the patient. |
| WR-0089 | yes | 'Neurontin 100 mg qh' as printed: the frequency is unreadable. |
| WR-0027 | yes | Augmentin Duo Forte '125mg' and metformin '800mg' as printed. |
| WR-0039 | yes | Whether cefaclor solves the probenecid interaction, as printed. |
| WR-0049 | no | Celecoxib before a possible gastric bleed is excluded, as printed. |
| WR-0225 | no | Aspirin 75 mg 'q.i.d.' before admission, as printed. |
| WR-0219 | yes | Combantrin-1 below two years: the page contradicts itself. |
| WR-0118 | yes | Both 'limping' and 'unable to weight bear' on the page: the letter is silent on both. |
| Podiatry - Routine Referral - George Wilson | no | The page lists conditions with no medicine or allergy line. |
| Podiatry - Urgent Referral - Linda Chen | yes | The page lists conditions with no medicine or allergy line, for an urgent referral. |

## Settled by earlier owner decisions

| Letter | Decision applied |
|---|---|
| WR-0211, WR-0077 | Owner, 4 Nov 2026 (register 06, item C3): treat the reader as a new doctor. Recorded as the human decision on the sign-off. |
| Occupational Therapy transfer, Thomas Nguyen | Owner, 4 Nov 2026 (register 06, item C5): the letter stays dated 29 August 2026. Reviewer B would have used 28 August. |
| WR-0024, WR-0208 | Owner-delegated decision, 9 Oct 2026: no date line. Reviewer B would have added one, so WR-0208 stays REVISE in the register with this note. |

## Answer-sheet PDFs: decision needed

Fifteen tasks show a separate sample PDF as "Answer sheet" on the candidate's result page, beside the Model Answer. Nobody has reviewed these PDFs against the source, and they are not in house style. Admin > Settings > All backend tunables > `writing.results_show_answer_sheet` turns them off in one click. It is still on, pending the owner's decision.

WR-RR-22/04/1998, WR-0012, WR-0032, WR-0033, WR-0056, WR-0057, WR-0107, WR-0128, WR-0143, WR-0188, WR-0195, WR-0225, WR-0226, WR-0231, WR-0233.

## Style points left as they are

- **Dates without a year:** twelve letters write a day and month where the year is clear from the letter date or the same sentence (for example "from 20 to 22 March"). Rule 6 asks for a four-digit year. Both reviewers passed them, and seven are at or near the 200-word limit, so adding years would mean cutting clinical content. Not changed. Say if you want them changed.
- **Generic opening, specific closure:** WR-0014, WR-0019, WR-0022, WR-0037, WR-0038, WR-0046, Optometry Helen Morris and Speech Pathology Robert King open with general ongoing care and close with specific documented steps. Reviewers judged the closures distinct under rule 44, and Jev disagreed on some. WR-0196 had the same pattern with a true repeat, and that one was fixed. These are the ones to sample first.
- **Rule 42 against rule 45:** for WR-0050, WR-0089, WR-0024, WR-0154 and WR-0017, allergies and habits were added for a new reader under rule 42's never-drop list, even where the stored note marked them irrelevant. If you read rule 45 as outranking rule 42 for an allied-health reader, these additions can come out.

## Checks found to be wrong during the audit

Three of the audit's own steps were wrong and were caught before anything went live. Reviewer B's word count on WR-0062 was off (170, where the deployed counter gives 184). My own date correction on WR-0060 came from misaligned PDF text, and the blind round caught it from the page image, so it was reverted. One disposition proposed dropping a medicine frequency on WR-0050, and the source-mismatch check refused it.
