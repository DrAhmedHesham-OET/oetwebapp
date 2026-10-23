# Reading closure: PASS/FAIL report (24 Oct 2026)

Answer to the owner's **"Reading Reply"** of 24 Oct 2026. Every figure below is read from production with the time it was
read (UTC); nothing is described as tested that was not tested. The snapshot used for the held-question lists is
**2026-10-23 22:28 UTC**.

## 0. Verdict

| # | What you asked | Verdict |
| --- | --- | --- |
| 1 | Consolidated, prioritised list of the questions needing a missing source passage, with the exact exam and PDF | **PASS** — 213 questions on 64 paper-parts, split into the 7 files that really need a replacement PDF (85 questions) and the 128 that do not (section 1). |
| 2 | The Answer Key conflicts for tutor review, with the approved answer, the quotation and the dispute | **PASS** — 66 conflicts, listed in section 2 and as a CSV for the tutor. **No key was changed.** |
| 3 | Review the remaining validation failures; fix technical/formatting ones without unnecessary AI calls | **PASS for the technical half** — three defects in the checker itself were fixed and shipped; 11 held drafts validated in one batch four minutes after the deploy with **no model call**. The other 38 need a person or a regeneration (section 3). |
| 4 | Production tests of Part A only, Part B only, Part C only and Full Reading Exam | **PASS at the API level, in production, with the QA account** — four real attempts, submitted and reviewed; every count, scope, PDF and reasoning panel checked (section 4). **Visual/mobile rendering not verified here** (no device or phone viewport in this environment). |
| 5 | Claude Max usage safeguards, and no paid API fallback during Reading background processing | **PASS on the paid-API question** (structurally impossible). **PARTIAL on the safeguard**: the 75 % pause now has admin controls but cannot fire until you enter two token estimates (section 5). |

**Is Reading closed? NO.** 2,993 of 3,310 questions (90.4 %) now carry a validated Source Evidence & Reasoning panel;
**317 are still held**, and 213 of those need a file only you can supply. That is down from 359 at 17:01 UTC on 23 Oct.

| Moment (UTC) | Validated | Held |
| --- | --- | --- |
| 23 Oct 17:01 (your message) | 2,951 | 359 |
| 24 Oct 22:28 (this report) | **2,993** | **317** |

No catalogue was restarted and no question was regenerated in bulk. The only model calls this round were the ones the
existing retry policy already had scheduled, plus **four** for the two multiple-choice questions that a checker defect had
blocked permanently (section 3.4).

## 1. The 213 questions that still lack their passage

Two very different problems were mixed in the old list, so they are separated here.

**A. The passage set is not in the PDF the platform holds.** The stored text for these parts contains the question pages
and nothing else: 22-44 % of what a normal part of that type carries, and the page-by-page re-read (text layer plus OCR)
added no article. Only a replacement file fixes these — one per row, 7 files, 85 questions.

| Examination | Part | Questions | Questions held | Stored text | File the platform holds |
| --- | --- | --- | --- | --- | --- |
| Anna Hartford 2 — Vision Impairment | A | Q1-2, 4-20 | 19 | 3,139 characters (43% of a normal Part A) | `AH2-PartA.pdf` |
| Atlas Practice Series 16 — Assessing pain | B | Q1-6 | 6 | 1,778 characters (26% of a normal Part B) | `atlas-16-PartB.pdf` |
| Atlas Practice Series 16 — Assessing pain | C | Q7-22 | 16 | 5,633 characters (42% of a normal Part C) | `atlas-16-PartC.pdf` |
| Atlas Practice Series 17 — Overweight and obese children | B | Q1-6 | 6 | 2,139 characters (31% of a normal Part B) | `atlas-17-PartB.pdf` |
| Atlas Practice Series 17 — Overweight and obese children | C | Q7-22 | 16 | 5,985 characters (44% of a normal Part C) | `atlas-17-PartC.pdf` |
| Atlas Practice Series 18 — Snakebite in children | B | Q1-6 | 6 | 1,554 characters (23% of a normal Part B) | `atlas-18-PartB.pdf` |
| Atlas Practice Series 18 — Snakebite in children | C | Q7-22 | 16 | 3,021 characters (22% of a normal Part C) | `atlas-18-PartC.pdf` |

**Priority 1 — send these 7 files** (the file name is what the platform currently holds, so it is unambiguous):

1. `AH2-PartA.pdf` — **Anna Hartford 2 (Vision Impairment), Part A** — 19 of 20 questions dead (Q1-2, 4-20).
2. `atlas-16-PartB.pdf` and `atlas-16-PartC.pdf` — **Atlas 16 (Assessing pain), Parts B and C** — all 22 questions dead.
3. `atlas-17-PartB.pdf` and `atlas-17-PartC.pdf` — **Atlas 17 (Overweight and obese children), Parts B and C** — all 22.
4. `atlas-18-PartB.pdf` and `atlas-18-PartC.pdf` — **Atlas 18 (Snakebite in children), Parts B and C** — all 22.

**B. Isolated gaps inside a part whose text is present.** For these 57 parts the PDF is fine and the stored text is 73-133 %
of a normal part; one to eight individual questions rely on something the text layer does not carry — a table cell, a box,
a figure, or a region whose text layer is scrambled (Atlas 11 Part A Q17 is the clearest example: the page's text runs
`e ndos cop y and co lonosco p y`). **No replacement PDF is needed.** Each of these can be closed by an administrator
writing the panel from the page (Admin > Content > Reading > the question > write the reasoning), and the remaining ones
are the first candidates for a targeted page re-read.

