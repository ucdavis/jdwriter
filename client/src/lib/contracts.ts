/**
 * Wire types for every endpoint in docs/API-CONTRACT.md.
 *
 * Kept in one file and imported by both the query hooks and the MSW handlers, so a
 * mock that drifts from the contract fails to compile rather than passing quietly.
 *
 * Three shapes here deliberately DIVERGE from that document because the POC's UI
 * cannot be driven by what it specifies. Each is marked CONTRACT GAP with the reason;
 * they are reported upward rather than silently absorbed.
 */

// ---------------------------------------------------------------- shared

export type ClassMatch = SiteInfo & {
  confidence: number;
  rationale: string;
  slug: string;
  title: string;
  ucJobCode: string;
};

export type KeyResponsibility = {
  duties: string[];
  functionName: string;
  pctTime: number;
};

export type JobEnvelope = {
  conditionsOfEmployment: string[];
  education: string[];
  keyResponsibilities: KeyResponsibility[];
  minQualifications: string[];
  outOfEnvelope: string[];
  physicalRequirements: string[];
  prefQualifications: string[];
  requiredCertifications: string[];
  scopeStatement: string;
  summary: string;
  workEnvironment: string[];
  workExperience: string[];
};

/** A value observed across a class's corpus, with how much of it agreed. */
export type Distribution = {
  agreement: number;
  consensus: string | null;
};

export type ClassStandard = {
  customScope: string;
  education: string[];
  flsa: string;
  genericScope: string;
  grade: string;
  keyResponsibilities: string[];
  ksa: string[];
  licenses: string[];
  longTitle: string;
  persProg: string;
  specialConditions: string[];
  union: string;
};

// ---------------------------------------------------------------- reads

/** A class's version at another site — Health Center (HC), Student Health Center (SHS) — or its regular one. */
export type SiteTwin = {
  /** The twin's site, or null for the regular class. */
  site: string | null;
  /** The twin's class in JDWriter, when it has one. */
  slug: string | null;
  title: string;
  ucJobCode: string;
};

/** Site labelling, carried by every class and suggestion. */
export type SiteInfo = {
  /** The site this class is only for ("Health Center", "Student Health Center"), or null. */
  site?: string | null;
  siteTwins?: SiteTwin[];
};

export type ClassListItem = {
  bargainingUnit?: string;
  corpusSize?: number;
  family?: string;
  grade?: string;
  /** False for an in-use UC Davis title with no ingested profile yet. */
  ready: boolean;
  /** The site this class is only for, or null. */
  site?: string | null;
  slug: string;
  title: string;
  ucJobCode: string;
};

export type ClassListResponse = { classes: ClassListItem[] };

export type EnvelopeSource = 'claude' | 'deterministic' | 'manual' | 'standard';

/** Curation statistics for one ingested class — the analyst index. */
export type ClassSummary = {
  /** Zero means consolidation has not run for this class. */
  consolidatedFunctions: number;
  corpusSize: number;
  /** Null when no backwards-coverage report exists — distinct from 0% coverage. */
  coverageN: number | null;
  ctJobFamily: string;
  ctJobFunction: string;
  /** Reported as stored. Anything but 100 is the signal that a class needs attention. */
  envelopePctTotal: number;
  envelopeResponsibilities: number;
  envelopeSource: EnvelopeSource | null;
  grade: string | null;
  hasEnvelope: boolean;
  /** Minimum qualifications: consolidated when present, else raw. */
  ksas: number;
  meanCoverage: number | null;
  personnelProgram: string;
  /** Responsibility categories: consolidated when present, else raw functions. */
  responsibilities: number;
  slug: string;
  standardLinked: boolean;
  title: string;
  ucJobCode: string;
  /** Share of JDs at 90% coverage or better, 0..1. */
  wellCoveredPct: number | null;
};

export type ClassSummaryResponse = { classes: ClassSummary[] };

/** A department template, as the build names it: its envelope stands in for the class's. */
export type DepartmentTemplateInfo = { id: number; jdCount: number; label: string; unitName: string };

export type ClassProfileResponse = SiteInfo & {
  /** The bargaining unit to show: the title's union suffix (SV, CX…), else the corpus consensus. */
  bargainingUnit?: string | null;
  /**
   * Why this class's positions can't supervise — not a supervisor or manager class, or union-
   * represented — or null when they can.
   */
  cannotSupervise?: string | null;
  corpusSize: number;
  ctJobFamily: string;
  ctJobFunction: string;
  /** How much an author may reasonably add, in percent: 30 for senior and supervisory classes, else 10. */
  customizationTarget?: number;
  /** Set when the envelope is a department template's (?dept=), not the class's own. */
  departmentTemplate?: DepartmentTemplateInfo | null;
  /** The class's department templates, by unit (Med first), then department. */
  departmentTemplates?: DepartmentTemplateInfo[];
  envelope: JobEnvelope | null;
  envelopeSource: EnvelopeSource | null;
  flsaStatus: Distribution;
  /** Union-represented. */
  isRepresented?: boolean;
  /** A supervisor or manager class: the build starts Supervises at Yes (Leads stays No). */
  isSupervisory?: boolean;
  leads: Distribution;
  personnelProgram: string;
  salaryGrade: Distribution;
  slug: string;
  /** Null for roughly 46 of 65 classes. A normal state, not an error. */
  standard: ClassStandard | null;
  supervises: Distribution;
  title: string;
  ucJobCode: string;
  unionCode: Distribution;
  worksOutdoorsOver50pct: Distribution;
};

