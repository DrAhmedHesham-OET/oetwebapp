/**
 * Typed client for the AI Command Centre's Writing Factory (`/v1/admin/ai-command-centre/writing`), owner specification v2.1, section 06.
 * The server enforces every permission, switch and state transition; this client only mirrors them for the studio. The shared export routes
 * (`/export/{versionId}`) belong to the export layer and are only called from here.
 */
import { apiClient } from '@/lib/api';
import { apiRequest } from '@/lib/api/client';
import { fetchAuthorizedBlob } from '@/lib/api/binary';
import { aiCommandCentreApi } from '@/lib/api/ai-command-centre';
import type { AccAssetDetail, AccJobDetail } from '@/lib/api/ai-command-centre';

const base = '/v1/admin/ai-command-centre';
const w = `${base}/writing`;

const enc = encodeURIComponent;

const q = (params: Record<string, string | number | undefined | null>) => {
  const p = new URLSearchParams();
  for (const [k, v] of Object.entries(params)) if (v !== undefined && v !== null && v !== '') p.set(k, String(v));
  const s = p.toString();
  return s ? `?${s}` : '';
};

export type WrRelevance = 'essential' | 'supporting' | 'background' | 'irrelevant' | 'unlabelled';
export type WrRuleClass = 'OFFICIAL_CRITERION' | 'HOUSE_STYLE' | 'AUTHORING_INTEGRITY' | '';
export type WrSeverity = 'critical' | 'high' | 'medium' | 'low';

export interface WrOption {
  code: string;
  label: string;
}

export interface WrReadiness {
  canGenerate: boolean;
  blockers: string[];
  generationEnabled: boolean;
  reviewEnabled: boolean;
  writingPaidCallsAllowed: boolean;
  allowedProviders: string[];
  dailyCapUsd: number;
  spentTodayUsd: number;
  agentActivation: string;
  missingDependencies: string[];
  bundleNumber: number | null;
  bundleEnvironment: string | null;
  provider: string | null;
  model: string | null;
  reasoningEffort: string | null;
  importerAvailable: boolean;
  blindRelevanceEnabled: boolean;
  maxBatchSize: number;
  estimatedCostPerItemUsd: number;
  itemSpendCapUsd: number;
  professions: string[];
  letterTypes: WrOption[];
  tunablesPage: string;
  /** The most pages one candidate letter (or case-note set) may have; photos are read one page at a time. */
  letterMaxPages: number;
  /** The largest single file, in megabytes. */
  letterMaxFileMb: number;
  /** File types the letter uploader accepts, as extensions without the dot. */
  letterFormats: string[];
}

export interface WrGenerateRequest {
  /** Optional: blank or 'auto' lets the platform suggest it from the idea (Medicine when the idea gives no clue). */
  profession?: string;
  /** Optional: blank or 'auto' (the default) lets the platform pick from the idea. Otherwise a catalogue code such as LT-RR. */
  letterType?: string;
  speciality?: string;
  setting?: string;
  patientProfile?: string;
  recipient?: string;
  complexity?: string;
  difficulty?: string;
  purpose?: string;
  topic?: string;
  /** The case in plain words (for example "an advanced Medicine referral for a 55-year-old with worsening breathlessness"). */
  brief?: string;
  count: number;
  batchKey?: string;
  itemSpendCapUsd?: number;
  /** writing_case_notes = case notes, task and recipient only (no model-answer call); writing_task = case notes + model answer; writing_model_answer = a model answer for a saved case. */
  mode?: 'writing_case_notes' | 'writing_task' | 'writing_model_answer';
  sourceVersionId?: string;
  /** Run the jobs through the provider's batch service (about half price, results within the batch window). Honoured only while batching is on. */
  batch?: boolean;
}

export interface WrEstimate {
  count: number;
  perItemUsd: number;
  basis: string;
  sampleSize: number;
  totalUsd: number;
  itemCapUsd: number;
  dailyCapUsd: number;
  spentTodayUsd: number;
  wouldExceedDailyCap: boolean;
  minModelCallsPerItem: number;
  maxModelCallsPerItem: number;
  warnings: string[];
  /** What Auto would choose for this request (profession and letter type), shown before any paid call. Absent from older servers. */
  resolved?: WrResolvedRequest | null;
}

export interface WrGenerateResult {
  batchKey: string;
  estimate: WrEstimate;
  jobs: AccJobDetail[];
}

/** What the platform decided for the fields the owner left on Auto, and why. */
export interface WrResolvedRequest {
  profession: string;
  professionAuto: boolean;
  letterType: string;
  letterTypeLabel: string;
  letterTypeAuto: boolean;
  /** 0 to 1. Low when the idea gave no clear signal. */
  letterTypeConfidence: number;
  reasons: string[];
}

/** One click: the jobs are created AND already asked to run (the ai-worker performs them). Poll each job until it is no longer in flight. */
export interface WrGenerateNowResult {
  batchKey: string;
  resolved: WrResolvedRequest;
  estimate: WrEstimate;
  jobs: AccJobDetail[];
}

export interface WrAssetRow {
  id: string;
  title: string;
  profession: string | null;
  topic: string | null;
  difficulty: string | null;
  currentVersionId: string | null;
  currentVersionNumber: number | null;
  currentStatus: string | null;
  publishedVersionId: string | null;
  requiresSecondApproval: boolean;
  updatedAt: string;
}

export interface WrWordCount {
  bodyWords: number;
  min: number;
  max: number;
  withinBand: boolean;
  delta: number;
  convention: string;
}