| Examination | Part | Questions held | Held | Text present |
| --- | --- | --- | --- | --- |
| Anna Hartford 1 — Cigarette Smoking and Lung Cancer | A | Q4, 6, 9, 17 | 4 | 5,513 characters (76% of a normal Part A) |
| Anna Hartford 1 — Cigarette Smoking and Lung Cancer | C | Q8, 10 | 2 | 15,971 characters (118% of a normal Part C) |
| Anna Hartford 2 — Vision Impairment | B | Q1, 6 | 2 | 6,920 characters (100% of a normal Part B) |
| Anna Hartford 3 — Vaccines and Immunisation | A | Q7-8, 10, 13, 16 | 5 | 5,493 characters (76% of a normal Part A) |
| Anna Hartford 3 — Vaccines and Immunisation | B | Q2 | 1 | 7,173 characters (104% of a normal Part B) |
| Atlas Practice Series 02 — Paracetamol overdose | A | Q18-19 | 2 | 8,906 characters (123% of a normal Part A) |
| Atlas Practice Series 06 — Nasogastric tubes | A | Q11-13 | 3 | 6,810 characters (94% of a normal Part A) |
| Atlas Practice Series 09 — Head injuries | A | Q4, 11-12, 17-18 | 5 | 5,543 characters (76% of a normal Part A) |
| Atlas Practice Series 11 — Iron deficiency | A | Q5, 7, 10, 13, 18 | 5 | 7,216 characters (99% of a normal Part A) |
| Atlas Practice Series 16 — Assessing pain | A | Q1, 3, 8, 10-11, 13, 19-20 | 8 | 5,978 characters (82% of a normal Part A) |
| Atlas Practice Series 18 — Snakebite in children | A | Q5-6, 11, 16-17, 19 | 6 | 6,849 characters (94% of a normal Part A) |
| Atlas Practice Series 19 — Hashimoto's thyroiditis | A | Q13, 20 | 2 | 7,296 characters (101% of a normal Part A) |
| Atlas Practice Series 20 — Vitamin C deficiency | A | Q11-12, 16, 18 | 4 | 6,336 characters (87% of a normal Part A) |
| Atlas Practice Series 21 — Dengue fever | C | Q8, 10-11 | 3 | 13,254 characters (98% of a normal Part C) |
| Atlas Practice Series 22 — Variations in HIV testing | A | Q13, 19 | 2 | 9,574 characters (132% of a normal Part A) |
| Atlas Practice Series 23 — Tuberculosis | A | Q9, 19 | 2 | 8,021 characters (111% of a normal Part A) |
| Atlas Practice Series 25 — Schizophrenia | A | Q5-6, 13-16 | 6 | 7,270 characters (100% of a normal Part A) |
| Atlas Practice Series 26 — Inguinal hernia | A | Q9, 17, 20 | 3 | 7,705 characters (106% of a normal Part A) |
| Atlas Practice Series — Kaplan asthma and ECT | A | Q8, 14-15, 17 | 4 | 6,590 characters (91% of a normal Part A) |
| Nova Practice Series 01 — Skin Cancer | A | Q12 | 1 | 6,047 characters (83% of a normal Part A) |
| Nova Practice Series 07 — Angina | C | Q13 | 1 | 11,913 characters (88% of a normal Part C) |
| Nova Practice Series 14 — Stroke | B | Q3, 6 | 2 | 9,218 characters (133% of a normal Part B) |
| Very Difficult Reading Exams 01 — Systemic sclerosis (SSc) | A | Q15 | 1 | 6,939 characters (96% of a normal Part A) |
| Very Difficult Reading Exams 01 — Systemic sclerosis (SSc) | B | Q5-6 | 2 | 5,437 characters (79% of a normal Part B) |
| Very Difficult Reading Exams 02 — Polycythemia | A | Q16, 20 | 2 | 8,791 characters (121% of a normal Part A) |
| Very Difficult Reading Exams 02 — Polycythemia | B | Q4 | 1 | 5,688 characters (82% of a normal Part B) |
| Very Difficult Reading Exams 03 — Rheumatoid arthritis | A | Q1, 5 | 2 | 7,591 characters (105% of a normal Part A) |
| Very Difficult Reading Exams 04 — Treatment of fractures | A | Q3-4, 9, 17, 19-20 | 6 | 5,884 characters (81% of a normal Part A) |
| Very Difficult Reading Exams 04 — Treatment of fractures | C | Q19 | 1 | 13,406 characters (99% of a normal Part C) |
| Very Difficult Reading Exams 05 — Branched-Chain Amino Acid Supplements | B | Q6 | 1 | 5,562 characters (81% of a normal Part B) |
| Very Difficult Reading Exams 08 — Cancer T-cell immunity | A | Q9, 19 | 2 | 7,676 characters (106% of a normal Part A) |
| Very Difficult Reading Exams 08 — Cancer T-cell immunity | B | Q1 | 1 | 5,054 characters (73% of a normal Part B) |
| Very Difficult Reading Exams 09 — Brain Imaging In Children | A | Q16 | 1 | 7,126 characters (98% of a normal Part A) |
| Very Difficult Reading Exams 10 — Cytokines | C | Q14 | 1 | 12,241 characters (91% of a normal Part C) |
| Very Difficult Reading Exams 11 — Cannabis use disorder | A | Q8 | 1 | 6,470 characters (89% of a normal Part A) |
| Very Difficult Reading Exams 12 — Gaucher Disease | A | Q1 | 1 | 6,052 characters (83% of a normal Part A) |
| Very Difficult Reading Exams 12 — Gaucher Disease | C | Q13, 15 | 2 | 12,060 characters (89% of a normal Part C) |
| Very Difficult Reading Exams 13 — Psoriasis | B | Q1 | 1 | 5,714 characters (83% of a normal Part B) |
| Very Difficult Reading Exams 13 — Psoriasis | C | Q15 | 1 | 14,181 characters (105% of a normal Part C) |
| Very Difficult Reading Exams 15 — Eczema / Dermatitis | A | Q1 | 1 | 7,844 characters (108% of a normal Part A) |
| Very Difficult Reading Exams 15 — Eczema / Dermatitis | C | Q14 | 1 | 10,815 characters (80% of a normal Part C) |
| Very Difficult Reading Exams 16 — Autism Spectrum Disorder | A | Q12-13, 17 | 3 | 7,982 characters (110% of a normal Part A) |
| Very Difficult Reading Exams 16 — Autism Spectrum Disorder | B | Q1 | 1 | 5,495 characters (80% of a normal Part B) |
| Very Difficult Reading Exams 17 — Galectin-3 | A | Q16-17, 20 | 3 | 6,429 characters (89% of a normal Part A) |
| Very Difficult Reading Exams 17 — Galectin-3 | C | Q8 | 1 | 11,689 characters (87% of a normal Part C) |
| Very Difficult Reading Exams 19 — Phenotyping childhood lymphoedema | A | Q15, 18-19 | 3 | 8,187 characters (112% of a normal Part A) |
| Very Difficult Reading Exams 19 — Phenotyping childhood lymphoedema | B | Q6 | 1 | 5,788 characters (84% of a normal Part B) |
| Very Difficult Reading Exams 20 — Atrial fibrillation (AF) | A | Q7 | 1 | 7,170 characters (99% of a normal Part A) |
| Very Difficult Reading Exams 20 — Atrial fibrillation (AF) | C | Q10, 13 | 2 | 12,162 characters (90% of a normal Part C) |
| Very Difficult Reading Exams 21 — Changes in gastrointestinal function | A | Q11 | 1 | 6,826 characters (94% of a normal Part A) |
| Very Difficult Reading Exams 22 — Spigelian hernia | A | Q8, 17 | 2 | 7,182 characters (99% of a normal Part A) |
| Very Difficult Reading Exams 22 — Spigelian hernia | B | Q4 | 1 | 6,864 characters (99% of a normal Part B) |
| Very Difficult Reading Exams 22 — Spigelian hernia | C | Q13 | 1 | 12,233 characters (91% of a normal Part C) |
| Very Difficult Reading Exams 23 — Battens Disease | B | Q4 | 1 | 6,766 characters (98% of a normal Part B) |
| Very Difficult Reading Exams 23 — Battens Disease | C | Q7, 10, 17 | 3 | 11,495 characters (85% of a normal Part C) |
| Very Difficult Reading Exams 24 — DNA Sequencing Technologies | B | Q5 | 1 | 6,490 characters (94% of a normal Part B) |
| Very Difficult Reading Exams 25 — Chronic fatigue syndrome (CFS) | A | Q19 | 1 | 7,197 characters (99% of a normal Part A) |