export type JdCoverage = {
  coveredPct: number;
  sourceFile: string;
  uncovered: Array<{ name: string; pct: number }>;
};

export type CoverageReport = {
  meanCoverage: number;
  n: number;
  perJd: JdCoverage[];
  wellCoveredPct: number;
};

export type JdListItem = {
  coveredPct: number | null;
  departmentName: string;
  sourceFile: string;
  workingTitle: string;
};

export type JdDetailResponse = {
  envelope: JobEnvelope | null;
  profile: { slug: string; title: string; ucJobCode: string };
  record: {
    departmentName: string;
    flsaStatus: string;
    jobSummary: string;
    leads: boolean | null;
    qualifications: {
      education: string;
      ksaMin: string[];
      ksaPref: string[];
      licenses: string[];
      minExperience: string[];
    };
    responsibilities: Array<{
      duties: string[];
      functionName: string;
      /** Marked server-side against the class's CONSOLIDATED members. */
      inEnvelope: boolean;
      pct: number | null;
    }>;
    salaryGrade: string;
    sourceFile: string;
    supervises: boolean | null;
    ucJobCode: string;
    ucJobTitle: string;
    unionCode: string;
    workingTitle: string;
  };
};

// ---------------------------------------------------------------- intake

export type IntakeRequest = { request: string };
export type IntakeResponse = { matches: ClassMatch[] };

// ---------------------------------------------------------------- extraction

export type DocKind = 'docx' | 'html' | 'pdf' | 'text' | 'xlsx';

export type ExtractResponse = {
  filename: string;
  kind: DocKind;
  note?: string | null;
  /** The classification the FORM proposes. Never sent into the ranking prompt. */
  proposed?: { code: string; ingested: boolean; title: string } | null;
  text: string;
};

// ---------------------------------------------------------------- classify
//
// CONTRACT GAP 1. docs/API-CONTRACT.md models the response as a single `verdict`
// object plus `alternatives`. The POC's UI needs materially more and cannot be driven
// by that shape:
//   • up to 4 `matches`, EACH with its own level judgement, coverage percentage and
//     in/out function lists — the alternatives are compared on the same axes, not
//     merely listed;
//   • a top-level verdict TAXONOMY (clear | close-call | level-mismatch | weak) with a
//     note, which is what the page leads with;
//   • `distilled`, which tells the user how their document was read (and whether the
//     free deterministic HRTMS path was used);
//   • `basis` on the proposed assessment, so the UI can say the judgement came from an
//     official standard rather than a corpus envelope.
// Implemented to the POC's shape because that is the specification for the screen.

export type LevelFit = 'above' | 'at' | 'below' | 'unclear';

export type ClassifyMatch = SiteInfo & {
  confidence: number;
  coveredPct: number;
  inClass: string[];
  levelFit: LevelFit;
  levelNote: string;
  outOfClass: string[];
  rationale: string;
  slug: string;
  title: string;
  ucJobCode: string;
};

export type ProposedAssessment = {
  /** Envelope when the class has a corpus, else its official standard, else none. */
  basis: 'envelope' | 'none' | 'standard';
  code: string;
  /** Set when the proposed code is superseded and was assessed as its successor. */
  comparedAs?: string;
  contradicts: Array<{ evidence: string; point: string }>;
  fits: 'no' | 'partly' | 'yes';
  missing: string[];
  summary: string;
  supports: string[];
  title: string;
};

export type ClassifyVerdict = 'clear' | 'close-call' | 'level-mismatch' | 'weak';

export type ClassifyRequest = {
  description: string;
};

/**
 * The unit's proposed code, assessed in its own request once the ranking is back: never part of
 * the classify request, so it cannot reach the ranking prompt.
 */
export type ClassifyProposedRequest = {
  distilled: DistilledJd;
  ourPick: string;
  proposedCode: string;
};

/**
 * How the description was read: its work as functions with % time and duties. Sent back
 * unchanged to start a JD from a recommended class, so the document is not read twice.
 */
export type DistilledJd = {
  education: string[];
  experience: string[];
  functions: Array<{ duties: string[]; name: string; pctTime: number }>;
  ksas: string[];
  source: 'hrtms' | 'text';
  summary: string;
  supervises: 'no' | 'unclear' | 'yes';
  workingTitle: string;
};

export type ClassifyStartRequest = { distilled: DistilledJd; slug: string };