export interface WrSentenceEvidence {
  id: string;
  paragraphRole: string;
  words: number;
  sourceRefs: number[];
  invalidRefs: number[];
  supported: boolean;
  flags: string[];
}

export interface WrNoteEvidence {
  n: number;
  relevance: WrRelevance | string;
  /** included | excluded | missing | not_evaluated */
  status: string;
  reason: string;
  usedBySentences: string[];
}

export interface WrEvidence {
  sentences: WrSentenceEvidence[];
  notes: WrNoteEvidence[];
  missingEssential: number[];
  includedIrrelevant: number[];
  unsupportedSentences: string[];
  included: number;
  excluded: number;
  missing: number;
  wordCount: WrWordCount;
}

export interface WrIssue {
  severity: WrSeverity;
  category: string;
  anchor: string;
  quote: string;
  explanation: string;
  ruleClass: WrRuleClass | string;
}

export interface WrRelevanceReport {
  status: 'completed' | 'skipped' | 'failed' | string;
  skippedReason: string | null;
  provider: string | null;
  model: string | null;
  labels: Array<{ n: number; relevance: string; reason: string | null }>;
  disagreements: Array<{ n: number; authored: string; blind: string; level: 'major' | 'minor' | 'suggestion' | string; reason: string | null }>;
  compared: number;
  agreed: number;
  ledgerEntryIds: string[];
}

/** A person's recorded decision on one blind-relevance disagreement line. It is a record beside the version: it never changes the version's content or hash. */
export interface WrRelevanceDecision {
  line: number;
  decision: 'keep_author' | 'accept_reviewer' | string;
  note: string | null;
  decidedBy: string;
  decidedByName: string;
  decidedAt: string;
}

export interface WrEditSpan {
  id: string;
  paragraphRole: string;
  currentText: string | null;
  proposedText: string | null;
  /** replaced | deleted | inserted */
  change: string;
}

export interface WrEditPreview {
  id: string;
  versionId: string;
  /** pending | applied | invalid */
  status: string;
  instruction: string;
  interpretationEnglish: string;
  operation: string;
  spans: WrEditSpan[];
  problems: string[];
  warnings: string[];
  wordsBefore: number;
  wordsAfter: number;
  baseContentHash: string;
  provider: string;
  model: string;
  appliedVersionId: string | null;
  createdBy: string;
  createdAt: string;
}

export interface WrEditApplyResult {
  version: { id: string; assetId: string; versionNumber: number; status: string };
  patchId: string;
  diff: Array<{ id: string; change: string; before: string | null; after: string | null }>;
  untouchedSentences: number;
  untouchedIdentical: boolean;
  wordsBefore: number;
  wordsAfter: number;
  nextStep: string;
}

export interface WrAnalysis {
  versionId: string;
  assetId: string;
  assetTitle: string;
  profession: string | null;
  versionNumber: number;
  status: string;
  contentHash: string;
  hashVerified: boolean;
  /** generated | imported */
  origin: string;
  contentJson: string;
  evidence: WrEvidence;
  issues: WrIssue[];
  issueCounts: Record<string, number>;
  relevance: WrRelevanceReport | null;
  previews: WrEditPreview[];
  ruleClassNote: string;
  /** The platform Model Answer rulebook gate (the same detectors the stored Model Answers use) run on this version's model answer. */
  engineCheck: { ran: boolean; validatorVersion: string | null; rulebookVersion: string | null; rulePack: string | null; findings: number; note: string };
  /** The recorded human decisions on blind-relevance disagreements. A major disagreement with no decision shows as a medium finding in `issues`. */
  relevanceDecisions?: WrRelevanceDecision[] | null;
  /** Findings with one exact wording that "Apply this correction" saves as a new draft version. Absent from older servers. */
  corrections?: WrCorrection[] | null;
}

/** One exact correction: the named model-answer sentences before and after. */
export interface WrCorrection {
  id: string;
  ruleId: string;
  label: string;
  edits: Array<{ sentenceId: string; before: string; after: string }>;
}

/** The parts of an asset's content JSON the studio draws. Parsed on the client from `WrAnalysis.contentJson`; every field may be missing. */
export interface WrContent {
  letterType?: string;
  profession?: string;
  setting?: string;
  origin?: string;
  recipient?: { name?: string; role?: string; knowsPatient?: boolean; address?: string[] };
  task?: { instruction?: string; writerRole?: string; todayDate?: string; purpose?: string; expectedAction?: string };
  /** `kind: 'heading'` marks a section heading (layout, not a patient fact: no relevance label, never cited). A line without a kind is a fact. */
  caseNotes?: Array<{ n: number; text: string; relevance?: string; kind?: string }>;
  factSkeleton?: {
    patient?: { title?: string | null; name?: string | null; dateOfBirth?: string | null; age?: number | string | null; sex?: string | null };
    writer?: { role?: string | null };
    writerRole?: string | null;
  };
  modelAnswer?: {
    date?: string;
    recipientBlock?: string[];
    salutation?: string;
    reLine?: string;
    closing?: string;
    signOff?: string;
    sentences?: Array<{ id: string; paragraphRole: string; paragraph?: number; text: string; sourceRefs?: number[] }>;
  };
  /** How a generated version was made. `rules` = the rulebook rules its grounded prompts carried (absent on versions made before 2 Dec 2026 and on imports). */
  _generation?: { rules?: { rulebookVersion?: string; count?: number; ids?: string[] } | null; promptLayout?: string | null } | null;
}

export interface WrImportExtraction {
  id: string;
  status: string;
  fileName: string;
  format: string;
  lines: Array<{ n: number; text: string; relevance: string; flags: string[] }>;
  warnings: string[];
  injectionSignals: string[];
  removedBookletLines: Array<{ line: string; family: string; reason: string }>;
  paperScan: boolean;
  textLength: number;
  textHash: string;
  assetId: string | null;
  createdAt: string;
}