## 2. The 66 Answer Key conflicts

Each row is a question where a **blind second reading**, given only the quotation and its meaning, chose a different option
from the approved key. That is a strong signal of a wrong key, an ambiguous question or an unlucky quotation — it is not
proof, which is why **not one key was touched**. Section 2's table shows the approved answer, what the second reading chose
and the quotation; the CSV adds the question stem, both option texts and the reasoning already written, so a tutor can rule
on each one in a single pass.

- Full sheet for the tutor: `docs/reading-reports/reading-key-conflicts-2026-10-24.csv` (66 rows).
- Ruling: **no key is changed until you or a tutor approves it.** When one is approved, correct it in the admin question
  editor; the stored reasoning for that question is invalidated automatically because its fingerprint changes.
- A quotation can look off-topic for the examination's title: Part B carries six unrelated short extracts and Part C two
  unrelated long texts, and the title is taken from one of them. Every quotation belongs to its own question's text; the CSV
  carries the stem so each row can be read as a pair.
- Part B and Part C questions make up most of the list (Part A matching rows are checked deterministically against the
  named text, so they rarely disagree).

| Examination | Q | Approved | Second reading chose | Quotation from the paper |
| --- | --- | --- | --- | --- |
| Anna Hartford 1 — Cigarette Smoking and Lung Cancer | B Q6 | **A** | B | A patient who presents to a public hospital emergency department should be treated as a public patient. … For a Medicare claim to be paid for a patient in a public hospital, the patient must be… |
| Anna Hartford 1 — Cigarette Smoking and Lung Cancer | C Q11 | **C** | A | allied health professionals who work in a rural or remote area have a broader scope of practice than those who work in metropolitan areas. … This allows them to better meet the needs of… |
| Anna Hartford 1 — Cigarette Smoking and Lung Cancer | C Q14 | **A** | D | Considering this, healthcare professionals must understand their professional and individual scope of practice. Some tasks, while they are within the scope of practice for a profession, may not be… |
| Anna Hartford 2 — Vision Impairment | B Q3 | **A** | C | provides a more comprehensive assessment of the risk factors for stroke … Vascular disease (prior myocardial infarction, peripheral artery disease or aortic plaque) |
| Atlas Practice Series 13 — ADHD | C Q16 | **B** | A | vaccination can starve an infectious disease outbreak in the same way that firebreaks can starve a bushfire: by reducing the fuel it needs to keep spreading. If the immune proportion is high… |
| Atlas Practice Series 19 — Hashimoto's thyroiditis | C Q15 | **B** | D | People who drink three to four cups of coffee a day are more likely to see health benefits than problems, experiencing lower risks of premature death and heart disease than those who abstain,… |
| Atlas Practice Series 23 — Tuberculosis | B Q3 | **C** | A | they all have a common theme. They reinforce the need for risk assessment, introducing control meaures and follow-up monitoring and review systems. |
| Atlas Practice Series 25 — Schizophrenia | B Q5 | **A** | B | Responsibilities may include collection, analysis, and feedback of … infection data and trends to healthcare providers; consultation on infection risk assessment, prevention and control strategies |
| Atlas Practice Series 26 — Inguinal hernia | C Q21 | **A** | C | medication reduced pain by only about 30% and failed to work for 2 out of 3 patients. |
| Atlas Practice Series — Kaplan asthma and ECT | C Q22 | **C** | B | ECT is often given two to three times a week … In Dana’s case, a few treatments are all that is needed to resolve her catatonia and soon she will be healthy enough to be discharged home |
| Jayden Book 1 — Bed Bugs | B Q5 | **C** | A | We are requesting your assistance with the detailed review of the Hospital On-Call Coverage (HOCC) Program; … The HOCC Program review has three primary objectives: |
| Jayden Book 3 — Survey On Skin-Lightening Creams | B Q2 | **B** | A | higher nurse patient ratios translated into a reduction in gastrointestinal bleeding … Failure to rescue is the term used when early warning signs of upper gastrointestinal bleeding, sepsis, deep… |
| Nova Practice Series 01 — Skin Cancer | B Q5 | **C** | B | palpate the arm at the antecubital fossa to locate the brachial artery with your non-dominant hand … Inflate the bladder until no blood is flowing through the artery and no pulse is palpated. The… |
| Nova Practice Series 01 — Skin Cancer | C Q15 | **C** | D | After years of studies that seemed to swing between dire warnings and cheery promises about what our favourite caffeinated beverages do and don’t do |
| Nova Practice Series 01 — Skin Cancer | C Q21 | **D** | A | found regular coffee drinking may help prevent colon cancer from coming back after treatment. … a “significant and linear” association between drinking coffee and lower risk of colon cancer… |
| Nova Practice Series 02 — Total Knee Replacement | C Q20 | **D** | C | In contrast, people with dyslexia showed much less adaptation in their brain activity, even when listening to a single speaker. The same pattern was seen when study participants viewed written words. |
| Nova Practice Series 04 — Norovirus | C Q15 | **B** | C | Brain tests at the age of three appear to predict a child's future chance of success in life, say researchers. … These youngsters are more likely to become criminals, dependent on welfare or… |
| Nova Practice Series 04 — Norovirus | C Q16 | **C** | B | The US researchers from Duke University say the findings highlight the importance of early life experiences and interventions to support vulnerable youngsters. |
| Nova Practice Series 05 — Diabetes | C Q8 | **D** | A | The Human Connectome Project is the mapping of all the connections inside the brain, to get a better understanding of how the wiring works and what it means for things like intellect, the… |
| Nova Practice Series 05 — Diabetes | C Q19 | **B** | D | can be effective in treating depression and anxiety in cancer patients … The cloud of doom seemed to just lift … This study made a huge difference, and it's persisted. |
| Nova Practice Series 07 — Angina | C Q22 | **C** | B | Our findings suggest it is possible that boys and girls could exhibit different trauma symptoms and that they might benefit from different approaches to treatment. |
| Nova Practice Series 08 — Gallstones | B Q5 | **C** | A | Fetal Monitoring Training System (including 15 Cardiotocograph (CTG) ‘Training Simulator’ cases) … two (2) K2MS - Fetal Monitoring Training System ‘Training Simulator’ CTG case studies |
| Nova Practice Series 16 — Chicken Pox and Shingles | C Q22 | **A** | C | Individuals who have sustained a cold-related injury are at a 2- to 4-fold greater risk of developing a subsequent cold-related injury. … patients with frostbite should be counselled about their… |
| Very Difficult Reading Exams 02 — Polycythemia | B Q2 | **B** | A | DEBATABLE Concepts of Laparoscopic splenectomy Malignant hematologic diseases Huge splenomegaly (> 25 cm) Malignant splenic tumor Pericapsular inflammation Large lymph nodes at the splenic hilum… |
| Very Difficult Reading Exams 02 — Polycythemia | C Q16 | **C** | weak | The prevalence of oral candidiasis among AIDS patients, (particularly women rather than men, although not yet an established fact) is estimated to be between 9% and 31% |
| Very Difficult Reading Exams 02 — Polycythemia | C Q21 | **B** | weak | Good oral hygiene practices may sporadically help to prevent oral thrush in people with weakened immune systems. |
| Very Difficult Reading Exams 03 — Rheumatoid arthritis | C Q10 | **D** | B | Individuals with Paget's disease experience rapid bone repair, which causes a variety of symptoms from softer bones to enlarged bone growth, typically in the pelvis, lower back (spine), hips,… |
| Very Difficult Reading Exams 04 — Treatment of fractures | C Q11 | **D** | A | Opioid-induced constipation and opioid bowel dysfunction presents with a myriad of symptoms … the presence of straining, pain, nausea and vomiting … A physical examination should also be conducted… |
| Very Difficult Reading Exams 05 — Branched-Chain Amino Acid Supplements | B Q5 | **C** | A | CKD is usually defined as a curtailment of the Glomerular filtration rate (<60 mL·min−1·1 73 m−2), excess urinary albumin excretion (≥30 mg/d or mg/gCr), or to be more precise, it can be a… |
| Very Difficult Reading Exams 07 — Prostate cancer | C Q21 | **D** | B | Once an aneurysm bleeds, the chance of death is 30 to 40 percent and the chance of moderate to severe brain damage is 20 to 35 percent, even if the aneurysm is treated. |
| Very Difficult Reading Exams 08 — Cancer T-cell immunity | C Q7 | **D** | A | Conjunctivitis often involves inflammation and swelling of the conjunctiva or the clear membrane covering the eye and lining the inner eyelids. |
| Very Difficult Reading Exams 08 — Cancer T-cell immunity | C Q8 | **D** | A | It is very common among young children, particularly those in school or daycare. |
| Very Difficult Reading Exams 09 — Brain Imaging In Children | C Q12 | **A** | D | Humans and monkeys are most commonly infected with the yellow fever virus; mosquitoes transmit the virus back and forth between monkeys, humans or both. |
| Very Difficult Reading Exams 09 — Brain Imaging In Children | C Q14 | **B** | weak | treatment consists primarily of supportive care in a hospital. This includes providing fluids and oxygen, maintaining adequate blood pressure, replacing blood loss |
| Very Difficult Reading Exams 10 — Cytokines | C Q16 | **D** | A | It occurs when fat and calcium accumulate in the arteries that supply blood to the heart. Over time, less blood reaches the heart and heart muscle dies. If the plaque blocks the arteries… |
| Very Difficult Reading Exams 11 — Cannabis use disorder | B Q6 | **C** | B | Dermosome Microfluidics Moisturizer Decorte Moisture Liposome Face Decorte Moisturizer Cream |
| Very Difficult Reading Exams 11 — Cannabis use disorder | C Q13 | **C** | B | Only a brain biopsy or an examination of brain tissue after death (autopsy) can confirm the presence of Creutzfeldt-Jakob disease. But doctors can often make an accurate diagnosis based on your… |
| Very Difficult Reading Exams 12 — Gaucher Disease | C Q8 | **C** | D | It is true that in the short term, weight loss can improve insulin sensitivity. … Regaining lost weight after a diet often leads to another weight loss attempt. … regained weight is more… |
| Very Difficult Reading Exams 12 — Gaucher Disease | C Q9 | **C** | A | Beginning a stressful new job or going through a divorce are just two examples of life events that can spur emotional eating. … the underlying stress, emotional pain, depression, and/or anxiety… |
| Very Difficult Reading Exams 13 — Psoriasis | C Q9 | **D** | C | Healthy people usually take in about 10 percent of the iron contained in the food they eat, which meets normal dietary requirements. … Over time, they absorb and keep in their body between five to… |
| Very Difficult Reading Exams 14 — Aarskog-Scott syndrome | C Q17 | **D** | B | Dry mouth most commonly occurs as a side effect of medications that cause a decrease in saliva production, including blood pressure medications, antihistamines, antidepressants, diuretics,… |
| Very Difficult Reading Exams 15 — Eczema / Dermatitis | B Q4 | **A** | B | Sterile technique is used when changing dressings, administering parenteral (other than the digestive tract) medications, and performing surgical and other procedures such as urinary… |
| Very Difficult Reading Exams 15 — Eczema / Dermatitis | B Q6 | **C** | B | Patients with genitourinary sarcomas are relatively in a bad state, when compared with other soft tissue regions. Prognosis is relatively poor and can be explained by the high proportion seen in… |
| Very Difficult Reading Exams 15 — Eczema / Dermatitis | C Q17 | **B** | C | Hepatitis B is a viral liver infection. Again, most adult bodies are able to fight off the virus. In this case, it is referred to as Acute (something that does not last long) Hepatitis B. |
| Very Difficult Reading Exams 16 — Autism Spectrum Disorder | B Q5 | **C** | A | Chen et al used a vitamin B12 solution to treat radiation-induced moist dermatitis. The cure rate at 10 days was 100%, which was significantly different from the control group. |
| Very Difficult Reading Exams 16 — Autism Spectrum Disorder | C Q13 | **B** | C | one of the most important preventive measures for the Ebola virus and Marburg virus is frequent hand-washing. Use soap and water, or use alcohol-based hand rubs containing at least 60 percent… |
| Very Difficult Reading Exams 16 — Autism Spectrum Disorder | C Q18 | **B** | A | Atopic is a term used to describe allergic conditions such as asthma and hay fever. |
| Very Difficult Reading Exams 17 — Galectin-3 | C Q10 | **D** | C | Diseases that are not occupation-specific, but are aggravated at work, such as occupational asthma … Occupational asthma (also known as work-related asthma) is asthma that is caused by or made… |
| Very Difficult Reading Exams 18 — Clostridium tetani tetanus | B Q4 | **B** | C | those cells can distinguish into specialized cells and can split to produce more stem cells … stem cells distinguish into all specified cells, ectoderm, endoderm and mesoderm |
| Very Difficult Reading Exams 18 — Clostridium tetani tetanus | B Q6 | **B** | C | The Federal Government is providing an additional $200 million for dementia research over the next five years. … As part of the Federal Government’s commitment to dementia research |
| Very Difficult Reading Exams 18 — Clostridium tetani tetanus | C Q15 | **C** | D | prompted the technique of ‘couching’, a form of cataract operation … With the aid of a sharp instrument to penetrate the eye and dislocate the lens, the navigational vision could be restored in an… |
| Very Difficult Reading Exams 20 — Atrial fibrillation (AF) | C Q8 | **C** | B | Zika is spread to people primarily through the bite of an infected aedes species mosquito (aedes aegypti and aedes albopictus). … A pregnant woman can pass Zika to her fetus during pregnancy or… |
| Very Difficult Reading Exams 21 — Changes in gastrointestinal function | C Q9 | **C** | A | FASDs can affect every person in different ways, and can range from mild to severe. … A person with an FASD might have: abnormal facial features, such as a smooth ridge between the nose and upper… |
| Very Difficult Reading Exams 21 — Changes in gastrointestinal function | C Q19 | **D** | C | The most common way for someone to get Valley fever is by inhaling Coccidioides spores that are in the air. … In extremely rare cases, people can get infected from an organ transplant if the organ… |
| Very Difficult Reading Exams 21 — Changes in gastrointestinal function | C Q20 | **B** | A | Coccidioides is thought to grow expeditiously in soil after heavy rainfall and then disperse into the air most vigorously during hot, dry conditions. For example, hot and dry weather conditions… |
| Very Difficult Reading Exams 22 — Spigelian hernia | B Q1 | **C** | A | Ultimately, our clinical results are limited by our self-selected patient population and the lack of a comparison group and longer term follow-up to ascertain the durability of response. However,… |
| Very Difficult Reading Exams 23 — Battens Disease | B Q2 | **A** | B | For many years, Spinal cord stimulation has been used as a salvage treatment for intractable CRPS even though many studies have not proven long-term benefit. … Newer dorsal root ganglion (DRG)… |
| Very Difficult Reading Exams 23 — Battens Disease | C Q9 | **D** | A | Addison's disease symptoms usually develop slowly, often over several months … Sometimes, however, the signs and symptoms of Addison's disease may appear suddenly. |
| Very Difficult Reading Exams 23 — Battens Disease | C Q12 | **B** | A | Androgens, male sex hormones, are produced in small amounts by the adrenal glands in both men and women. They cause sexual development in men and influence muscle mass, libido and a sense of… |
| Very Difficult Reading Exams 23 — Battens Disease | C Q16 | **D** | A | Recent studies have shown that carpal tunnel syndrome, like all other cumulative trauma disorders, is on the rise while other workplace injuries have leveled off. |
| Very Difficult Reading Exams 24 — DNA Sequencing Technologies | C Q7 | **A** | C | Renovascular hypertension is as likely to occur with bilateral stenosis (when arteries to both kidneys are narrowed) as with unilateral stenosis (when the artery to one kidney is narrowed). |
| Very Difficult Reading Exams 24 — DNA Sequencing Technologies | C Q20 | **A** | B | Patients who take blood thinners (anticoagulation medications) are more prone to rectal bleeding. |
| Very Difficult Reading Exams 25 — Chronic fatigue syndrome (CFS) | B Q2 | **A** | B | Patients that have required IV insulin infusions can be transitioned to subcutaneous insulin once infusion rates are stable and glucose controlled … Because IV insulin has a very short half-life,… |
| Very Difficult Reading Exams 25 — Chronic fatigue syndrome (CFS) | B Q4 | **B** | A | Although an uneasy consensus favoring moderate mid-postprandial exercise as better suited for glycaemia benefits exists among researchers, pre-meal exercise has its advantages … The patient found… |
| Very Difficult Reading Exams 25 — Chronic fatigue syndrome (CFS) | B Q6 | **B** | C | Critically ill (%) Non Critically ill (%) P … Dose of gentamicin (mg/kg) 5 3/9 (33.3) 0/22 0.003* … 2 1/9 (11.1) 17/22 (77.3) |
| Very Difficult Reading Exams 25 — Chronic fatigue syndrome (CFS) | C Q16 | **C** | D | The image and resolution produced by MRI are quite detailed and can detect tiny changes of structures within the body. |