export type ClassifyResponse = {
  distilled: DistilledJd;
  /** Job code the submission was saved to the corpus under; null when not filed. */
  filedUnder?: string | null;
  matches: ClassifyMatch[];
  /** Personal details removed from the description before the AI read it or it was saved. */
  personalInfoRemoved?: number;
  verdict: ClassifyVerdict;
  verdictNote: string;
};

// ---------------------------------------------------------------- build
//
// CONTRACT GAP 2. docs/API-CONTRACT.md specifies the request as
// `{ slug, workingTitle, department, keptDutyIds: number[], addedDuties: string[] }`.
// Identifiers cannot express what the build screen actually produces: the author edits
// function NAMES inline, adjusts each `pctTime` to reach 100, drops whole functions, and
// keeps/drops items across six separate qualification sections. Sending ids would
// discard every one of those edits. Implemented to the POC's shape, which sends the
// resolved text.

export type BuildRequest = {
  addedItems: string[];
  /** The saved JD this build session already wrote; re-assembling updates it. */
  authoredJdId?: number | null;
  department: string;
  /** The department's UCPath code, filled from the department picked or entered by the author. */
  departmentCode: string;
  /** The department template being built from; every step reads its envelope. */
  departmentTemplateId?: number | null;
  /** The build screen as left, so the JD can be reopened and continued. */
  draftState?: unknown;
  /** Standard items the author reworded, each with the wording it replaced: compared, not counted as new. */
  editedItems?: Array<{ original: string; text: string }>;
  /** The author's own job summary; null keeps the class's. */
  jobSummary?: string | null;
  keptCerts: string[];
  keptEducation: string[];
  keptMinKSA: string[];
  keptPrefKSA: string[];
  keptResponsibilities: KeyResponsibility[];
  keptWorkEnvironment: string[];
  keptWorkExperience: string[];
  leads: boolean;
  notes: string;
  slug: string;
  /** Never true for a union-represented class: the server refuses it. */
  supervises: boolean;
  /** How many people it supervises; required when `supervises`. */
  supervisesCount: number | null;
  workingTitle: string;
};

/** One of the author's changes, as the envelope check judged it. */
export type CheckedChange = {
  kind: 'added' | 'edited' | 'summary';
  /** For an edit or a rewritten summary, the class's wording it replaced. */
  original: string | null;
  /** How it fits the class, or what takes it outside; empty when the check didn't say. */
  reason: string;
  text: string;
  verdict: 'borderline' | 'in_envelope' | 'out_of_envelope' | null;
};

export type EnvelopeCheckResponse = {
  /** A borderline verdict also searches for a better fit; with no suggestion, the class is still best. */
  betterFitChecked: boolean;
  /** Each addition and edit, with how it fits the class. */
  changes?: CheckedChange[];
  matchedSignals: string[];
  rationale: string;
  suggestedClass: string;
  /** Why the suggested class fits better (borderline only). */
  suggestedRationale: string;
  suggestedSlug: string;
  verdict: 'borderline' | 'in_envelope' | 'out_of_envelope';
};

/** "Look for a better fit": an empty suggestion means the current class is still the best match. */
export type BetterFitResponse = {
  rationale: string;
  suggestedClass: string;
  suggestedSlug: string;
};

export type ComplianceEdit = {
  after: string;
  before: string;
  reason: string;
  section: string;
  source: 'llm' | 'rule';
};

export type JdStatus = 'draft' | 'ready';

export type AssembledJd = {
  /** Every assembly is saved; this is the record it was written to. */
  authoredJdId: number | null;
  // The class attributes travel at the top level, beside the draft, as the server sends them.
  bargainingUnit: string | null;
  /** True exactly when `unallocatedPct` is 0 — the only way a saved JD can be Ready. */
  canPublish: boolean;
  complianceEdits: ComplianceEdit[];
  /** Why the JD was or was not added to its class's corpus. */
  corpusNote: string;
  department: string;
  /** The department's UCPath code, when known. */
  departmentCode?: string;
  flsaStatus: string | null;
  /** Assembled straight from the envelope because nothing changed — no model call. */
  fromEnvelope: boolean;
  /** Whether a copy went into the class's corpus at this final stage. */
  inCorpus: boolean;
  jd: {
    conditionsOfEmployment: string[];
    education: string[];
    jobSummary: string;
    keyResponsibilities: KeyResponsibility[];
    licensesCertifications: string[];
    minKSA: string[];
    physicalRequirements: string[];
    prefKSA: string[];
    workEnvironment: string[];
    workExperience: string[];
  };
  /** As the author stated it; null when not stated (JDs saved before it existed). */
  leads?: boolean | null;
  salaryGrade: string | null;
  slug: string;
  /** Draft until the time totals exactly 100%. */
  status: JdStatus;
  /** The JD carries the author's own summary rather than the class's. */
  summaryEdited?: boolean;
  /** As the author stated it; null when not stated. */
  supervises?: boolean | null;
  supervisesCount?: number | null;
  title: string;
  ucJobCode: string;
  /**
   * Percent of time not accounted for by the kept responsibilities. Non-zero means the JD
   * is NOT publishable.
   *
   * This exists because dropping a standard responsibility carries the remaining
   * percentages through verbatim, so a tailored JD can total less than 100. The shortfall
   * is neither published silently nor rescaled away: rescaling would quietly turn a kept
   * 50% into 71% with nobody told the number moved, which is exactly the kind of invisible
   * edit the compliance trail exists to prevent. The author decides where freed time goes.
   */
  unallocatedPct: number;
  workingTitle: string;
};