export interface WrImportConfirm {
  profession: string;
  letterType: string;
  setting?: string;
  title?: string;
  recipientName?: string;
  recipientRole?: string;
  knowsPatient?: boolean;
  recipientAddress?: string[];
  taskInstruction: string;
  writerRole?: string;
  todayDate?: string;
  purpose?: string;
  lines: Array<{ text: string; relevance: string }>;
  confirmed: boolean;
}

export type WrConfidenceLevel = 'high' | 'medium' | 'low';

export interface WrLetterTypeGuess {
  code: string;
  label: string;
  /** 0 to 1. */
  confidence: number;
  level: WrConfidenceLevel;
  reasons: string[];
  alternatives: Array<{ code: string; label: string; score: number }>;
  /** rules = the free text check; model = a model check confirmed it. Absent on older tests (rules). */
  source?: WrDetectionSource;
}

export type WrDetectionSource = 'rules' | 'model';

export interface WrProfessionGuess {
  value: string | null;
  confidence: number;
  level: WrConfidenceLevel | 'none';
  reasons: string[];
  /** rules = the free text check; model = a model check confirmed it. Absent on older tests (rules). */
  source?: WrDetectionSource;
}

/** What the platform infers from the task, the case notes and the letter. Always editable: it is a suggestion, never a decision. */
export interface WrDetection {
  letterType: WrLetterTypeGuess;
  profession: WrProfessionGuess;
  hasTask: boolean;
  hasCaseNotes: boolean;
  /** full = the platform grader and rulebook, against case notes. letter_only = no case notes, so language, organisation and genre only. */
  mode: WrAssessMode;
}

export type WrAssessMode = 'full' | 'letter_only';

/** Why a page read ended as it did. A read that kept no words is a FAILED read with one of these reasons, never a read of nothing. */
export type WrReadReason =
  | 'ok'
  | 'typed_page'
  | 'blank'
  | 'all_text_excluded_as_printed'
  | 'unreadable'
  | 'rotated_or_cropped'
  | 'provider_error';

/** A place in a page's text the reader could not settle: an unread word ([?]) or struck-through text. start and length are character positions in the page text. */
export interface WrUncertainSpan {
  line: number;
  start: number;
  length: number;
  text: string;
}

export interface WrReadPage {
  page: number;
  text: string;
  /** vision = a handwriting read of a photo, ocr = a printed-text read, the others are read straight from the file. */
  source: 'vision' | 'ocr' | 'pdf_text' | 'docx' | 'text';
  legibility: 'good' | 'fair' | 'poor' | null;
  warnings: string[];
  reason: WrReadReason;
  reasonText: string;
  words: number;
  /** typed = a typed or printed page whose text was kept; handwritten = a handwriting read; null when the reader could not tell. */
  kind: 'typed' | 'handwritten' | null;
  uncertain: WrUncertainSpan[] | null;
  /** The hash and size of the uploaded file. The file itself is never stored. */
  sha256: string | null;
  bytes: number;
  /** What this page's reader calls cost (the ledger's per-page rate). */
  estimatedCostUsd: number;
  readerCalls: number;
  /** The second reader ran for this page. */
  fallbackRan: boolean;
  /** The first reader kept nothing and a second reader can be tried (one more paid read, only on a click). */
  fallbackAvailable: boolean;
  fallbackEstimateUsd: number;
  /** Free page checks of a handwritten page ("possible skipped lines", "possible truncated line"), or null. */
  completeness?: string[] | null;
  /** The page number printed on the booklet page, when the reader saw one. */
  printedPage?: number | null;
}

/** One uploaded file, read. A photo is one page; a PDF is one entry per page. Case-note files also come back split into task and note lines. */
export interface WrReadFile {
  fileName: string;
  format: 'image' | 'pdf' | 'docx' | 'text';
  kind: 'letter' | 'notes';
  pages: WrReadPage[];
  /** The pages joined in order, after printed answer-booklet lines were removed. */
  text: string;
  removedBookletLines: Array<{ line: string; family: string; reason: string }>;
  warnings: string[];
  injectionSignals: string[];
  split: { taskText: string; noteLines: string[] } | null;
  /** The file's outcome: a file whose pages kept no words carries the first failed page's reason, never ok. */
  reason: WrReadReason;
  reasonText: string;
  words: number;
  sha256: string | null;
  bytes: number;
  estimatedCostUsd: number;
  fallbackAvailable: boolean;
  fallbackEstimateUsd: number;
  draftId: string | null;
}

/** Where the letter text came from, kept so the report can show the OCR text next to the corrected text. */
export interface WrAssessSource {
  files: string[];
  pages: number;
  /** The text exactly as read from the pages, before any correction. */
  ocrText?: string | null;
  ocrEdited: boolean;
}

/** What is kept about one page that was read for a letter. The page image is never sent with the assessment or stored. */
export interface WrAssessPageMeta {
  page: number;
  fileName?: string | null;
  sha256?: string | null;
  bytes: number;
  /** vision | ocr | pdf_text | docx | text | typed (typed by the administrator). */
  source?: string | null;
  reason?: string | null;
  words: number;
  uncertainCount: number;
  costUsd: number;
  /** The administrator changed the text after it was read. */
  edited: boolean;
}

/** Assess a candidate letter (admin letter test): the platform's own grader on a pasted or uploaded letter. Saves nothing about any candidate.
 *  Leave letterType or profession as 'auto' to let the platform infer it. Leave the case notes empty for a letter-only assessment. */