## 3. The validation failures

### 3.1 What was actually wrong (fixed and shipped this round)

Three checks were holding drafts whose text was correct. The evidence is in the production rows themselves:

| Check | What it did | Why it was wrong | Evidence |
| --- | --- | --- | --- |
| `forbidden_wording` | Matched a bare "extraction" or "garbled" | Those are the paper's own words: *pentane extraction*, *biocompatibility extraction*, *slurred or garbled speech* | 5 held drafts, **all 5** false positives (Jayden 1 Q20, Jayden 4 B2, Atlas 25 C10, Nova 14 Q6, Nova 14 Q14) |
| `evidence_garbled` | Counted every single letter as letter-spacing | `(e.g.` yields the letters e and g; `SP-B and SP-C` yields b, c, a, d | 3 held drafts, **all 3** false positives |
| `quote_not_in_source` | Refused any quotation fragment shorter than three words | A bullet list quoted with an ellipsis always splits into a one-word heading (`Hydrocolloids … concerns about use for infected wounds`) | 12 held drafts, 10 of them this |
| `answer_not_in_evidence` | Compared "isn't" with "is not" literally | The paper prints the contraction; the key prints the full form | 1 held draft (Atlas 12 Q11) |

A letter that follows a full stop, hyphen or slash is printed shorthand and no longer counts as letter-spacing; the meta
phrases are now matched only when they can only mean the model's input; a short fragment is verified against the paper like
any other, while the quotation as a whole still needs five words and one phrase of three; real negatives are expanded on
both sides inside that one check, so the paper's stored version and its fingerprint do not move.

