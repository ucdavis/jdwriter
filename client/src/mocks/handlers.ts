import profilesFixture from './profiles.json' with { type: 'json' };
import { delay, http, HttpResponse } from 'msw';
import type {
  ArchiveResponse,
  DepartmentGroupsResponse,
  DepartmentOption,
  DepartmentTemplateInfo,
  AnalyticsReport,
  StandardsUploadResponse,
  SecurityStatus,
  UploadedPendingResponse,
  SavedJd,
  SavedJdListResponse,
  ApiKeyStatus,
  AdminsResponse,
  AssembledJd,
  BootstrapCreateResponse,
  BetterFitResponse,
  BootstrapResponse,
  JobRow,
  JobsResponse,
  CodeActivityResult,
  CorpusJdDetail,
  CorpusJdRow,
  StandardRow,
  JobsScope,
  StandardMatchReview,
  UnionSuccessorReview,
  ClassifyStartRequest,
  FitRewriteResponse,
  RetirementResult,
  BuildRequest,
  ClassifyProposedRequest,
  ClassifyRequest,
  ClassifyResponse,
  ClassListResponse,
  ClassProfileResponse,
  ClassSummaryResponse,
  CoverageReport,
  CheckedChange,
  EnvelopeCheckResponse,
  ExtractResponse,
  FitSuggestResponse,
  IntakeRequest,
  IntakeResponse,
  JdDetailResponse,
  MisfitsResponse,
  StandardsIngestResponse,
} from '../lib/contracts.ts';

/**
 * MSW handlers for the whole contract.
 *
 * Fixture data keeps the SHAPE of three real class profiles — a 154-JD class, a 3-JD
 * class, and a standard-derived class with no JDs at all — so the UI is exercised against
 * real percentage splits, section sizes and coverage numbers. Every piece of envelope TEXT
 * is synthetic: envelopes are products of the system and are not committed. Filenames are
 * synthetic too, because real HRTMS filenames embed UCPath position numbers.
 */

type Fixture = ClassProfileResponse & { __coverage: CoverageReport | null };

const profiles = profilesFixture as unknown as Fixture[];

const profileOf = (slug: string) => profiles.find((p) => p.slug === slug);

const strip = ({ __coverage: _coverage, ...rest }: Fixture): ClassProfileResponse => rest;

/** An official standard for exactly one class, so the UI exercises both states. */
const STANDARD_SLUG = profiles[0].slug;

const sampleStandard = {
  customScope: 'Works within a single laboratory or research unit.',
  education: ['High school diploma or equivalent certification.'],
  flsa: 'Non-Exempt',
  genericScope:
    'Applies acquired job skills to perform a range of standard laboratory support tasks under general supervision.',
  grade: 'Grade 19',
  keyResponsibilities: [
    'Prepares media, reagents and sample materials to established protocols.',
    'Operates and maintains routine laboratory instrumentation.',
    'Records and verifies experimental data.',
  ],
  ksa: [
    'Working knowledge of laboratory safety practice.',
    'Skill in accurate record keeping.',
  ],
  licenses: [],
  longTitle: 'Laboratory Assistant 1',
  persProg: 'PSS',
  specialConditions: [],
  union: 'TX',
};

/**
 * Titles with no ingested profile. The real list is ~1,200 entries; a handful is enough
 * to exercise the "not yet ingested" branch and the search cap message.
 */
const seedTitles = [
  { code: '007399', family: 'Research Administration', grade: 'Grade 23', title: 'Project Policy Analyst 4' },
  { code: '006206', family: 'Research Administration', grade: 'Grade 21', title: 'Research Administrator 3' },
  { code: '008543', family: 'Agriculture', grade: 'STEPS', title: 'Farm Laborer' },
  { code: '004698', family: 'Information Technology', grade: 'Grade 22', title: 'Systems Administrator 2' },
];

const misfitsFor = (threshold: number): MisfitsResponse => {
  const withCoverage = profiles.filter((p) => p.__coverage);
  const misfits = withCoverage.flatMap((p) =>
    (p.__coverage as CoverageReport).perJd
      .filter((j) => j.coveredPct < threshold)
      .map((j) => ({
        classTitle: p.title,
        coveredPct: j.coveredPct,
        idiosyncratic: j.uncovered,
        slug: p.slug,
        sourceFile: j.sourceFile,
        ucJobCode: p.ucJobCode,
      }))
  );

  return {
    misfits: misfits.sort((a, b) => a.coveredPct - b.coveredPct),
    threshold,
    totalJds: withCoverage.reduce((sum, p) => sum + p.corpusSize, 0),
  };
};

/** What the mocked build has "saved" this session, so My JDs has something to show. */
let savedJds: SavedJd[] = [];

const mockKeyStatus = {
  audit: [],
  endpoint: '',
  keyEntryAllowed: true,
  keyRequired: true,
  model: 'claude-opus-5-5',
  provider: 'anthropic',
} satisfies Partial<ApiKeyStatus>;