// ---------------------------------------------------------------- envelope editing

export type EnvelopeSaveRequest = { envelope: JobEnvelope; slug: string };
export type EnvelopeSaveResponse = { ok: true; slug: string };

/**
 * CONTRACT GAP 3a. The contract specifies `{ slug }`. The editor must check the
 * UNSAVED envelope currently on screen — checking the saved one defeats the purpose,
 * since the whole point is to see whether an edit degrades fit BEFORE committing it.
 */
export type CoverageCheckRequest = { envelope: JobEnvelope; slug: string };

// ---------------------------------------------------------------- fit review
//
// CONTRACT GAP 3b. The contract has `POST /api/fit/suggest` returning
// `{ suggestions: [{kind, detail, rationale}] }`, and no endpoint at all for the
// cross-class misfit list the review page is built on. The POC's suggest call takes
// `{ slug, sourceFile }` — a suggestion is about one JD, not one class — and returns
// ranked ClassMatches, which is what lets the page say "this JD would fit X better".

export type Misfit = {
  classTitle: string;
  /** Null when its class has no coverage report: a JD can be on the queue for supervising alone. */
  coveredPct: number | null;
  idiosyncratic: Array<{ name: string; pct: number }>;
  /** Set when an admin reviewed it and found it belongs in this class. */
  reviewed?: FitReview | null;
  slug: string;
  sourceFile: string;
  /**
   * Set when the JD supervises but its class can't (not a supervisor or manager class, or
   * union-represented): out of envelope whatever its coverage.
   */
  supervisionProblem?: string | null;
  ucJobCode: string;
};

/** A low-coverage JD dealt with: found to belong in its class, or rewritten to fit one. */
export type FitReview = {
  at: string;
  by: string | null;
  kind: 'belongs' | 'rewritten';
  note: string | null;
  /** For a rewrite: the class it was rewritten to fit. */
  rewrittenTo: string | null;
};

export type MisfitsResponse = {
  misfits: Misfit[];
  threshold: number;
  totalJds: number;
};

export type FitSuggestRequest = { slug: string; sourceFile: string };
export type FitSuggestResponse = { matches: ClassMatch[] };

/** Rewrite a misfit into a class: its own when targetSlug is omitted. */
export type FitRewriteRequest = { slug: string; sourceFile: string; targetSlug?: string };

/** One of a class's archived JDs, as an author may see it: named by working title, no position numbers. */
export type ArchivedJd = {
  department: string;
  /** Its record id: to start from, and in a shared link (/class/{slug}?jd={id}). */
  id: number;
  origin: 'authored' | 'classify' | 'export' | 'imported';
  responsibilities: Array<{ duties: string[]; functionName: string; pct: number | null }>;
  summary: string;
  workingTitle: string;
};

export type ArchiveResponse = { jds: ArchivedJd[] };

/** The rewrite is saved as a draft; open it at /class/{slug}?draft={authoredJdId}. */
export type FitRewriteResponse = {
  authoredJdId: number;
  carriedDuties: number;
  droppedFunctions: number;
  keptFunctions: number;
  /** Source duties matched to a standard duty; shown under it in the build screen. */
  matchedDuties: number;
  /** Incumbent work the rewrite left out because it does not belong in the class. */
  outside: Array<{ pct: number | null; reason: string; text: string }>;
  slug: string;
  title: string;
};

// ---------------------------------------------------------------- admin

export type PendingClass = {
  code: string;
  fileCount: number;
  /** The class exists only as a starter envelope from its standard; ingesting replaces it. */
  replacesStarter: boolean;
  slug: string;
  title: string;
};

/** `configured: false` — no export directory on this server (normal when deployed). */
export type IngestScanResponse = { configured: boolean; pending: PendingClass[] };

export type UploadOutcome = {
  error: string | null;
  fileName: string;
  /** For a document: a job code the JD added, or marked active, because the reference lacked it. */
  note?: string | null;
  /** For a document: read straight from its layout, or (an unrecognized layout) by the AI. */
  readBy?: 'ai' | 'parsed' | null;
  result: 'added' | 'duplicate' | 'failed';
  title: string | null;
  ucJobCode: string | null;
};

/** What marking a code active or not changed. */
export type CodeActivityResult = {
  active: boolean;
  code: string;
  onPayroll: boolean;
  /** Union supersessions that began or ended: they follow which codes are active. */
  supersessionChanges: string[];
};