export interface WrAssessInput {
  profession: string;
  letterType: string;
  taskText: string;
  caseNotes: string;
  letterText: string;
  todayDate?: string | null;
  label?: string | null;
  source?: WrAssessSource | null;
  /** The letter text came from a page read; transcriptConfirmed = "I have checked the transcript against the pages" was ticked (required then). */
  transcribed?: boolean;
  transcriptConfirmed?: boolean;
  pageReads?: WrAssessPageMeta[] | null;
  /** The id of this assessment draft, made in the browser and sent with each page read, so the ledger ties the reads to the assessment. */
  draftId?: string | null;
  /** A platform Writing task: its stored task and case notes are used (the pasted ones are ignored). Its Model Answer is never loaded. */
  linkedTaskId?: string | null;
  linkedTaskTitle?: string | null;
  linkedTaskCode?: string | null;
  writerRole?: string | null;
  /** The answer to "This will cost about $X. Continue?" (asked only above the confirmation limit). */
  confirmSpend?: boolean;
}

/** What one test was estimated to cost before the click, and what it cost. actualUsd is null when the cost could not be tied to the run. */
export interface WrAssessCost {
  estimateUsd: number;
  estimateBasis: string | null;
  actualUsd: number | null;
  actualBasis: string | null;
  pageReadsUsd: number;
  ledgerEntryIds: string[] | null;
}

export interface WrAssessEstimate {
  usd: number;
  /** Where the figure comes from: the average of recent ledger entries, or a setting. */
  basis: string;
  samples: number;
}

/** The estimated cost of each paid click of the letter test, shown before the click. */
export interface WrAssessEstimates {
  readPage: WrAssessEstimate;
  letterOnly: WrAssessEstimate;
  full: WrAssessEstimate;
  /** True when a failed first read offers "Try the second reader" instead of running it automatically. */
  secondReaderAsksFirst: boolean;
  confirmAboveUsd: number;
  /** Letters under this many words are refused: nothing is assessed or charged. */
  minWords: number;
  /** The professions the page offers (Tunables: Professions a letter may be assessed for). Absent on an older server. */
  professions?: string[] | null;
}

/** One platform Writing task offered by "Use a platform task". No task text, case notes or Model Answer is returned. */
export interface WrAssessTask {
  id: string;
  code: string | null;
  title: string;
  profession: string;
  letterType: string;
  status: string;
}

/** What kind of point a finding is. Only an error is a fault of the candidate's letter. */
export type WrFindingClassification = 'error' | 'house_style' | 'acceptable_alternative' | 'verify_transcription';

export interface WrAssessRow {
  id: string;
  /** queued | running | completed | failed */
  status: string;
  mode: WrAssessMode;
  label: string | null;
  profession: string;
  letterType: string;
  score: number | null;
  grade: string | null;
  error: string | null;
  createdAt: string;
}

export interface WrAssessCriterion {
  code: string;
  label: string;
  score: number;
  maxScore: number;
  strength: string;
  limitation: string;
  improvement: string;
}

export interface WrAssessFinding {
  criterion: string;
  severity: string;
  category: string;
  quote: string | null;
  message: string;
  correction: string | null;
  ruleSource: string | null;
  origin: string;
  startOffset: number | null;
  endOffset: number | null;
  isGroupedDuplicate: boolean;
  /** Absent on a test stored before 2 Dec 2026 (read it as an error). */
  classification?: WrFindingClassification;
  /** The rulebook row the finding rests on (for example OWN-W-021, WA-06), or "criterion:<name>". */
  ruleId?: string | null;
  note?: string | null;
  /** The case-note line this finding changes (for example case-note-line:3), when the coverage check linked it. */
  sourceReference?: string | null;
}

export interface WrAssessFact {
  classification: string;
  factText: string;
  sourceReference: string;
  candidateStatus: string;
  candidateExcerpt: string | null;
  explanation: string | null;
}

export interface WrAssessResult {
  assessedAt: string;
  profession: string;
  letterType: string;
  criteria: WrAssessCriterion[];
  rawTotal: number;
  rawMax: number;
  estimatedScaledScore: number;
  gradeLetter: string;
  meetsPassAnchor: boolean;
  /** reviewed | skipped | unavailable | not_run */
  reviewStatus: string;
  reviewNote: string;
  findings: WrAssessFinding[];
  facts: WrAssessFact[];
  priorities: string[];
  strengths: string[];
  words: { totalWords: number; bodyWords: number; guideMin: number; guideMax: number; bodyWithinGuide: boolean; convention: string };
  versions: {
    gradingModel: string;
    reviewProvider: string | null;
    reviewModel: string | null;
    reviewerVersion: string | null;
    rulebookVersion: string;
    rulebookRulesApplied: number;
    rulePackVersion: string;
    canonVersion: string | null;
    method: string;
    houseStyleVersion?: string | null;
    ruleProvenanceVersion?: string | null;
    /** The rulebook rule ids the grading prompt carried. Absent on tests stored before 5 Dec 2026. */
    ruleIds?: string[] | null;
    /** The provider code that served the grade. Absent on older tests. */
    gradingProvider?: string | null;
  };
  notes: string[];
  /** The primary grade and its findings before the secondary reviewer. Absent on older tests. */
  primary?: { scores: number[]; rawTotal: number; estimatedScaledScore: number; findings: WrAssessFinding[] } | null;
  /** The provider cost of this run's AI usage rows, when they could be tied to the run. */
  actualCostUsd?: number | null;
  usageRowsCounted?: number;
  transcribed?: boolean;
}