### 3.2 Proof it worked, in production

The worker re-checks every held draft against the checks as they are, before any generation, and spends no model call on it.
Four minutes after the deploy it validated **11 drafts in one batch** (22:14:20-22:14:21 UTC): Atlas 02 A Q17, Atlas 04 A
Q9 and Q13, Atlas 12 A Q3 and Q11, Atlas 13 A Q1, Atlas 15 A Q2, Jayden 1 A Q20, Nova 14 A Q6 and Q14, VDRE 01 A Q19.

### 3.3 What remains (38 rows)

Of the 67 you counted, **11** were the checker false positives fixed this round (the re-check validated them with no model
call) and **2** were the multiple-choice questions that the same defect had blocked permanently (regenerated deliberately,
four provider calls, both now validated). The rest have moved on through the ordinary retry loop since your message — some
validated, some now held for a different reason. **38 remain in these checks**, and they are genuine: the approved answer's
words are not in the quotation, the quotation is not in the paper, or the model's reply was not the expected JSON. Each is
listed with what the check said, so an administrator can act on it directly.

| Examination | Q | Check | What the check says | Approved answer |
| --- | --- | --- | --- | --- |
| Atlas Practice Series 07 — Wounds and tetanus | A Q17 | answer_not_in_evidence | None of the approved answer words appear in the quotation. | 5 times |
| Atlas Practice Series 14 — Evaluating cognitive function | A Q17 | answer_not_in_evidence | None of the approved answer words appear in the quotation. | 0 |
| Atlas Practice Series 15 — Transfusion reaction | A Q12 | answer_not_in_evidence | None of the approved answer words appear in the quotation. | systolic blood pressure |
| Atlas Practice Series 17 — Overweight and obese children | A Q16 | answer_not_in_evidence | None of the approved answer words appear in the quotation. | poor intake |
| Atlas Practice Series 18 — Snakebite in children | A Q15 | answer_not_in_evidence | None of the approved answer words appear in the quotation. | a brown snake bite |
| Atlas Practice Series 18 — Snakebite in children | A Q18 | answer_not_in_evidence | None of the approved answer words appear in the quotation. | 100 mL of 0.9% saline |
| Atlas Practice Series 19 — Hashimoto's thyroiditis | A Q14 | answer_not_in_evidence | None of the approved answer words appear in the quotation. | subclinical hypothyroidism |
| Atlas Practice Series 19 — Hashimoto's thyroiditis | A Q17 | answer_not_in_evidence | None of the approved answer words appear in the quotation. | laboratory error |
| Atlas Practice Series 21 — Dengue fever | A Q17 | answer_not_in_evidence | None of the approved answer words appear in the quotation. | NS1 ELISA |
| Jayden Book 5 — Resveratrol | A Q10 | answer_not_in_evidence | None of the approved answer words appear in the quotation. | 693 |
| Nova Practice Series 02 — Total Knee Replacement | A Q10 | answer_not_in_evidence | None of the approved answer words appear in the quotation. | infection, blo |
| Nova Practice Series 04 — Norovirus | A Q12 | answer_not_in_evidence | None of the approved answer words appear in the quotation. | They are) vomi |
| Nova Practice Series 05 — Diabetes | A Q15 | answer_not_in_evidence | None of the approved answer words appear in the quotation. | 11 mmols/lL |
| Nova Practice Series 06 — Glandular Fever | A Q12 | answer_not_in_evidence | None of the approved answer words appear in the quotation. | 14-21 |
| Nova Practice Series 13 — Tobacco Smoking | A Q10 | answer_not_in_evidence | None of the approved answer words appear in the quotation. | Under 30 |
| Nova Practice Series 13 — Tobacco Smoking | A Q12 | answer_not_in_evidence | None of the approved answer words appear in the quotation. | Australian gove |
| Nova Practice Series 15 — Ganglion Cyst | A Q10 | answer_not_in_evidence | None of the approved answer words appear in the quotation. | women |
| Nova Practice Series 16 — Chicken Pox and Shingles | A Q11 | answer_not_in_evidence | None of the approved answer words appear in the quotation. | Chicken pox, zo |
| Nova Practice Series 16 — Chicken Pox and Shingles | A Q16 | answer_not_in_evidence | None of the approved answer words appear in the quotation. | not a |
| Nova Practice Series 17 — Varicose Veins | A Q12 | answer_not_in_evidence | None of the approved answer words appear in the quotation. | Menopause, preg |
| Nova Practice Series 18 — Appendicitis | A Q9 | answer_not_in_evidence | None of the approved answer words appear in the quotation. | Size [of a] fin |
| Very Difficult Reading Exams 02 — Polycythemia | A Q13 | answer_not_in_evidence | None of the approved answer words appear in the quotation. | Erythropoietin (EPO) |
| Very Difficult Reading Exams 03 — Rheumatoid arthritis | A Q14 | answer_not_in_evidence | None of the approved answer words appear in the quotation. | relation between RF seropositivity & CXCL10 levels |
| Very Difficult Reading Exams 05 — Branched-Chain Amino Acid Supplements | A Q8 | answer_not_in_evidence | None of the approved answer words appear in the quotation. | anabolic state enhances |
| Very Difficult Reading Exams 05 — Branched-Chain Amino Acid Supplements | A Q11 | answer_not_in_evidence | None of the approved answer words appear in the quotation. | BCCA Consumption |
| Very Difficult Reading Exams 07 — Prostate cancer | A Q14 | answer_not_in_evidence | None of the approved answer words appear in the quotation. | No |
| Very Difficult Reading Exams 09 — Brain Imaging In Children | A Q11 | answer_not_in_evidence | None of the approved answer words appear in the quotation. | no |
| Very Difficult Reading Exams 09 — Brain Imaging In Children | A Q17 | answer_not_in_evidence | None of the approved answer words appear in the quotation. | 61% |
| Very Difficult Reading Exams 12 — Gaucher Disease | A Q9 | answer_not_in_evidence | None of the approved answer words appear in the quotation. | Not clear yet |
| Very Difficult Reading Exams 15 — Eczema / Dermatitis | A Q11 | answer_not_in_evidence | None of the approved answer words appear in the quotation. | false positive result |
| Very Difficult Reading Exams 20 — Atrial fibrillation (AF) | A Q10 | answer_not_in_evidence | None of the approved answer words appear in the quotation. | Five |
| Very Difficult Reading Exams 22 — Spigelian hernia | A Q12 | answer_not_in_evidence | None of the approved answer words appear in the quotation. | Spelian zone |
| Very Difficult Reading Exams 24 — DNA Sequencing Technologies | A Q12 | answer_not_in_evidence | None of the approved answer words appear in the quotation. | Aplastic anaemia |
| Atlas Practice Series 18 — Snakebite in children | A Q14 | evidence_garbled | The quotation still has the PDF's letter-spacing; write the words as they should read. | swollen or tender draining lymph nodes |
| Atlas Practice Series 11 — Iron deficiency | A Q17 | quote_not_in_source | These words were not found in the exam text: "refer men aged over 40 years and women over 50 years for endoscopy and colonoscopy". | endoscopy and colonoscopy |
| Very Difficult Reading Exams 14 — Aarskog-Scott syndrome | B Q2 | quote_not_in_source | These words were not found in the exam text: "months.". | A |
| Atlas Practice Series 26 — Inguinal hernia | C Q18 | unreadable_reply | The reply was not the requested JSON object with all four fields. | B |
| Very Difficult Reading Exams 15 — Eczema / Dermatitis | C Q20 | unreadable_reply | The reply was not the requested JSON object with all four fields. | A |