/** One job description in the corpus, as the list of them shows it. */
export type CorpusJdRow = {
  addedAt: string | null;
  classSlug: string | null;
  classTitle: string | null;
  departmentName: string;
  duties: number;
  functions: number;
  id: number;
  origin: 'authored' | 'classify' | 'export' | 'imported';
  pctTotal: number;
  /** Added since its class was last built, so not yet in the envelope. */
  pending: boolean;
  sourceFile: string;
  ucJobCode: string;
  ucJobTitle: string;
  workingTitle: string;
};

/** One job description, whole: the parsed record and the class it's filed under. */
export type CorpusJdDetail = {
  addedAt: string | null;
  classSlug: string | null;
  classTitle: string | null;
  id: number;
  origin: CorpusJdRow['origin'];
  pending: boolean;
  record: {
    conditionsOfEmployment: string[];
    departmentName: string;
    division: string;
    flsaStatus: string;
    jobSummary: string;
    leads: boolean | null;
    qualifications: {
      education: string;
      ksaMin: string[];
      ksaPref: string[];
      licenses: string[];
      minExperience: string[];
    };
    responsibilities: Array<{ duties: string[]; functionName: string; pct: number | null }>;
    salaryGrade: string;
    sourceFile: string;
    supervises: boolean | null;
    ucJobCode: string;
    ucJobTitle: string;
    unionCode: string;
    workEnvironment: string[];
    workingTitle: string;
  };
};

/** One job standard, and the job and class it is attached to. */
export type StandardRow = {
  blank: boolean;
  classSlug: string | null;
  classTitle: string | null;
  code: string | null;
  flsa: string;
  grade: string;
  how: 'hand' | 'title' | null;
  jobTitle: string | null;
  keyResponsibilities: number;
  onPayroll: boolean;
  /** Set when a union successor has superseded the job: its class is the successor's. */
  supersededBy: string | null;
  title: string;
  union: string;
};

/** A re-read of the imported Word documents with the layout parser. */
/** What a report is: from the footer's "Report a problem", or a request to use the app. */
export type ReportKind = 'Access' | 'Bug' | 'Question' | 'Request';

/** A login on the access allow-list. */
export type AccessEntry = {
  displayName: string | null;
  email: string | null;
  grantedAt: string | null;
  grantedBy: string | null;
  lastSeenAt: string | null;
  loginId: string;
};

/** Someone who has signed in without access, and when they asked, if they did. */
export type WaitingEntry = {
  displayName: string | null;
  email: string | null;
  lastSeenAt: string | null;
  loginId: string;
  requestedAt: string | null;
};

/** A problem report, as the back end's Reports inbox lists it. */
export type ProblemReport = {
  browser: string;
  createdAt: string;
  from: string | null;
  fromEmail: string | null;
  id: number;
  kind: ReportKind;
  message: string;
  note: string;
  page: string;
  resolved: boolean;
  resolvedAt: string | null;
};

/** A salary grade's annual range on the Career Tracks structure. */
export type AnnualRange = {
  effectiveDate: string | null;
  grade: number;
  maximum: number;
  midpoint: number;
  minimum: number;
  note: string;
  scale: string;
};

/** One recent AI call, as measured on the server. Metadata only. */
export type AiCall = {
  at: string;
  effort: string;
  inputTokens: number | null;
  label: string;
  /** The model or Azure deployment name. */
  model?: string;
  ms: number;
  outcome: string;
  outputTokens: number | null;
  provider: string;
  reasoningTokens: number | null;
};

/** Dollars per million tokens. `isDefault`: no admin has set it, so it is the $2 default. */
export type AiPrice = { inputPerMillion: number; isDefault: boolean; outputPerMillion: number };

export type AiUsageTotals = { calls: number; cost: number; inputTokens: number; outputTokens: number };

/** One person's AI use over the period. `userId` null: calls made with nobody signed in. */
export type AiUsageUserRow = AiUsageTotals & {
  email: string | null;
  lastAt: string;
  name: string;
  userId: number | null;
};

export type AiUsageModelRow = AiUsageTotals & { model: string; price: AiPrice; provider: string };

/** Back end → AI usage: counts and estimated cost per person and per model. Never content. */
export type AiUsageSummary = {
  days: number;
  models: AiUsageModelRow[];
  totals: AiUsageTotals;
  users: AiUsageUserRow[];
};

export type AiUsageUserDetail = {
  days: number;
  name: string;
  /** By campus day, oldest first. */
  perDay: Array<AiUsageTotals & { day: string }>;
  /** By step, most costly first. */
  perStep: Array<AiUsageTotals & { label: string }>;
  totals: AiUsageTotals;
  userId: number | null;
};

export type ReparseSummary = {
  discarded: Array<{ fileName: string; reason: string }>;
  refiled: Array<{ fileName: string; reason: string }>;
  reparsed: number;
  /** Refused earlier as incomplete under the old duties rule, and filed now. */
  restored: Array<{ fileName: string; reason: string }>;
  unrecognized: number;
};

export type UploadResponse = { files: UploadOutcome[] };