/** One of the six OET criteria in a letter-only assessment. Without the case notes some cannot be judged. */
export interface WrLetterOnlyCriterion {
  code: string;
  label: string;
  /** assessed = judged from the letter alone. provisional = judged from the letter alone but depends on the task, so treat it as an estimate. unavailable = cannot be judged without the case notes. */
  status: 'assessed' | 'provisional' | 'unavailable';
  /** A quality level for a criterion that could be judged from the letter. It is NOT an OET score; null when the criterion is not assessed. */
  level: 'strong' | 'secure' | 'developing' | 'weak' | null;
  /** Always null in a letter-only assessment: no OET score is given without the case notes. */
  score: number | null;
  maxScore: number;
  strength: string;
  limitation: string;
  improvement: string;
  /** Why it is provisional or unavailable. */
  note: string;
}

export interface WrLetterOnlyFinding {
  category: string;
  severity: string;
  quote: string | null;
  correction: string | null;
  why: string;
  /** The next four are absent on a test stored before 2 Dec 2026 (read it as an error with no rule). */
  criterion?: string;
  ruleId?: string;
  classification?: WrFindingClassification;
  note?: string | null;
}

export interface WrLetterOnlyResult {
  assessedAt: string;
  profession: string;
  letterType: string;
  detection: WrLetterTypeGuess | null;
  /** The purpose the letter appears to serve, as far as the letter itself shows. */
  identifiedPurpose: string;
  criteria: WrLetterOnlyCriterion[];
  /** The sum over the criteria that were judged. Never a /500 score. Null when nothing could be judged. */
  assessedSubtotal: { score: number; max: number; criteria: number } | null;
  /** Plain statement of why there is no overall Writing Assessment Score. */
  scoreStatement: string;
  findings: WrLetterOnlyFinding[];
  /** info = an information-only row (the length of the body): never shown as a fault. */
  layout: Array<{ check: string; ok: boolean; detail: string; info?: boolean }>;
  organisation: string[];
  genre: string[];
  words: { totalWords: number; bodyWords: number; guideMin: number; guideMax: number; bodyWithinGuide: boolean; convention: string };
  model: { provider: string; model: string; costUsd: number; ledgerEntryIds: string[] };
  notes: string[];
  /** Kept so a stored test can be audited without another model call. Absent on older tests. */
  rawReply?: string | null;
  promptVersion?: string | null;
  houseStyleVersion?: string | null;
  rulebookVersion?: string | null;
  transcribed?: boolean;
  /** The rulebook rules the rating call was grounded in: the profession's rules for this letter type plus the rules for all letter types. Absent on older tests. */
  ruleIds?: string[] | null;
}

/** One provider on the route a full assessment ran on, in the saved order. `model` is set only for the provider that served the step. */
export interface WrAssessRouteRow {
  step: string;
  order: number;
  provider: string;
  /** api_credit | cash | subscription | unverified, or a short text for a provider that was not on the route as read. */
  funding: string;
  outcome: string;
  model?: string | null;
}

export interface WrAssessView {
  id: string;
  status: string;
  mode: WrAssessMode;
  label: string | null;
  input: WrAssessInput;
  /** Set for a full assessment (case notes given). */
  result: WrAssessResult | null;
  /** Set for a letter-only assessment (no case notes). */
  letterOnly: WrLetterOnlyResult | null;
  detection: WrDetection | null;
  error: string | null;
  createdBy: string;
  createdAt: string;
  updatedAt: string;
  /** The estimate shown before the run and the actual cost after it. Absent on a test stored before costs were recorded. */
  cost?: WrAssessCost | null;
  /** The providers the run was limited to, with the funding read for each and what served each step. Absent on a letter-only test and on a test stored before 7 Dec 2026. */
  route?: WrAssessRouteRow[] | null;
}

export type WrAssessFormat = 'pdf' | 'docx' | 'json';

export interface WrExample {
  id: string;
  /** proposed | approved | retired */
  status: string;
  profession: string;
  letterType: string;
  ruleIds: string[];
  before: string;
  after: string;
  note: string | null;
  promotionNote: string | null;
  sourceVersionId: string | null;
  createdBy: string;
  createdAt: string;
  updatedAt: string;
}

export interface WrRevalidationRow {
  modelAnswerId: string;
  scenarioId: string;
  title: string;
  profession: string;
  letterType: string;
  status: string;
  candidateVisible: boolean;
  storedBodyWordCount: number | null;
  legacyBodyWords: number;
  conventionBodyWords: number;
  differenceFromLegacy: number;
  /** ok | below_band | above_band | no_text */
  flag: string;
  validatedAt: string | null;
  validatorVersion: string | null;
}

export interface WrRevalidationReport {
  ranAt: string;
  convention: string;
  min: number;
  max: number;
  scope: string;
  total: number;
  withinBand: number;
  belowBand: number;
  aboveBand: number;
  noText: number;
  differentFromStored: number;
  truncated: boolean;
  skip: number;
  take: number;
  rows: WrRevalidationRow[];
  note: string;
}

export interface WrWebsiteExport {
  versionId: string;
  versionNumber: number;
  contentHash: string;
  /** The exact shape of the website's WritingTaskImportJson. */
  importJson: Record<string, unknown>;
  companion: { caseNoteLines: string[]; modelAnswerLetterText: string | null; bodyWords: number | null };
  notes: string[];
}

export interface WrFidelityReport {
  versionId: string;
  allMatch: boolean;
  checks: Array<{ format: string; match: boolean; detail: string }>;
}

export type WrExportFormat = 'pdf' | 'docx' | 'json' | 'markdown';