### 3.4 The parts that need a person, not a model

- **33 `answer_not_in_evidence`** — the quotation does not contain the approved answer's words. In most of these the key and
  the paper genuinely differ in form (`5 times` vs the paper's `5-dose course`, `poor intake` vs `food intake`, `laboratory
  error` vs the table's `Lab error`, `systolic blood pressure` vs `systolic BP`). They need a decision, not a regeneration.
- **2 `quote_not_in_source`** — Atlas 11 Part A Q17 is the scrambled text layer described above; VDRE 14 Part B Q2 quotes a
  fragment the paper does not carry.
- **2 `unreadable_reply`** — the model returned something that was not the four-field JSON. These retry automatically.
- **1 `evidence_garbled`** — Atlas 18 Part A Q14; it will be retried and is already on the list above.
- **The two multiple-choice questions that a checker defect had blocked for good** (Atlas 25 Part C Q10, Jayden 4 Part B Q2,
  both out of attempts) were regenerated deliberately — four provider calls in total — and both are now **Validated**.

### 3.5 A separate key defect you must approve (P1)

While reviewing the keys, **26 questions in 15 Nova Practice Series papers store a truncated sentence instead of the answer
key**. For example:

- Nova 06 — Glandular Fever, Q10: *"What is the most effective way to stop the spread of glandular fever?"* stores
  `"Good hand hygiene is the best way to avoid getting gla"` (cut mid-word) instead of `good hand hygiene`.
- Nova 05 — Diabetes, Q17 stores `"examination that can quickly detect if there is any ; bl"`.
- Nova 02 — Total Knee Replacement, Q10 stores `"infection, blo"` instead of `infection and blood clots`.

This is not only a reasoning-panel problem: **the stored key is the scoring truth**, so a candidate who writes the correct
short answer is marked wrong (the grader classifies it as "incomplete" because the learner's answer is a sub-string of the
longer stored key). These keys also feed the accepted-answer re-mark, so nobody can be credited until they are repaired.

**Nothing was changed.** The full list, with the text the paper actually prints, is below; each row needs your approval
before the key is corrected.

| Examination | Questions with a truncated stored key |
| --- | --- |
| Nova Practice Series 02 — Total Knee Replacement | Q8 `opioid analgesia is administered using a patie`, Q10 `infection, blo`, Q18 `10 meters and go up and down stairs with a walkin` |
| Nova Practice Series 03 — Clinical Depression | Q12 `Suicid`, Q14 `psychological symptoms and the duration they have bee`, Q15 `sleeping ; alcoh`, Q19 `serotonin ; nora` |
| Nova Practice Series 04 — Norovirus | Q12 `They are) vomi` |
| Nova Practice Series 05 — Diabetes | Q17 `examination that can quickly detect if there is any ; bl` |
| Nova Practice Series 06 — Glandular Fever | Q10 `Good hand hygiene is the best way to avoid getting gla`, Q11 `Contact sports and heavy lifting should be avoi` |
| Nova Practice Series 09 — Overweight and Obesity | Q10 `over 340 million children and adolescents aged 5-19 wer`, Q17 `personal choice' and resisting political change - compa` |
| Nova Practice Series 10 — Chronic obstructive pulmonary disease | Q13 `Chronic bronchitis is long term inflammation of the bro`, Q14 `Stopping smoking is the most important way to ease symp` |
| Nova Practice Series 12 — Necrotising Fasciitis | Q8 `Surgical, accid`, Q10 `bacterial infection that affects the tissue benea` |
| Nova Practice Series 13 — Tobacco Smoking | Q12 `Australian gove` |
| Nova Practice Series 15 — Ganglion Cyst | Q18 `pass instruments through the incision to remove the cys`, Q20 `liquid contents of the cysts out of the sac via the syr` |
| Nova Practice Series 16 — Chicken Pox and Shingles | Q11 `Chicken pox, zo` |
| Nova Practice Series 17 — Varicose Veins | Q12 `Menopause, preg` |
| Nova Practice Series 18 — Appendicitis | Q9 `Size [of a] fin` |
| Nova Practice Series 19 — Back Pain | Q16 `heat or cold packs and gentle exercise TEXT 4 Specif`, Q18 `walking, swimmi` |
| Nova Practice Series 20 — Menopause | Q17 `Premature ovari` |