/**
 * One class as /api/classes/:slug returns it. ?dept=<id> reads a department template: here the
 * class's own envelope under the template's name. `templates` are the department templates the
 * class offers (none unless a test gives some).
 */
export const mockClassProfile = (slug: string, request: Request, templates: DepartmentTemplateInfo[] = []) => {
  const profile = profileOf(slug);
  if (!profile) {
    return HttpResponse.json({ message: 'No such class.' }, { status: 404 });
  }
  const dept = Number(new URL(request.url).searchParams.get('dept')) || null;
  return HttpResponse.json<ClassProfileResponse>({
    ...strip(profile),
    departmentTemplate: dept
      ? (templates.find((t) => t.id === dept) ?? { id: dept, jdCount: 6, label: 'Med: Int Med Cardiology', unitName: 'UC Davis Health' })
      : null,
    departmentTemplates: templates,
    standard: profile.slug === STANDARD_SLUG ? sampleStandard : null,
  });
};

export const handlers = [
  http.get('/api/jds', () =>
    HttpResponse.json<SavedJdListResponse>({
      jds: [...savedJds].reverse().map((j) => ({
        assembled: j.assembled,
        createdAt: j.createdAt,
        createdBy: j.createdBy,
        department: j.department,
        id: j.authoredJdId ?? 0,
        slug: j.slug,
        status: j.status,
        title: j.title,
        ucJobCode: j.ucJobCode,
        unallocatedPct: j.unallocatedPct,
        updatedAt: j.updatedAt,
        workingTitle: j.workingTitle,
      })),
    })
  ),

  http.post('/api/build/draft', async ({ request }) => {
    const body = (await request.json()) as BuildRequest;
    return HttpResponse.json({ authoredJdId: body.authoredJdId ?? savedJds.length + 1 });
  }),

  http.delete('/api/jds/:id', ({ params }) => {
    savedJds = savedJds.filter((j) => j.authoredJdId !== Number(params.id));
    return HttpResponse.json({ ok: true as const });
  }),

  http.get('/api/jds/:id', ({ params }) => {
    const jd = savedJds.find((j) => j.authoredJdId === Number(params.id));
    return jd
      ? HttpResponse.json<SavedJd>(jd)
      : HttpResponse.json({ message: 'That job description was not found.' }, { status: 404 });
  }),

  http.get('/api/user/me', () =>
    HttpResponse.json({
      email: '159305106+NDL3wis@users.noreply.github.com',
      iamId: '10000000',
      id: 'mock-user',
      name: 'Mock Admin',
      // Admin so the back end is reachable in the mocked app.
      roles: ['Author', 'Admin'],
    })
  ),

  http.get('/api/classes', () =>
    HttpResponse.json<ClassListResponse>({
      classes: [
        ...profiles.map((p) => ({
          bargainingUnit: p.unionCode.consensus ?? undefined,
          corpusSize: p.corpusSize,
          ready: true,
          slug: p.slug,
          title: p.title,
          ucJobCode: p.ucJobCode,
        })),
        ...seedTitles.map((t) => ({
          family: t.family,
          grade: t.grade,
          ready: false,
          slug: `seed-${t.code}`,
          title: t.title,
          ucJobCode: t.code,
        })),
      ],
    })
  ),

  // Registered before /api/classes/:slug, which would otherwise claim "summary" as a slug.
  // The fixtures carry envelopes but not the consolidated rows, so the counts are read off
  // the envelope — close enough to exercise the page, not a statement about real data.
  http.get('/api/classes/summary', () =>
    HttpResponse.json<ClassSummaryResponse>({
      classes: profiles.map((p) => {
        const responsibilities = p.envelope?.keyResponsibilities ?? [];
        return {
          consolidatedFunctions: p.corpusSize > 0 ? responsibilities.length : 0,
          corpusSize: p.corpusSize,
          coverageN: p.__coverage?.n ?? null,
          ctJobFamily: p.ctJobFamily,
          ctJobFunction: p.ctJobFunction,
          envelopePctTotal: responsibilities.reduce((sum, r) => sum + r.pctTime, 0),
          envelopeResponsibilities: responsibilities.length,
          envelopeSource: p.envelopeSource,
          grade: p.salaryGrade.consensus,
          hasEnvelope: p.envelope !== null,
          ksas: p.envelope?.minQualifications.length ?? 0,
          meanCoverage: p.__coverage?.meanCoverage ?? null,
          personnelProgram: p.personnelProgram,
          responsibilities: responsibilities.length,
          slug: p.slug,
          standardLinked: p.slug === STANDARD_SLUG,
          title: p.title,
          ucJobCode: p.ucJobCode,
          wellCoveredPct: p.__coverage?.wellCoveredPct ?? null,
        };
      }),
    })
  ),

  // Uploads go straight to the app, as without blob storage configured.
  http.post('/api/uploads/stage', () => HttpResponse.json({ direct: true as const })),

  // No archived JDs by default: the builder opens on the envelope with no picker.
  http.get('/api/classes/:slug/archive', () => HttpResponse.json<ArchiveResponse>({ jds: [] })),

  http.get('/api/classes/:slug', ({ params, request }) => mockClassProfile(String(params.slug), request)),

  http.get('/api/admin/department-templates', () =>
    HttpResponse.json<DepartmentGroupsResponse>({ groups: [], minJds: 4 })
  ),

  http.get('/api/classes/:slug/coverage', ({ params }) =>
    HttpResponse.json<CoverageReport | null>(
      profileOf(String(params.slug))?.__coverage ?? null
    )
  ),

  http.get('/api/classes/:slug/jds', ({ params }) => {
    const coverage = profileOf(String(params.slug))?.__coverage;
    return HttpResponse.json({
      jds: (coverage?.perJd ?? []).map((j, i) => ({
        coveredPct: j.coveredPct,
        departmentName: 'Plant Pathology',
        sourceFile: j.sourceFile,
        workingTitle: `Laboratory Assistant ${i + 1}`,
      })),
    });
  }),

  http.get('/api/classes/:slug/jds/*', ({ params }) => {
    const profile = profileOf(String(params.slug));
    if (!profile?.envelope) {
      return HttpResponse.json({ message: 'No such job description.' }, { status: 404 });
    }
    const envelopeFunctions = profile.envelope.keyResponsibilities.map((r) => r.functionName);
    return HttpResponse.json<JdDetailResponse>({
      envelope: profile.envelope,
      profile: { slug: profile.slug, title: profile.title, ucJobCode: profile.ucJobCode },
      record: {
        departmentName: 'Plant Pathology',
        flsaStatus: profile.flsaStatus.consensus ?? '',
        jobSummary:
          'Supports an active research laboratory by preparing materials, running routine assays and recording results for the principal investigator.',
        leads: false,
        qualifications: {
          education: 'High school diploma or equivalent.',
          ksaMin: ['Careful record keeping.', 'Knowledge of laboratory safety.'],
          ksaPref: ['Experience with plate readers.'],
          licenses: [],
          minExperience: ['One year of laboratory experience.'],
        },
        responsibilities: [
          ...envelopeFunctions.slice(0, 2).map((name, i) => ({
            duties: ['Prepares materials to protocol.', 'Logs results.'],
            functionName: name,
            inEnvelope: true,
            pct: i === 0 ? 55 : 25,
          })),
          {
            // The idiosyncratic one — the drift the review page exists to surface.
            duties: ['Coordinates the departmental seminar series.'],
            functionName: 'EVENT COORDINATION',
            inEnvelope: false,
            pct: 20,
          },
        ],
        salaryGrade: profile.salaryGrade.consensus ?? '',
        sourceFile: 'Sample Class/JD-001.HTML',
        supervises: false,
        ucJobCode: profile.ucJobCode,
        ucJobTitle: profile.title,
        unionCode: profile.unionCode.consensus ?? '',
        workingTitle: 'Laboratory Assistant',
      },
    });
  }),

  // Every standard, and one by title. Registered before :slug, which would otherwise match them.
  http.get('/api/standards', () =>
    HttpResponse.json<{ standards: StandardRow[] }>({
      standards: [
        { blank: false, classSlug: '009605-lab-ast-1', classTitle: 'Lab Ast 1', code: '009605', flsa: 'Non-Exempt', grade: 'Grade 19', how: 'title', jobTitle: 'Lab Ast 1', keyResponsibilities: 4, onPayroll: true, supersededBy: null, title: sampleStandard.longTitle, union: 'TX' },
        { blank: true, classSlug: null, classTitle: null, code: '004501', flsa: 'Exempt', grade: 'Grade 20', how: 'hand', jobTitle: 'Acad Achievement Cnslr 3', keyResponsibilities: 0, onPayroll: true, supersededBy: null, title: 'Academic Achievement Counselor 3', union: '' },
        { blank: false, classSlug: null, classTitle: null, code: null, flsa: '', grade: '', how: null, jobTitle: null, keyResponsibilities: 3, onPayroll: false, supersededBy: null, title: 'Systemwide Academic Personnel Analyst 3', union: '' },
      ],
    })
  ),

  http.get('/api/standards/by-title', ({ request }) =>
    new URL(request.url).searchParams.get('title') === sampleStandard.longTitle
      ? HttpResponse.json(sampleStandard)
      : HttpResponse.json({ message: 'No standard by that title.' }, { status: 404 })
  ),

  http.get('/api/standards/:slug', ({ params }) =>
    HttpResponse.json(String(params.slug) === STANDARD_SLUG ? sampleStandard : null)
  ),

  http.get('/api/fit/misfits', ({ request }) => {
    const threshold = Number(new URL(request.url).searchParams.get('threshold') ?? 90);
    return HttpResponse.json(misfitsFor(threshold));
  }),

  http.post('/api/intake/match', async ({ request }) => {
    const { request: text } = (await request.json()) as IntakeRequest;
    await delay(400);
    if (!text.trim()) {
      return HttpResponse.json({ message: 'Describe the role first.' }, { status: 400 });
    }
    return HttpResponse.json<IntakeResponse>({
      matches: profiles.slice(0, 2).map((p, i) => ({
        confidence: i === 0 ? 86 : 41,
        rationale:
          i === 0
            ? 'The described sample handling and result logging match this class’s core responsibilities.'
            : 'Overlaps on field work but sits at a higher level of independence.',
        slug: p.slug,
        title: p.title,
        ucJobCode: p.ucJobCode,
      })),
    });
  }),

  http.post('/api/classify/extract', async () => {
    await delay(500);
    return HttpResponse.json<ExtractResponse>({
      filename: 'PD_Evaluation_Analyst_final.xlsx',
      kind: 'xlsx',
      note: 'Position Description workbook — read the “New Recruitment” sheet.',
      // Not ingested, which is the corpus-gap case the UI must name correctly.
      proposed: { code: '7399', ingested: false, title: 'Project Policy Analyst 4' },
      text: [
        'Working Title: Evaluation Analyst',
        'Supervises other employees: no',
        '',
        'Job Summary:',
        'Designs survey instruments, cleans and analyses study datasets, and reports findings to principal investigators.',
        '',
        'Essential Responsibilities:',
        '85% ANALYSIS',
        '  - Builds and validates survey instruments.',
        '  - Cleans and analyses study datasets.',
        '15% OTHER DUTIES AS ASSIGNED',
        '  - Attends programme meetings.',
      ].join('\n'),
    });
  }),

  http.post('/api/classify', async ({ request }) => {
    const body = (await request.json()) as ClassifyRequest;
    await delay(700);
    if (!body.description.trim()) {
      return HttpResponse.json(
        { message: 'Paste a description or upload a file first.' },
        { status: 400 }
      );
    }
    return HttpResponse.json<ClassifyResponse>({
      distilled: {
        education: [],
        experience: [],
        functions: [
          { duties: ['Analyzes program outcome data.'], name: 'ANALYSIS', pctTime: 90 },
          { duties: ['Other duties as assigned.'], name: 'OTHER DUTIES AS ASSIGNED', pctTime: 10 },
        ],
        ksas: [],
        source: 'text',
        summary: 'Evaluates program outcomes.',
        supervises: 'no',
        workingTitle: 'Evaluation Analyst',
      },
      filedUnder: '006256',
      matches: profiles.slice(0, 2).map((p, i) => ({
        confidence: i === 0 ? 86 : 44,
        coveredPct: i === 0 ? 78 : 41,
        inClass: p.envelope?.keyResponsibilities.slice(0, 2).map((r) => r.functionName) ?? [],
        levelFit: i === 0 ? 'at' : 'below',
        levelNote:
          i === 0
            ? 'The independence described matches the journey level for this class.'
            : 'The described autonomy exceeds this class’s scope.',
        outOfClass: ['SURVEY INSTRUMENT DESIGN'],
        rationale:
          i === 0
            ? 'Dataset preparation and statistical reporting are this class’s core work.'
            : 'Shares the reporting element but not the analytical depth.',
        slug: p.slug,
        title: p.title,
        ucJobCode: p.ucJobCode,
      })),
      verdict: 'clear',
      verdictNote:
        'One class fits clearly, with a small amount of work that falls outside it.',
    });
  }),

  // No production address for the workforce management tool yet.
  http.get('/api/links', () => HttpResponse.json({ wfmUrl: null })),

  // The unit's proposed code, assessed after the ranking in its own request.
  http.post('/api/classify/proposed', async ({ request }) => {
    const body = (await request.json()) as ClassifyProposedRequest;
    await delay(600);
    return HttpResponse.json({
      proposed: {
        basis: 'standard',
        code: body.proposedCode,
        contradicts: [
          {
            evidence: 'reports findings to principal investigators',
            point: 'No policy analysis or programme administration is described.',
          },
        ],
        fits: 'partly',
        missing: ['Policy development', 'Programme budget responsibility'],
        summary:
          'The description supports analytical work but not the policy and programme scope this class expects.',
        supports: ['Independent analysis of complex data'],
        title: 'Project Policy Analyst 4',
      },
    });
  }),

  http.post('/api/classify/start-jd', async ({ request }) => {
    const { slug } = (await request.json()) as ClassifyStartRequest;
    await delay(900);
    return HttpResponse.json<FitRewriteResponse>({
      authoredJdId: 1001,
      carriedDuties: 1,
      droppedFunctions: 0,
      keptFunctions: 2,
      matchedDuties: 1,
      outside: [],
      slug,
      title: profiles.find((p) => p.slug === slug)?.title ?? slug,
    });
  }),

  http.post('/api/build/better-fit', async () => {
    await delay(700);
    return HttpResponse.json<BetterFitResponse>({
      rationale: 'The kept work and additions are typical of this class.',
      suggestedClass: '',
      suggestedSlug: '',
    });
  }),

  http.get('/api/build/departments', () =>
    HttpResponse.json<{ departments: DepartmentOption[] }>({
      departments: [
        { code: '030045', name: 'Animal Science' },
        { code: '030302', name: 'Entomology/Nematology' },
        { code: '030300', name: 'Plant Pathology' },
        { code: '030003', name: 'Plant Sciences' },
      ],
    })
  ),

  http.post('/api/build/check', async ({ request }) => {
    const body = (await request.json()) as BuildRequest;
    await delay(500);
    const many = body.addedItems.length > 2;
    // Like the server: every addition, edit and rewritten summary comes back with its verdict.
    const verdict: EnvelopeCheckResponse['verdict'] = many ? 'out_of_envelope' : 'in_envelope';
    const changes: CheckedChange[] = [
      ...body.addedItems.map((text) => ({ kind: 'added' as const, original: null, reason: '', text, verdict })),
      ...(body.editedItems ?? []).map((e) => ({ kind: 'edited' as const, original: e.original, reason: '', text: e.text, verdict })),
      ...(body.jobSummary ? [{ kind: 'summary' as const, original: null, reason: '', text: body.jobSummary, verdict }] : []),
    ];
    return HttpResponse.json<EnvelopeCheckResponse>({
      betterFitChecked: false,
      changes,
      matchedSignals: many ? ['Supervises other staff', 'Sets unit budget'] : [],
      rationale: many
        ? 'The additions describe supervisory and budget responsibility, which belong to a higher class.'
        : 'The additions stay within the normal scope of this class.',
      suggestedClass: many ? profiles[1].title : '',
      suggestedRationale: '',
      suggestedSlug: many ? profiles[1].slug : '',
      verdict: many ? 'out_of_envelope' : 'in_envelope',
    });
  }),

  http.post('/api/build/assemble', async ({ request }) => {
    const body = (await request.json()) as BuildRequest;
    const profile = profileOf(body.slug);
    await delay(900);
    const authoredJdId = body.authoredJdId ?? savedJds.length + 1;
    const envelope = profile?.envelope;

    // Percentages are recomputed server-side to sum to 100. Mirrored here so the UI is
    // exercised against a total that actually balances.
    const kept = body.keptResponsibilities.filter((r) => r.duties.length > 0);
    const rawTotal = kept.reduce((sum, r) => sum + r.pctTime, 0) || 1;
    const normalised = kept.map((r, i) => ({
      ...r,
      pctTime:
        i === kept.length - 1
          ? 100 - kept.slice(0, -1).reduce((s, x) => s + Math.round((x.pctTime / rawTotal) * 100), 0)
          : Math.round((r.pctTime / rawTotal) * 100),
    }));

    const unallocatedPct = 100 - normalised.reduce((sum, r) => sum + r.pctTime, 0);

    const assembled: AssembledJd = {
      authoredJdId,
      bargainingUnit: profile?.unionCode.consensus ?? null,
      canPublish: unallocatedPct === 0,
      complianceEdits: [
        {
          after: 'Lifts up to 25 pounds, with or without reasonable accommodation.',
          before: 'Must be able to lift 25 pounds.',
          reason: 'Physical requirements are framed with reasonable-accommodation language.',
          section: 'physicalRequirements[0]',
          source: 'rule',
        },
      ],
      corpusNote: 'Added to this class’s corpus. It counts the next time the class is rebuilt.',
      department: body.department,
      flsaStatus: profile?.flsaStatus.consensus ?? null,
      fromEnvelope: body.addedItems.length === 0,
      inCorpus: true,
      jd: {
        conditionsOfEmployment: envelope?.conditionsOfEmployment ?? [],
        education: body.keptEducation,
        jobSummary:
          envelope?.summary ??
          'Supports the unit by performing the responsibilities described below.',
        keyResponsibilities: normalised,
        licensesCertifications: body.keptCerts,
        minKSA: body.keptMinKSA,
        physicalRequirements: envelope?.physicalRequirements ?? [],
        prefKSA: body.keptPrefKSA,
        workEnvironment: body.keptWorkEnvironment,
        workExperience: body.keptWorkExperience,
      },
      salaryGrade: profile?.salaryGrade.consensus ?? null,
      slug: body.slug,
      status: unallocatedPct === 0 ? 'ready' : 'draft',
      title: profile?.title ?? '',
      ucJobCode: profile?.ucJobCode ?? '',
      unallocatedPct,
      workingTitle: body.workingTitle || (profile?.title ?? ''),
    };
    const saved: SavedJd = {
      ...assembled,
      assembled: true,
      authorAdditions: body.addedItems,
      createdAt: new Date().toISOString(),
      createdBy: 'Mock Admin',
      draftState: body.draftState ?? null,
      notes: body.notes,
      shareKey: null,
      updatedAt: new Date().toISOString(),
    };
    savedJds = [...savedJds.filter((j) => j.authoredJdId !== authoredJdId), saved];
    return HttpResponse.json<AssembledJd>(assembled);
  }),

  http.post('/api/envelope/save', async ({ request }) => {
    const body = (await request.json()) as { slug: string };
    await delay(400);
    return HttpResponse.json({ ok: true as const, slug: body.slug });
  }),

  http.post('/api/envelope/coverage', async () => {
    await delay(600);
    return HttpResponse.json<CoverageReport>(
      profiles[0].__coverage ?? { meanCoverage: 0, n: 0, perJd: [], wellCoveredPct: 0 }
    );
  }),

  http.post('/api/fit/suggest', async () => {
    await delay(600);
    return HttpResponse.json<FitSuggestResponse>({
      matches: [
        {
          confidence: 74,
          rationale: 'The event-coordination work is central to this class rather than incidental.',
          slug: profiles[1].slug,
          title: profiles[1].title,
          ucJobCode: profiles[1].ucJobCode,
        },
      ],
    });
  }),

  http.get('/api/admin/ingest/pending', () =>
    HttpResponse.json({
      configured: true,
      pending: [
        { code: '006256', fileCount: 9, replacesStarter: false, slug: '006256-rsch-data-anl-2', title: 'Rsch Data Anl 2' },
      ],
    })
  ),

  http.post('/api/admin/ingest/class', async () => {
    await delay(1200);
    return HttpResponse.json({ ok: true });
  }),

  http.post('/api/admin/standards/upload', async () => {
    await delay(700);
    return HttpResponse.json<StandardsUploadResponse>({
      added: 3,
      files: [{ error: null, fileName: 'Job Standard_SideBySide.xlsx', result: 'added', standards: 3 }],
      linkedCount: 19,
      total: 217,
      totalClasses: 65,
      uncodedSample: [],
      updated: 0,
    });
  }),

  http.post('/api/admin/standards/ingest', async () => {
    await delay(900);
    return HttpResponse.json<StandardsIngestResponse>({
      ambiguousCount: 0,
      coded: 187,
      count: 214,
      linkedCount: 19,
      linkedSample: ['Laboratory Assistant 1', 'Agriculture Manager 1'],
      sample: ['Laboratory Assistant 1', 'Laboratory Assistant 2'],
      totalClasses: 65,
      uncodedSample: ['Systemwide Academic Personnel Analyst 3'],
    });
  }),

  http.get('/api/admin/uploads/pending', () =>
    HttpResponse.json<UploadedPendingResponse>({ classes: [] })
  ),

  http.post('/api/admin/uploads/ingest', async () => {
    await delay(900);
    return HttpResponse.json({ ok: true });
  }),

  http.get('/api/admin/analytics', () =>
    HttpResponse.json<AnalyticsReport>({
      classes: {
        envelopeMatch: [
          { classes: 40, label: '90–100% of JDs well covered' },
          { classes: 12, label: '70–89%' },
          { classes: 5, label: '50–69%' },
          { classes: 3, label: 'Under 50%' },
          { classes: 5, label: 'No coverage data' },
        ],
        lowestMatch: profiles.slice(0, 2).map((p) => ({
          jds: p.corpusSize,
          meanCoverage: p.__coverage?.meanCoverage ?? 0,
          slug: p.slug,
          title: p.title,
          wellCoveredPct: p.__coverage?.wellCoveredPct ?? 0,
        })),
        mostAuthored: [{ count: 3, slug: profiles[0].slug, title: profiles[0].title, ucJobCode: profiles[0].ucJobCode }],
        neverUsed: profiles.slice(1).map((p) => ({ count: p.corpusSize, slug: p.slug, title: p.title, ucJobCode: p.ucJobCode })),
        totalClasses: profiles.length,
      },
      usage: {
        active30Days: 4,
        active7Days: 2,
        draft: 1,
        jdsSaved: 5,
        perWeek: Array.from({ length: 12 }, (_, i) => ({
          count: [0, 1, 0, 2, 1, 0, 0, 3, 1, 2, 0, 1][i],
          weekOf: new Date(Date.UTC(2026, 6, 13 + 7 * i)).toISOString().slice(0, 10),
        })),
        ready: 4,
        users: 6,
      },
    })
  ),

  http.get('/api/admin/settings/security', () =>
    HttpResponse.json<SecurityStatus>({ databaseEncryptedAtRest: true })
  ),

  http.get('/api/admin/settings/ai-calls', () => HttpResponse.json({ calls: [] })),

  // AI usage: nobody has used the AI yet; the configured model is listed at the default price.
  http.get('/api/admin/ai-usage', ({ request }) =>
    HttpResponse.json({
      days: Number(new URL(request.url).searchParams.get('days') ?? 30),
      models: [
        {
          calls: 0,
          cost: 0,
          inputTokens: 0,
          model: 'gpt-6-luna',
          outputTokens: 0,
          price: { inputPerMillion: 2, isDefault: true, outputPerMillion: 2 },
          provider: 'AzureOpenAi',
        },
      ],
      totals: { calls: 0, cost: 0, inputTokens: 0, outputTokens: 0 },
      users: [],
    })
  ),

  http.get('/api/admin/settings/api-key', () =>
    HttpResponse.json<ApiKeyStatus>({
      ...mockKeyStatus,
      configurationHasKey: true,
      lastFour: 'cfg1',
      source: 'configuration',
      storedKeyUnreadable: false,
      updatedAt: null,
      updatedBy: null,
    })
  ),

  http.put('/api/admin/settings/api-key', async ({ request }) => {
    const { key } = (await request.json()) as { key: string };
    await delay(600);
    return HttpResponse.json<ApiKeyStatus>({
      ...mockKeyStatus,
      configurationHasKey: true,
      lastFour: key.slice(-4),
      source: 'app',
      storedKeyUnreadable: false,
      updatedAt: new Date().toISOString(),
      updatedBy: 'Mock Admin',
    });
  }),

  http.delete('/api/admin/settings/api-key', () =>
    HttpResponse.json<ApiKeyStatus>({
      ...mockKeyStatus,
      configurationHasKey: true,
      lastFour: 'cfg1',
      source: 'configuration',
      storedKeyUnreadable: false,
      updatedAt: null,
      updatedBy: null,
    })
  ),

  http.get('/api/admin/admins', () =>
    HttpResponse.json<AdminsResponse>({
      admins: [
        {
          displayName: 'Mock Admin',
          fromConfiguration: true,
          grantedAt: null,
          grantedBy: null,
          lastSeenAt: new Date().toISOString(),
          loginId: 'mockadmin',
          permanent: false,
        },
      ],
      canSetPermanent: true,
    })
  ),

  http.post('/api/admin/admins', async ({ request }) => {
    const { loginId } = (await request.json()) as { loginId: string };
    return HttpResponse.json({ loginId: loginId.trim().toLowerCase() });
  }),

  http.delete('/api/admin/admins/:loginId', () => HttpResponse.json({ ok: true as const })),

  http.put('/api/admin/admins/:loginId/permanent', () => HttpResponse.json({ ok: true as const })),

  http.post('/api/admin/bootstrap', async ({ request }) => {
    const { title } = (await request.json()) as { title: string };
    await delay(900);
    return HttpResponse.json<BootstrapCreateResponse>({
      envelopeSource: 'standard',
      slug: `004501-${title.toLowerCase().replaceAll(/[^\da-z]+/g, '-')}`,
      title,
      ucJobCode: '004501',
    });
  }),

  http.get('/api/admin/supersessions/retire', async () => {
    await delay(500);
    return HttpResponse.json<RetirementResult>({
      profiles: [
        {
          action: 'reidentify',
          authoredJds: 0,
          code: '100709',
          corpusJds: 3,
          needsRebuild: false,
          slug: '100709-widget-anl-3',
          successorCode: '100183',
          successorSlug: '100183-widget-anl-3-cx',
          successorTitle: 'Widget Anl 3 Cx',
          title: 'Widget Anl 3',
        },
      ],
      refiledJds: 3,
    });
  }),

  http.post('/api/admin/supersessions/retire', async () => {
    await delay(700);
    return HttpResponse.json<RetirementResult>({ profiles: [], refiledJds: 0 });
  }),

  http.get('/api/admin/standards/matches', () =>
    HttpResponse.json<StandardMatchReview>({
      confirmed: [],
      unmatched: [
        {
          standardTitle: 'Admissions Reqruitment Supervisor 2',
          suggestions: [{ active: true, score: 0.82, title: 'ADMISSIONS RECRMT SUPV 2', ucJobCode: '004512' }],
        },
      ],
      withoutSuggestion: 0,
    })
  ),

  // Titles and codes from the public UC title reference; the JD counts are invented.
  http.get('/api/admin/union-successors', () =>
    HttpResponse.json<UnionSuccessorReview>({
      confirmed: [],
      dismissed: [],
      items: [
        {
          active: true,
          code: '005726',
          grandfathered: false,
          jds: 4,
          latestUnionJdAt: '2026-12-10T17:00:00Z',
          suggestions: [
            { active: true, code: '004464', jds: 2, sameTitle: true, score: 1, title: 'BEH HEALTH PSYCHTRC PROFL 4 HX' },
          ],
          title: 'BEH HEALTH PSYCHIATRIC PROFL 4',
          unionJds: 1,
          units: ['HX'],
        },
      ],
    })
  ),

  http.post('/api/admin/union-successors', () => HttpResponse.json({ ok: true })),
  http.post('/api/admin/union-successors/undo', () => HttpResponse.json({ ok: true })),

  // Synthetic job descriptions: the shape of corpus records, none of their content.
  http.get('/api/admin/corpus/jds', () =>
    HttpResponse.json<{ jds: CorpusJdRow[] }>({
      jds: [
        { addedAt: '2026-10-12T17:00:00Z', classSlug: '009605-lab-ast-1', classTitle: 'Lab Ast 1', departmentName: 'Plant Sciences', duties: 9, functions: 3, id: 2, origin: 'imported', pctTotal: 100, pending: true, sourceFile: 'import/document-2', ucJobCode: '009605', ucJobTitle: 'LAB AST 1', workingTitle: 'Greenhouse Technician' },
        { addedAt: null, classSlug: '009605-lab-ast-1', classTitle: 'Lab Ast 1', departmentName: 'Animal Science', duties: 12, functions: 4, id: 1, origin: 'export', pctTotal: 100, pending: false, sourceFile: 'Sample Class/JD-001.HTML', ucJobCode: '009605', ucJobTitle: 'LAB AST 1', workingTitle: 'Laboratory Assistant' },
      ],
    })
  ),

  http.get('/api/admin/corpus/jds/:id', ({ params }) =>
    HttpResponse.json<CorpusJdDetail>({
      addedAt: '2026-10-12T17:00:00Z',
      classSlug: '009605-lab-ast-1',
      classTitle: 'Lab Ast 1',
      id: Number(params.id),
      origin: 'imported',
      pending: true,
      record: {
        conditionsOfEmployment: ['Must pass a background check.'],
        departmentName: 'Plant Sciences',
        division: 'College',
        flsaStatus: 'Non-Exempt',
        jobSummary: 'Supports plant research in the greenhouse.',
        leads: false,
        qualifications: {
          education: '',
          ksaMin: ['Experience caring for plants.'],
          ksaPref: ['Pesticide applicator certificate.'],
          licenses: [],
          minExperience: [],
        },
        responsibilities: [
          { duties: ['Waters and feeds plants daily.', 'Records growth measurements.'], functionName: 'PLANT CARE', pct: 60 },
          { duties: ['Keeps the greenhouse log.'], functionName: 'RECORDS', pct: 40 },
        ],
        salaryGrade: 'Grade 17',
        sourceFile: 'import/document-2',
        supervises: false,
        ucJobCode: '009605',
        ucJobTitle: 'LAB AST 1',
        unionCode: 'TX',
        workEnvironment: [],
        workingTitle: 'Greenhouse Technician',
      },
    })
  ),

  http.get('/api/admin/codes/ct-listing', () => HttpResponse.json({ codes: 0, importedAt: null })),
  http.get('/api/admin/codes/salary-scale', () => HttpResponse.json({ grades: [], importedAt: null })),
  http.get('/api/vrf/salary-range', () => HttpResponse.json({ range: null })),
  http.post('/api/reports', () => HttpResponse.json({ sent: true })),
  http.get('/api/admin/reports/open-count', () => HttpResponse.json({ open: 0 })),
  http.get('/api/admin/reports', () => HttpResponse.json({ open: 0, reports: [] })),
  http.get('/api/admin/access', () => HttpResponse.json({ approved: [], waiting: [] })),

  http.get('/api/admin/package/info', () => HttpResponse.json({ acceptsRealData: true, acceptsScrubbed: true })),
  http.get('/api/admin/personal-info', () =>
    HttpResponse.json({
      applied: false, lines: [], pdfFiles: 0, skipped: [], textFiles: 0, textLines: 0, wordAuthorsOnly: 0, wordFiles: 0,
    })
  ),

  http.post('/api/admin/codes/:code/active', async ({ params, request }) => {
    const { active } = (await request.json()) as { active: boolean };
    return HttpResponse.json<CodeActivityResult>({ active, code: String(params.code), onPayroll: !active, supersessionChanges: [] });
  }),

  http.get('/api/admin/jobs', ({ request }) => {
    const scope = (new URL(request.url).searchParams.get('scope') ?? 'active') as JobsScope;
    const jobs: JobRow[] = [
      { active: true, class: { corpusSize: 155, envelopeSource: 'claude', slug: '009605-lab-ast-1', title: 'Lab Ast 1' }, code: '009605', family: 'Research', grade: 'Grade 17', onPayroll: true, site: null, standard: null, supersededBy: null, title: 'Lab Ast 1' },
      { active: true, class: null, code: '004501', family: 'Student Services', grade: 'Grade 20', onPayroll: true, site: null, standard: { how: 'title', title: 'Academic Achievement Counselor 3' }, supersededBy: null, title: 'Acad Achievement Cnslr 3' },
      { active: true, class: null, code: '006536', family: null, grade: null, onPayroll: true, site: 'Health Center', standard: null, supersededBy: null, title: 'Social Work HC Supv 2' },
      { active: false, class: null, code: '000685', family: 'Finance', grade: null, onPayroll: false, site: null, standard: { how: 'hand', title: 'Accounting Manager 1' }, supersededBy: null, title: 'Accounting Mgr 1' },
    ];
    return HttpResponse.json<JobsResponse>({
      jobs: jobs.filter((j) => (scope === 'all' ? true : scope === 'active' ? j.active : !j.active)),
      scope,
    });
  }),

  http.get('/api/admin/bootstrap/candidates', async () => {
    await delay(700);
    return HttpResponse.json<BootstrapResponse>({
      candidates: [
        {
          code: '004501',
          family: 'Student Services',
          function: 'Academic Advising',
          grade: 'Grade 20',
          title: 'Academic Achievement Counselor 3',
        },
      ],
      noCodeMatch: 0,
      notOnPayroll: 0,
    });
  }),
];