/** One editorial flag the website raised on the task's Model Answer: it needs a written disposition before a sign-off can be recorded. */
export interface WrPublishFlag {
  key: string;
  code: string;
  message: string;
  quote: string | null;
}

/** The website's editorial sign-off of the prepared task's Model Answer, as the publish card needs it. */
export interface WrSignOffView {
  /** The website setting `writing.model_answer_signoff_required`. */
  required: boolean;
  /** The Command Centre setting `aicc.wr.signoff_from_factory`. */
  fromFactoryEnabled: boolean;
  state: string;
  allowsPublishing: boolean;
  readerRelationship: string;
  readerEvidence: string;
  suggestedRelationship: string;
  suggestedFunction: string;
  approver: string | null;
  reviewer: string | null;
  canRecord: boolean;
  refusal: string | null;
  flags: WrPublishFlag[];
}

export interface WrPublishTarget {
  kind: string;
  ref: string;
  label: string;
  whereUsed: string;
}

/** What publishing this version as a learner Writing Task would do, and what is still in the way. Free to read: it calls no model and changes nothing. */
export interface WrPublishPlan {
  versionId: string;
  versionStatus: string;
  /** Reasons the version cannot become a task yet (empty when it can). */
  prepareProblems: string[];
  scenarioId: string | null;
  internalCode: string | null;
  /** draft | published | archived | missing, once the task exists. */
  taskStatus: string | null;
  title: string;
  profession: string;
  letterType: string;
  letterTypeLabel: string;
  factoryNoteLines: number;
  taskNoteLines: number;
  simulationModes: string;
  paperPractice: boolean;
  computerPractice: boolean;
  modelAnswerStatus: string | null;
  modelAnswerVisible: boolean;
  modelAnswerHold: string | null;
  modelAnswerWords: number | null;
  instructionCarried: boolean;
  signOff: WrSignOffView | null;
  publishBlockers: string[];
  warnings: string[];
  targets: WrPublishTarget[];
  note: string;
  /** Owner handoff, 19 Dec 2026: intended modes, Computer/Paper availability and the candidate stimulus sheet. */
  intendedModes?: string;
  computerAvailable?: boolean;
  paperAvailable?: boolean;
  paperEligibleProfession?: boolean;
  stimulusPdfPages?: number;
  stimulusPdfReady?: boolean;
  stimulusPdfProblem?: string | null;
  stimulusPdfAttached?: boolean;
  modesNote?: string;
}

// Writing Factory release path (owner handoff, 19 Dec 2026)

export interface WrReleaseSelection { assetId: string; versionId?: string | null }
export interface WrReleaseBlocker { code: string; message: string; nextAction: string }
export interface WrReleaseFinding {
  severity: string;
  category: string;
  anchor: string;
  explanation: string;
  suggestedFix: string | null;
  wordingSuggestion: boolean;
  materialBlocker: boolean;
}
export interface WrFindingsSummary { open: number; critical: number; high: number; medium: number; low: number; materialBlockers: number; wordingSuggestions: number }
/** One Writing Factory task reconciled by stable asset id and exact version, with its exact blockers and next action. */
export interface WrReleaseItem {
  assetId: string;
  title: string;
  profession: string;
  letterType: string;
  letterTypeLabel: string;
  versionId: string;
  versionNumber: number;
  versionStatus: string;
  contentHash: string;
  hashVerified: boolean;
  isCurrentVersion: boolean;
  isPublished: boolean;
  publishedVersionId: string | null;
  /** published | eligible | held */
  stage: string;
  eligible: boolean;
  blockers: WrReleaseBlocker[];
  nextAction: string | null;
  warnings: string[];
  findings: WrFindingsSummary;
  materialBlockers: WrReleaseFinding[];
  wordingSuggestions: WrReleaseFinding[];
  reviewCompleted: boolean;
  reviewDegraded: boolean;
  reviewResult: string | null;
  reviewRunStatus: string | null;
  signOffState: string;
  signOffRequired: boolean;
  signOffAllowed: boolean;
  editorialFlagCount: number;
  readerRelationship: string;
  suggestedRelationship: string;
  suggestedFunction: string;
  signOffAutoAllowed: boolean;
  signOffRefusal: string | null;
  intendedModes: string;
  computerAvailable: boolean;
  paperAvailable: boolean;
  paperEligibleProfession: boolean;
  modesNote: string;
  stimulusPdfPages: number;
  stimulusPdfReady: boolean;
  stimulusPdfProblem: string | null;
  stimulusPdfAttached: boolean;
  scenarioId: string | null;
  internalCode: string | null;
  taskStatus: string | null;
  factoryNoteLines: number;
  taskNoteLines: number;
  modelAnswerStatus: string | null;
  modelAnswerVisible: boolean;
  modelAnswerWords: number | null;
  spentUsd: number;
  updatedAt: string;
}
export interface WrReleaseCount { profession: string; letterType: string; total: number; eligible: number; held: number; published: number }
export interface WrReleasePreview {
  generatedAt: string;
  items: WrReleaseItem[];
  counts: WrReleaseCount[];
  total: number;
  eligible: number;
  held: number;
  published: number;
  note: string;
}
export interface WrReleasePublishItem {
  assetId: string;
  versionId: string;
  title: string;
  profession: string;
  letterType: string;
  ok: boolean;
  alreadyPublished: boolean;
  status: string;
  scenarioId: string | null;
  message: string;
  blockers: WrReleaseBlocker[];
}
export interface WrReleasePublishResult {
  results: WrReleasePublishItem[];
  published: number;
  alreadyPublished: number;
  held: number;
  failed: number;
  inventory: WrReleasePreview;
  message: string | null;
}