## 4. Production tests of the four candidate modes

Run against **https://api.oetwithdrhesham.co.uk** with the learner QA account (`mindreader420123@gmail.com`), on
**Atlas Practice Series 10 — Sedation** (42 questions, all three parts, every question already validated). Each mode was a
real attempt: started, answered through the API (five correct, five deliberately wrong, the rest left blank), submitted and
then read back from the review endpoint.

| Check | Part A only | Part B only | Part C only | Full Reading Exam |
| --- | --- | --- | --- | --- |
| Scope the review reports | `A_ONLY`, parts `[A]` | `B_ONLY`, parts `[B]` | `C_ONLY`, parts `[C]` | `FULL`, parts `[A,B,C]`, `isFullPaper=true` |
| Questions in the review | 20 | 6 | 16 | 42 |
| Question paper PDFs returned | Part A only (2.4 MB) | Part B only (1.7 MB) | Part C only (1.5 MB) | all three |
| PDF served to the candidate | HTTP 200, `application/pdf` | HTTP 200, `application/pdf` | HTTP 200, `application/pdf` | HTTP 200, `application/pdf` |
| Correct / incorrect / unanswered | 5 / 5 / 10 | 5 / 1 / 0 | 5 / 5 / 6 | 5 / 5 / 32 |
| Totals add up | 20 | 6 | 16 | 42 |
| Saved highlights returned | 2 (the two on the Part A PDF) | 2 (the two on the Part B PDF) | 0 (none was saved on Part C) | 4 (both parts that have them) |
| Source Evidence & Reasoning shown | 20 of 20 | 6 of 6 | 16 of 16 | 42 of 42 |
| Correct answer revealed after submit | 20 | 6 | 16 | 42 |
| Scaled score | none (part practice) | none (part practice) | none (part practice) | **58** from 5/42 (real conversion, `/42` denominator) |