export type StandardsUploadResponse = {
  /** New to the store. */
  added: number;
  files: Array<{
    error: string | null;
    fileName: string;
    result: 'added' | 'duplicate' | 'failed';
    standards: number;
  }>;
  linkedCount: number;
  /** Standards in the store after the merge. */
  total: number;
  totalClasses: number;
  uncodedSample: string[];
  /** Replaced a standard with the same exact title. */
  updated: number;
};

export type UploadedClass = {
  code: string;
  corpusJds: number;
  /** Set when the class exists; ingesting refreshes it. */
  existingSlug: string | null;
  /** Rebuilding replaces hand edits to this class's envelope. */
  hasManualEnvelope: boolean;
  /** JDs written in the app and added since the last rebuild. */
  newAuthored: number;
  /** Descriptions filed from Classify since the last rebuild. */
  newClassified: number;
  newFiles: number;
  /** JDs from units outside the college, imported from documents since the last rebuild. */
  newImported: number;
  /** The class exists only as a starter envelope from its standard, which these JDs replace. */
  replacesStarter: boolean;
  title: string;
};

export type UploadedPendingResponse = { classes: UploadedClass[] };

export type StandardsIngestResponse = {
  ambiguousCount: number;
  coded: number;
  count: number;
  linkedCount: number;
  linkedSample: string[];
  sample: string[];
  totalClasses: number;
  uncodedSample: string[];
};

export type BootstrapCandidate = {
  code: string;
  family: string;
  function: string;
  grade: string;
  title: string;
};

/** Candidates are only classes on UC Davis payroll; the counts say how many standards were left out. */
export type BootstrapResponse = {
  /** Standards with no key responsibilities, which can't be bootstrapped. */
  blank?: number;
  candidates: BootstrapCandidate[];
  /** Standards whose title matches no UC job code. */
  noCodeMatch: number;
  /** Standards whose title is in the UC title matrix but not on UC Davis payroll. */
  notOnPayroll: number;
};

/** A job code that may be a standard's. */
export type CodeSuggestion = {
  /** On UC Davis payroll. */
  active: boolean;
  /** The Career Tracks listing gives this code the standard's exact title. */
  fromCtListing?: boolean;
  /** 0–1: how alike the titles are, once abbreviations are expanded. */
  score: number;
  title: string;
  ucJobCode: string;
};

export type StandardMatchReview = {
  confirmed: Array<{ decidedAt: string; standardTitle: string; title: string; ucJobCode: string }>;
  unmatched: Array<{ standardTitle: string; suggestions: CodeSuggestion[] }>;
  /** Standards with no exact match and no suggestion worth showing. */
  withoutSuggestion: number;
};

/** A union code that may replace a class. */
export type SuccessorSuggestion = {
  /** On UC Davis payroll. */
  active: boolean;
  code: string;
  /** Corpus JDs already filed under it. */
  jds: number;
  /** The same words, one abbreviated differently ("PSYCHIATRIC" / "PSYCHTRC"). */
  sameTitle: boolean;
  /** 0–1: how alike the titles are. */
  score: number;
  title: string;
};

/** A class that may have been moved into a union, and the codes that may replace it. */
export type UnionSuccessorItem = {
  active: boolean;
  code: string;
  /** A grandfathered (GF) code: its employees keep it; new JDs go under the union code. */
  grandfathered: boolean;
  jds: number;
  /** When the latest JD naming a union was added; null when all came with the first load. */
  latestUnionJdAt: string | null;
  suggestions: SuccessorSuggestion[];
  title: string;
  /** JDs filed under it that name a union whose members get their own code. */
  unionJds: number;
  units: string[];
};

export type UnionSuccessorReview = {
  confirmed: Array<{ decidedAt: string; fromCode: string; fromTitle: string; toCode: string; toTitle: string }>;
  dismissed: Array<{ code: string; decidedAt: string; title: string }>;
  items: UnionSuccessorItem[];
};

/** A starter class bootstrapped from a blank standard. */
export type BlankStandardClass = {
  /** Saved JDs written against it; a class with any is kept. */
  savedJds: number;
  slug: string;
  title: string;
  ucJobCode: string;
};

export type BlankStandardCleanup = { kept: BlankStandardClass[]; removed: BlankStandardClass[] };

/** What the UC Career Tracks title code listing says of a code. */
export type JobCt = {
  family: string;
  flsa: string;
  function: string;
  grade: string;
  lastUpdated: string | null;
  /** P1–P5 professional, S supervisor, M manager, ME executive, L lead. */
  level: string;
  /** Used by the Office of the President alone. */
  opOnly: boolean;
  /** C campus, MC medical center, OP Office of the President, AG, PS. */
  origin: string;
  personnelProgram: string;
  status: string;
  supervisory: boolean;
  /** The full title, which payroll abbreviates. */
  title: string;
};

/** The Career Tracks listing as stored. */
export type CtListingStatus = { codes: number; importedAt: string | null };