export interface WrSignOffBody {
  recipientRelationship: string;
  functionalType: string;
  /** One written sentence per editorial flag key. */
  flagDispositions: Record<string, string>;
  note?: string;
  confirmed: boolean;
}

/** A paid generation or edit can take minutes and has no idempotency key of its own: never retry it, and wait long enough. */
const LONG = { maxRetries: 0, timeoutMs: 290_000 } as const;

const jsonPost = <T>(path: string, body: unknown, options: { maxRetries?: number; timeoutMs?: number } = { maxRetries: 0 }) =>
  apiRequest<T>(path, { method: 'POST', body: JSON.stringify(body ?? {}) }, options);

export const aiccWritingApi = {
  readiness: () => apiClient.get<WrReadiness>(`${w}/readiness`),
  assets: (params: { status?: string; search?: string; take?: number } = {}) => apiClient.get<{ items: WrAssetRow[] }>(`${w}/assets${q(params)}`),
  analysis: (versionId: string) => apiClient.get<WrAnalysis>(`${w}/versions/${enc(versionId)}/analysis`),
  /** Records a person's decision on one blind-relevance disagreement line (audited). It changes no label and no content; the fresh analysis comes back. */
  relevanceDecision: (versionId: string, body: { line: number; decision: 'keep_author' | 'accept_reviewer'; note?: string }) =>
    jsonPost<WrAnalysis>(`${w}/versions/${enc(versionId)}/relevance-decisions`, body, { maxRetries: 0, timeoutMs: 60_000 }),
  websiteJson: (versionId: string) => apiClient.get<WrWebsiteExport>(`${w}/versions/${enc(versionId)}/website-json`),
  /** The self-service publication plan of one version (the learner task made from it, what carried across, the website's gates, the sign-off). Free: reads only. */
  publishPlan: (versionId: string) => apiClient.get<WrPublishPlan>(`${w}/versions/${enc(versionId)}/publish-plan`),
  /** Creates the DRAFT learner task (task, instructions, structured case notes, Model Answer) through the website's own services. Super Admin; idempotent; calls no model. */
  prepareTask: (versionId: string) => jsonPost<WrPublishPlan>(`${w}/versions/${enc(versionId)}/prepare-task`, {}, { maxRetries: 0, timeoutMs: 120_000 }),
  /** Records the website's editorial sign-off from this version's own evidence, only with `confirmed: true`. Super Admin; audited. */
  recordSignOff: (versionId: string, body: WrSignOffBody) =>
    jsonPost<WrPublishPlan>(`${w}/versions/${enc(versionId)}/record-signoff`, body, { maxRetries: 0, timeoutMs: 60_000 }),
  revalidate: (params: { scope?: string; profession?: string; flag?: string; skip?: number; take?: number } = {}) =>
    apiClient.get<WrRevalidationReport>(`${w}/revalidate-existing${q(params)}`),

  // Writing Factory release path (owner handoff, 19 Dec 2026): exact preview then one confirmed publish, single or batch.
  releaseInventory: () => apiClient.get<WrReleasePreview>(`${w}/release/inventory`),
  releasePreview: (items: WrReleaseSelection[]) =>
    jsonPost<WrReleasePreview>(`${w}/release/preview`, { items }, { maxRetries: 0, timeoutMs: 60_000 }),
  releasePublish: (items: WrReleaseSelection[], confirmed: boolean) =>
    jsonPost<WrReleasePublishResult>(`${w}/release/publish`, { items, confirmed }, { maxRetries: 0, timeoutMs: 240_000 }),

  estimate: (body: WrGenerateRequest) => jsonPost<WrEstimate>(`${w}/generate/estimate`, body, { maxRetries: 0, timeoutMs: 60_000 }),
  generate: (body: WrGenerateRequest) => jsonPost<WrGenerateResult>(`${w}/generate`, body, { maxRetries: 0, timeoutMs: 120_000 }),
  /** One click: creates the job(s) and asks the ai-worker to run them. Refused with the exact reason when the factory is not set up (nothing is created). */
  generateNow: (body: WrGenerateRequest) => jsonPost<WrGenerateNowResult>(`${w}/generate-now`, body, { maxRetries: 0, timeoutMs: 120_000 }),
  job: (jobId: string) => apiClient.get<AccJobDetail>(`${base}/jobs/${enc(jobId)}`),
  // A run is requested and performed by the ai-worker; these wait (polling) until the job stops running.
  runJob: async (jobId: string) => aiCommandCentreApi.waitForJob(jobId, await jsonPost<AccJobDetail>(`${base}/jobs/${enc(jobId)}/run`, {})),
  resumeJob: async (jobId: string) => aiCommandCentreApi.waitForJob(jobId, await jsonPost<AccJobDetail>(`${base}/jobs/${enc(jobId)}/resume`, {})),
  cancelJob: (jobId: string) => jsonPost<AccJobDetail>(`${base}/jobs/${enc(jobId)}/cancel`, {}),

  importText: (text: string, paperScan: boolean) => jsonPost<WrImportExtraction>(`${w}/import/text`, { text, paperScan }, { maxRetries: 0, timeoutMs: 60_000 }),
  importFile: (file: File, paperScan: boolean) => {
    const form = new FormData();
    form.append('file', file, file.name);
    form.append('paperScan', paperScan ? 'true' : 'false');
    // `json: false` is load-bearing: the default Content-Type: application/json would overwrite the multipart boundary.
    return apiRequest<WrImportExtraction>(`${w}/import/file`, { method: 'POST', body: form }, { json: false, timeoutMs: 120_000, maxRetries: 0 });
  },
  importExtraction: (id: string) => apiClient.get<WrImportExtraction>(`${w}/import/${enc(id)}`),
  confirmImport: (id: string, body: WrImportConfirm) => jsonPost<AccAssetDetail>(`${w}/import/${enc(id)}/confirm`, body, { maxRetries: 0, timeoutMs: 60_000 }),

  /** Reads ONE uploaded file (a photo, a PDF, a Word file or text) for the letter uploader. Call it once per file, in page order.
   *  allowFallback = "Try the second reader" (one more paid read, straight to the second reader); draftId ties the read's ledger row to the assessment. */
  readPage: (file: File, kind: 'letter' | 'notes', paperScan: boolean, opts: { allowFallback?: boolean; draftId?: string } = {}) => {
    const form = new FormData();
    form.append('file', file, file.name);
    form.append('kind', kind);
    form.append('paperScan', paperScan ? 'true' : 'false');
    if (opts.allowFallback) form.append('allowFallback', 'true');
    if (opts.draftId) form.append('draftId', opts.draftId);
    // `json: false` is load-bearing: the default Content-Type: application/json would overwrite the multipart boundary. A handwriting read can take a minute.
    return apiRequest<WrReadFile>(`${w}/assess/read-page`, { method: 'POST', body: form }, { json: false, timeoutMs: 280_000, maxRetries: 0 });
  },
  /** Suggests the letter type and profession from the text. Free: no model call, nothing stored. */
  detect: (body: { taskText?: string; caseNotes?: string; letterText?: string }) =>
    jsonPost<WrDetection>(`${w}/assess/detect`, body, { maxRetries: 0, timeoutMs: 30_000 }),
  assessStart: (body: WrAssessInput) => jsonPost<WrAssessRow>(`${w}/assess`, body, { maxRetries: 0, timeoutMs: 60_000 }),
  /** What a page read, a letter-only assessment and a full assessment are estimated to cost, shown before each paid click. Free: reads the ledger only. */
  assessEstimates: () => apiClient.get<WrAssessEstimates>(`${w}/assess/estimates`),
  /** "Use a platform task": up to ten Writing tasks by id, task code or part of the title. Free. */
  assessTaskSearch: (query: string) => apiClient.get<{ items: WrAssessTask[] }>(`${w}/assess/tasks${q({ query })}`),
  assessList: () => apiClient.get<{ items: WrAssessRow[] }>(`${w}/assess${q({ take: 30 })}`),
  assessGet: (id: string) => apiClient.get<WrAssessView>(`${w}/assess/${enc(id)}`),
  assessReport: (id: string, format: WrAssessFormat) => fetchAuthorizedBlob(`${w}/assess/${enc(id)}/report${q({ format })}`),
  assessDelete: (id: string) => apiRequest<void>(`${w}/assess/${enc(id)}`, { method: 'DELETE' }, { maxRetries: 0 }),

  editPreview: (versionId: string, instruction: string) => jsonPost<WrEditPreview>(`${w}/edit-preview`, { versionId, instruction }, LONG),
  editApply: (versionId: string, previewId: string) => jsonPost<WrEditApplyResult>(`${w}/edit-apply`, { versionId, previewId, confirmed: true }, { maxRetries: 0, timeoutMs: 60_000 }),
  /** Saves one exact correction from the analysis as a new draft version. Free (no model call); the earlier version is untouched. */
  applyCorrection: (versionId: string, correctionId: string) =>
    jsonPost<WrEditApplyResult>(`${w}/versions/${enc(versionId)}/apply-correction`, { correctionId }, { maxRetries: 0, timeoutMs: 60_000 }),

  examples: (params: { profession?: string; letterType?: string; status?: string; take?: number } = {}) =>
    apiClient.get<{ items: WrExample[] }>(`${w}/examples${q(params)}`),
  saveExample: (body: {
    profession: string;
    letterType: string;
    ruleIds: string[];
    before: string;
    after: string;
    note?: string;
    sourceVersionId?: string;
  }) => jsonPost<WrExample>(`${w}/examples`, body),
  approveExample: (id: string) => jsonPost<WrExample>(`${w}/examples/${enc(id)}/approve`, {}),
  retireExample: (id: string, reason: string) => jsonPost<WrExample>(`${w}/examples/${enc(id)}/retire`, { reason }),
  promotionNote: (id: string, note: string) => jsonPost<WrExample>(`${w}/examples/${enc(id)}/promotion-note`, { note }),

  /** Renders an approved version in one format through the shared export layer (the response is a file). */
  // reviewCopy: an unapproved draft, exported marked DRAFT - NOT APPROVED (never the clean file); the server refuses it for any other status rule it enforces.
  exportFile: (versionId: string, format: WrExportFormat, reviewCopy = false) =>
    fetchAuthorizedBlob(`${base}/export/${enc(versionId)}${q({ format, reviewCopy: reviewCopy ? 'true' : undefined })}`),
  /** A POST under the editor tier (the shared route records its result and renders every format on the server): a GET returns 405. */
  exportFidelity: (versionId: string) => jsonPost<WrFidelityReport>(`${base}/export/${enc(versionId)}/fidelity`, {}, { maxRetries: 0, timeoutMs: 120_000 }),
};

/** Reads the content JSON of an analysed version for drawing. Never throws: a broken content shows as empty. */
export function parseWrContent(contentJson: string): WrContent {
  try {
    const parsed: unknown = JSON.parse(contentJson);
    return parsed && typeof parsed === 'object' ? (parsed as WrContent) : {};
  } catch {
    return {};
  }
}
