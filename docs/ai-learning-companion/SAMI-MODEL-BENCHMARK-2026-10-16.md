# Sami candidate model benchmark: DeepSeek 4.1 Flash vs GLM-5.3-Flash (15-16 Oct 2026)

Owner order: clean A/B of the candidate chatbot on the same account state, both models High effort, no fallback during the test.
Routing is unchanged: PRIMARY `opencode|deepseek-v4.1-flash` High, FALLBACK `opencode|glm-5.3-flash` High, no third fallback.

## Method

- Test candidate reset to baseline A1 (exam 31 Dec 2026, targets 350, L330/R310/W300/S340, 90 min weekdays and 180 weekends, night shifts Mon+Wed, plan v1) before every scenario.
- ABBA order. Packs: 200-question bank (en, ar, mixed), `SCN_ATTACH`, `SCN_LINK_GUARD`, `SCN_SURFACE`, `SCN_STUDY_PLAN`, `SCN_ADMIN_FACTS`, `SCN_ARABIC`, `SCN_LINK_MODEL`.
- Scoring PASS / PARTIAL / FAIL per turn (agent-read with automated full-text checks). Not human UAT.
- Build drift: other sessions deployed 8 times during the run. The pin moved only after a file diff showed no Sami-relevant change; killed runs were re-run.

## Result (407 scored model-dependent turns)

| | DeepSeek 4.1 Flash | GLM-5.3-Flash |
|---|---|---|
| Accuracy (PASS + 0.5 PARTIAL) | 97.1% (392 / 6 / 9) | 93.4% (360 / 40 / 7) |
| Candidate turns only | 98.7% | 93.5% |
| Arabic bank / category pack | 99.7% / 94.4% | 94.5% / 81.5% |
| Foreign-script leaks | 1 | 12 |
| Admin facts (12 q, twice) | 5-9 answered, 3-6 timeouts | 12 of 12 both times |
| Avg model latency, English bank | 11.8 s | 8.3 s |
| Cost, same runs (list price) | about $3.0 | about $1.4 |

## Model-independent defects found

1. `companion_create_study_plan` takes no arguments and regenerates from the SAVED goal, so a confirmed new exam date is not applied; both models then claim it was.
2. OCR provider unavailable for scanned PDFs (`pdf_ocr_unavailable`).
3. PDF text layer loses ligatures ("Writing" -> "Wring").
4. STT mishears months/numbers in code-switched audio.
5. Link guard drops a valid link when the model labels it "Open X".
6. Arabic "what is my Writing score" is answered by the fixed resolver with a results link.
7. Admin assistant at Max effort loops on codebase tools and times out.

Nothing in this document changes routing; the owner decides after reading the report.