/** What importing a Career Tracks listing does, or did. */
export type CtListingPlan = {
  addedCodeCount: number;
  addedCodes: string[];
  affectedClasses: Array<{ slug: string; title: string; why: string }>;
  applied: boolean;
  changed: number;
  familiesChanged: number;
  familiesFilled: number;
  gradesChanged: string[];
  gradesFilled: number;
  newToListing: number;
  opOnly: number;
  rows: number;
  standardMoves: Array<{ fromCode: string; fromTitle: string; standard: string; toCode: string; toTitle: string }>;
  standardSuggestions: number;
  supervisionChanges: string[];
  unchanged: number;
};

/** One UC job code, and what JDWriter has attached to it. */
export type JobRow = {
  /** Active at UC Davis: on payroll, unless an admin has said otherwise. */
  active: boolean;
  class: {
    corpusSize: number;
    envelopeSource: EnvelopeSource | null;
    /** A starter envelope built from a blank standard. */
    fromBlankStandard?: boolean;
    slug: string;
    title: string;
  } | null;
  code: string;
  /** The code in the Career Tracks listing, when it's there. */
  ct?: JobCt | null;
  family: string | null;
  grade: string | null;
  /** What the payroll reference says; `active` departs from it when set by hand. */
  onPayroll: boolean;
  /** The site the job is only for, or null. */
  site: string | null;
  /** "title": its title matches the job's; "hand": an admin matched or entered it. */
  /** `blank`: matched, but no responsibilities — it can't be bootstrapped. */
  standard: {
    blank?: boolean;
    /** A superseded job, tied to its successor's standard. */
    fromSuccessor?: boolean;
    how: 'hand' | 'title';
    title: string;
  } | null;
  /** The code a union successor replaced this one with. */
  supersededBy: string | null;
  title: string;
};

export type JobsScope = 'active' | 'all' | 'inactive';

export type JobsResponse = { jobs: JobRow[]; scope: JobsScope };

/** A job standard as an admin enters it: read from a Word export, or typed. */
export type StandardDraft = {
  education: string[];
  keyResponsibilities: string[];
  ksa: string[];
  licenses: string[];
  scope: string;
  specialConditions: string[];
  title: string;
};

export type BootstrapCreateResponse = {
  envelopeSource: EnvelopeSource;
  slug: string;
  title: string;
  ucJobCode: string;
};

/**
 * What retiring a profile under a superseded code does: fold it into the successor's existing
 * profile, re-identify it as the successor (it carries corpus JDs or saved JDs), or remove a
 * standard-only class so the successor can be built from its own standard.
 */
export type RetireAction = 'merge' | 'reidentify' | 'remove';

export type SupersededProfile = {
  action: RetireAction;
  authoredJds: number;
  code: string;
  corpusJds: number;
  /** The successor was built without this class's corpus JDs and should be rebuilt. */
  needsRebuild: boolean;
  slug: string;
  successorCode: string;
  /** Null when the profile is removed. */
  successorSlug: string | null;
  successorTitle: string;
  title: string;
};

/** Why an imported envelope did not become a class in this environment. */
export type QualificationRulesSummary = {
  applied: boolean;
  changed: number;
  envelopes: number;
  equivalentAdded: number;
  /** A sample of the changes, to check before applying. */
  examples: Array<{
    educationAfter: string[];
    educationBefore: string[];
    /** Preferred qualifications that are new (moved from education) or reworded. */
    preferredChanged: string[];
    slug: string;
    title: string;
  }>;
  movedToPreferred: number;
};

/** What importing an environment package does with one kind of record. */
export type PackageSection = {
  added: number;
  keptHere: number;
  keptHereItems: string[];
  name: string;
  onlyHere: number;
  onlyHereItems: string[];
  same: number;
  skipped: number;
  skippedItems: string[];
  updated: number;
  updatedItems: string[];
};

/** Which packages this environment imports: real JDs (prod), scrubbed (test), or both (development). */
export type PackageInfo = { acceptsRealData: boolean; acceptsScrubbed: boolean };

/** What an import would do (a preview), or did. */
export type PackagePlan = {
  applied: boolean;
  counts: Record<string, number>;
  exportedAt: string;
  scrubbed: boolean;
  sections: PackageSection[];
};

/** One stored line of JD text the personal-info cleanup changes, shown already cleaned. */
export type PersonalInfoLine = { text: string; where: string };

/** What removing personal details from stored data changes (a preview) or changed. */
export type PersonalInfoPlan = {
  applied: boolean;
  lines: PersonalInfoLine[];
  pdfFiles: number;
  skipped: string[];
  textFiles: number;
  textLines: number;
  wordAuthorsOnly: number;
  wordFiles: number;
};

export type RetirementResult = {
  profiles: SupersededProfile[];
  /** Corpus JDs moved from a retired code to its successor. */
  refiledJds: number;
};

// ---------------------------------------------------------------- saved JDs