A sample of what a candidate actually sees: *Part A* — reference `Text A`, quotation *"Patients in pain should be provided
with analgesia before proceeding to more general sedation."*; *Part B* — reference `Extract 1`; *Part C* — reference
`Text 1, paragraph 1`.

**Historical attempts** still open correctly, with their own scope (read from the live endpoint):

| Attempt | Scope | Items | PDFs | Panels |
| --- | --- | --- | --- | --- |
| Reading Sample 1, part practice (3 Jul) | `B_ONLY` | 6 | B only | 0 of 6 (that paper is not candidate-visible) |
| Anna Hartford 2, Part A practice (18 Aug) | `A_ONLY` | 20 | A only | 1 of 20 (19 held — the missing-passage paper above) |
| Anna Hartford 3, Part C practice (19 Aug) | `C_ONLY` | 16 | C only | 16 of 16 |
| Nova 01, full exam (30 Aug) | `FULL` | 42 | A, B, C | 38 of 42 |

**Mobile display is not verified.** This environment has no device, no phone viewport and no screenshot capability, so the
layout itself remains your QA. What is proven is the data contract the page renders: the part scope, the part-specific PDFs,
the saved highlights, the three separate result statuses and the reasoning panel.

**One production behaviour worth knowing:** a learner who has never bought a Reading package is met with HTTP 402
`no_reading_tests` at the start of an attempt, and the QA account had no Reading credits left. Three Reading tests were
granted to that single QA account through the audited admin action (reason recorded: *QA: owner-requested Reading four-mode
verification (24 Oct 2026)*), matching the grant the Listening verification received on 23 Oct. No other account was touched.


## 5. Claude Max, cost protection and Writing/Speaking priority

**No paid API can serve Reading background processing. This is structural, not a setting.**

- Every reasoning call is **pinned** to an account (`writing-claude-sub`, `writing-claude-sub-2`). The paid-API retry in
  `AiGatewayService` fires only when a call was **unpinned** and served by the platform key
  (`probe.PlatformKey && string.IsNullOrWhiteSpace(request.Provider)`), which this batch never is. A pinned call has no
  paid-API route at all, and the batch refuses to start with an empty provider list.
- Model and effort: `claude-sonnet-5-5` at `xhigh`, admin-set on Admin > Settings > AI Gateway.
- Bounded: 4 questions in parallel, 400 questions per pass, 40-minute budget, 3 attempts per question, 6 hours between
  content retries, and a pass stops after 8 consecutive provider failures.
- Writing and Speaking are excluded from the Max retry by feature-code fragment (`writing,speaking`), so they keep their
  own saved order and are never diverted.

**Where the safeguard was not real, and what changed.**

The pass-side guard (pause an account at 75 % of its 5-hour or weekly use) measured a window cap. That cap is reported by the
account's own sidecar, and the sidecar only has one when it was started with `WRITING_CLAUDE_*_TOKEN_CAP` — a deployment
value with no admin control. Production today:

| Account | Standing | 5-hour use | Weekly use | Cap reported |
| --- | --- | --- | --- | --- |
| `writing-claude-sub` | serving, reachable | 235,891 tokens | 2,284,329 tokens | **none** |
| `writing-claude-sub-2` | serving, reachable | 153,464 tokens | 1,863,375 tokens | **none** |

With no cap, the percentage is unknown, so the 75 % pause could not fire; only an admin "drain" and a real quota error
parked an account. Two admin-owned estimates now exist (Admin > Settings > All backend tunables, area Reading):

- **"Claude Max account: 5-hour token estimate"** (`reading.reasoning_claude_5h_token_estimate`, default 0 = off)
- **"Claude Max account: weekly token estimate"** (`reading.reasoning_claude_weekly_token_estimate`, default 0 = off)

Set either one and the pause works from the next pass, with no deployment: at or above
**"Reasoning backfill: pause an account at this usage"** (default 75 %) the backfill leaves that account alone, so Writing
and Speaking keep the headroom. The estimates measure the whole account, which is what the subscription window is.

**What only you can supply:** the actual numbers. A Claude Max plan's token allowance is not published and must not be
invented here. Based on the figures above, a 5-hour estimate near **2,000,000 tokens** and a weekly estimate near
**12,000,000 tokens per account** would let the 75 % pause engage before a plan actually refuses work — but that is your
decision, entered in the admin panel.

## 6. What needs your direct involvement

1. **Send 7 PDFs** (section 1A): Anna Hartford 2 Part A; Atlas 16 Parts B and C; Atlas 17 Parts B and C; Atlas 18 Parts B
   and C. 85 questions cannot be closed without them.
2. **Rule on the 66 key conflicts** (section 2 + the CSV). Nothing changes until you or a tutor says so.
3. **Approve the repair of 26 truncated Nova keys** (section 3.5). Until then, a correct answer on those questions can be
   marked wrong.
4. **Enter the two Claude Max token estimates** (section 5) so the usage pause protects Writing and Speaking.
5. **Optional:** the 128 isolated gaps need no file — say the word and an administrator writes those panels from the pages,
   or a targeted page re-read is tried first.

Everything else is mine: the remaining 33 answer/evidence differences can be worked through with the page in front of me,
and the two unreadable replies retry on their own.

## 7. What shipped, and the evidence

All work is on `main` and live.

| SHA | Change | Build images | Deploy production |
| --- | --- | --- | --- |
| `32f5794db` | the three checker false positives and the contraction fix; admin controls for the Claude Max usage estimates | 40030863317 | 40031529172 |

Push to verified live: 534 s (target 300 s). `LIVE_SHA_OK`, serving slot green, `/health/ready` and `/health/live` 200 with
`x-oet-release: 32f5794db`.

## 8. Not tested, and the risks that remain

- **Not tested — owner QA:** the review page's look on a phone; the admin controls added this round stay in the same panel
  as the existing Reading tunables.
- **Risk:** the 7 missing files hold 85 questions, and the same papers' question pages are otherwise complete, so a
  replacement PDF only adds the article text — the questions and keys do not change.
- **Risk:** the Nova keys are the scoring truth. Until they are repaired, 26 questions can under-credit a candidate; the
  accepted-answer re-mark cannot credit an answer the key does not contain.
- **Watch:** the reasoning worker keeps retrying content-held questions every six hours up to three attempts. That is by
  design and bounded; nothing schedules a bulk regeneration.