export type SavedJdSummary = {
  /** False for a draft saved before it was ever assembled. */
  assembled: boolean;
  createdAt: string;
  createdBy: string | null;
  department: string;
  id: number;
  slug: string;
  status: JdStatus;
  title: string;
  ucJobCode: string;
  unallocatedPct: number;
  updatedAt: string;
  workingTitle: string;
};

export type SavedJdListResponse = { jds: SavedJdSummary[] };

/** A saved JD: the build's result shape plus who wrote it, when, and what they added. */
export type SavedJd = AssembledJd & {
  /** False for a draft saved before it was ever assembled. */
  assembled: boolean;
  authorAdditions: string[];
  /** The caller wrote it and it is finished, so they may share it by link. */
  canShare?: boolean;
  createdAt: string;
  createdBy: string | null;
  /** The department template it was written from; reopening it opens the same template. */
  departmentTemplateId?: number | null;
  /** The saved build screen, for "Continue editing"; null for JDs saved before drafts. */
  draftState: unknown;
  notes: string;
  /** Set while its author shares it by link (/shared/{shareKey}); null otherwise, and to anyone else. */
  shareKey: null | string;
  updatedAt: string;
};

/** A JD someone shared by link: its text only, never its author or notes. */
export type SharedJdPreview = {
  classTitle: string;
  department: string;
  departmentCode?: string;
  responsibilities: Array<{ duties: string[]; functionName: string; pct: number }>;
  sections: Array<{ items: string[]; label: string }>;
  slug: string;
  summary: string;
  ucJobCode: string;
  workingTitle: string;
};

// ---------------------------------------------------------------- analytics

export type ClassCount = { count: number; slug: string; title: string; ucJobCode: string };

export type AnalyticsReport = {
  classes: {
    envelopeMatch: Array<{ classes: number; label: string }>;
    lowestMatch: Array<{
      jds: number;
      meanCoverage: number;
      slug: string;
      title: string;
      wellCoveredPct: number;
    }>;
    mostAuthored: ClassCount[];
    /** `count` is the class's corpus size here. */
    neverUsed: ClassCount[];
    totalClasses: number;
  };
  usage: {
    active30Days: number;
    active7Days: number;
    draft: number;
    jdsSaved: number;
    /** Oldest first; `weekOf` is the Monday (UTC), as YYYY-MM-DD. */
    perWeek: Array<{ count: number; weekOf: string }>;
    ready: number;
    users: number;
  };
};

// ---------------------------------------------------------------- settings

export type AdminEntry = {
  displayName: string | null;
  /** Admins named in server configuration; they cannot be removed from the app. */
  fromConfiguration: boolean;
  grantedAt: string | null;
  grantedBy: string | null;
  lastSeenAt: string | null;
  loginId: string;
  /** Granted in the app, but not removable until an admin named in configuration clears it. */
  permanent: boolean;
};

export type AdminsResponse = {
  admins: AdminEntry[];
  /** Whether the signed-in admin may make admins permanent, or clear it (configured admins only). */
  canSetPermanent: boolean;
};

/** As SQL Server reports it; null when it cannot be determined. */
export type SecurityStatus = { databaseEncryptedAtRest: boolean | null };

/** Where the Anthropic key in use came from. Never contains the key. */
/** Set per environment in server configuration (Llm:Provider); never chosen in the app. */
export type LlmProvider = 'anthropic' | 'azureOpenAi' | 'openAiCompatible';

export type KeyAuditEntry = {
  action: 'set' | 'cleared';
  at: string;
  by: string | null;
  lastFour: string | null;
};

export type ApiKeyStatus = {
  /** Recent key changes, newest first — who and when, never the value. */
  audit: Array<KeyAuditEntry>;
  configurationHasKey: boolean;
  endpoint: string;
  /** False when this environment manages keys in Key Vault only. */
  keyEntryAllowed: boolean;
  /** False for a local OpenAI-compatible server that needs no key. */
  keyRequired: boolean;
  lastFour: string | null;
  model: string;
  provider: LlmProvider;
  source: 'app' | 'configuration' | 'none';
  /** A key is stored but can no longer be decrypted; configuration is being used instead. */
  storedKeyUnreadable: boolean;
  updatedAt: string | null;
  updatedBy: string | null;
};

/** 4xx bodies. The message is written for the user and is rendered verbatim. */
export type ApiError = { message: string };

// ---------------------------------------------------------------- department templates

/** One department of one unit within one class, for the back end. */
export type DepartmentGroup = {
  businessUnit: string;
  classProfileId: number;
  classTitle: string;
  /** Licenses most of its JDs require that the class's envelope doesn't list. */
  commonLicenses: string[];
  department: string;
  jdCount: number;
  label: string;
  qualifies: boolean;
  slug: string;
  templateId: number | null;
  templateJdCount: number | null;
  templateUpdatedAt: string | null;
  ucJobCode: string;
  unit: string;
  unitName: string;
};

export type DepartmentGroupsResponse = { groups: DepartmentGroup[]; minJds: number };

/** A department to pick: its name, and its UCPath code when one is known ('' otherwise). */
export type DepartmentOption = { code: string; name: string };
