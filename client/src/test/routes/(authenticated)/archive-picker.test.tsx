import { renderRoute, setupRouteTest } from '@/test/renderRoute.tsx';
import { testServer } from '@/test/mswUtils.ts';
import type { ArchivedJd, SavedJd } from '@/lib/contracts.ts';
import { screen, waitFor, within } from '@testing-library/react';
import { userEvent } from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { describe, expect, it, vi } from 'vitest';

const SLUG = '009605-lab-ast-1';

// Synthetic: the shape of a class's archived JDs, none of their content.
const archived: ArchivedJd[] = [
  {
    department: 'Plant Sciences',
    id: 1,
    origin: 'export',
    responsibilities: [
      { duties: ['Waters the tomato trials daily.', 'Logs greenhouse temperatures.'], functionName: 'Plant care', pct: 70 },
      { duties: ['Orders potting supplies.'], functionName: 'Supplies', pct: 30 },
    ],
    summary: 'Runs the teaching greenhouse.',
    workingTitle: 'Greenhouse Assistant',
  },
  {
    department: 'Entomology',
    id: 2,
    origin: 'imported',
    responsibilities: [{ duties: ['Rears insect colonies.'], functionName: 'Colonies', pct: 100 }],
    summary: 'Maintains insect colonies.',
    workingTitle: 'Insectary Assistant',
  },
];

const withArchive = () =>
  testServer.use(http.get(`/api/classes/${SLUG}/archive`, () => HttpResponse.json({ jds: archived })));

const draft = (): SavedJd => ({
  assembled: false,
  authorAdditions: [],
  authoredJdId: 91,
  bargainingUnit: null,
  canPublish: false,
  complianceEdits: [],
  corpusNote: '',
  createdAt: '2026-10-21T00:00:00Z',
  createdBy: 'Sample User',
  department: 'Plant Sciences',
  draftState: {
    certs: [],
    department: 'Plant Sciences',
    education: [],
    minKSA: [],
    notes: '',
    prefKSA: [],
    resps: [
      {
        draft: '',
        duties: [{ added: true, kept: true, text: 'Waters the tomato trials daily.' }],
        functionKept: true,
        functionName: 'Plant care',
        pctTime: 100,
      },
    ],
    summary: 'Runs the teaching greenhouse.',
    version: 1,
    workEnv: [],
    workExp: [],
    workingTitle: 'Greenhouse Assistant',
  },
  flsaStatus: null,
  fromEnvelope: false,
  inCorpus: false,
  jd: {
    conditionsOfEmployment: [],
    education: [],
    jobSummary: '',
    keyResponsibilities: [],
    licensesCertifications: [],
    minKSA: [],
    physicalRequirements: [],
    prefKSA: [],
    workEnvironment: [],
    workExperience: [],
  },
  notes: '',
  salaryGrade: null,
  shareKey: null,
  slug: SLUG,
  status: 'draft',
  title: 'Lab Ast 1',
  ucJobCode: '009605',
  unallocatedPct: 0,
  updatedAt: '2026-10-21T00:00:00Z',
  workingTitle: 'Greenhouse Assistant',
});

describe('working from one of the JDs the class was built from', () => {
  setupRouteTest();

  it('shows the badge as plain text when the class has no archived JDs', async () => {
    renderRoute({ initialPath: `/class/${SLUG}` });

    await screen.findByTestId('duties-intro');
    expect(screen.getByText(/^Built from \d+ job descriptions?$/)).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /^Built from/ })).not.toBeInTheDocument();
  });

  it('lists the class’s JDs by working title, searches their wording, and previews one', async () => {
    const user = userEvent.setup();
    withArchive();
    renderRoute({ initialPath: `/class/${SLUG}` });

    await user.click(await screen.findByRole('button', { name: /^Built from \d+ job descriptions?: see them, and work from one$/ }));
    const list = screen.getByTestId('archive-list');
    expect(within(list).getAllByRole('button').map((b) => b.textContent)).toEqual([
      expect.stringContaining('Greenhouse Assistant'),
      expect.stringContaining('Insectary Assistant'),
    ]);
    expect(list).toHaveTextContent('HRTMS');

    // Search reaches the duties' wording, not just the title.
    await user.type(screen.getByRole('searchbox', { name: 'Search archived job descriptions' }), 'potting');
    expect(within(list).getAllByRole('button')).toHaveLength(1);

    await user.click(within(list).getByRole('button', { name: /Greenhouse Assistant/ }));
    const preview = screen.getByTestId('archive-preview');
    expect(preview).toHaveTextContent('Runs the teaching greenhouse.');
    expect(preview).toHaveTextContent('70% Plant care');
    expect(preview).toHaveTextContent('Orders potting supplies.');
    expect(preview).not.toHaveTextContent('00000001');
    // A JD already in the corpus was cleaned when it was added.
    expect(within(screen.getByRole('dialog')).getByTestId('no-personal-info')).toHaveTextContent(/were removed from each JD when it was added\.$/);

    expect(screen.queryByTestId('titles-only')).not.toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Close' }));
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
  });

  it('says when a JD lists its responsibilities by title only, and that the class’s duties fill them in', async () => {
    const user = userEvent.setup();
    testServer.use(
      http.get(`/api/classes/${SLUG}/archive`, () =>
        HttpResponse.json({
          jds: [
            {
              ...archived[0],
              responsibilities: [
                { duties: [], functionName: 'PLANT CARE', pct: 70 },
                { duties: [], functionName: 'SUPPLIES', pct: 30 },
              ],
            },
          ],
        })
      )
    );
    renderRoute({ initialPath: `/class/${SLUG}` });

    await user.click(await screen.findByRole('button', { name: /^Built from \d+ job descriptions?: see them, and work from one$/ }));
    await user.click(within(screen.getByTestId('archive-list')).getByRole('button', { name: /Greenhouse Assistant/ }));

    expect(screen.getByTestId('titles-only')).toHaveTextContent(
      "Lists its responsibilities by title only. Working from it fills in this class's duties under each, for you to edit."
    );
  });

  it('works from the chosen JD: a draft with its duties and summary opens in the builder', async () => {
    const user = userEvent.setup();
    let sent: { id: number } | null = null;
    withArchive();
    testServer.use(
      http.post(`/api/classes/${SLUG}/archive/start`, async ({ request }) => {
        sent = (await request.json()) as { id: number };
        return HttpResponse.json({
          authoredJdId: 91,
          carriedDuties: 1,
          droppedFunctions: 0,
          keptFunctions: 1,
          matchedDuties: 0,
          outside: [],
          slug: SLUG,
          title: 'Lab Ast 1',
        });
      }),
      http.get('/api/jds/91', () => HttpResponse.json(draft()))
    );
    renderRoute({ initialPath: `/class/${SLUG}` });

    await user.click(await screen.findByRole('button', { name: /^Built from \d+ job descriptions?: see them, and work from one$/ }));
    await user.click(within(screen.getByTestId('archive-list')).getByRole('button', { name: /Greenhouse Assistant/ }));
    await user.click(screen.getByRole('button', { name: 'Work from this JD' }));

    await waitFor(() => expect(screen.getByRole('textbox', { name: 'Job summary' })).toHaveValue('Runs the teaching greenhouse.'));
    expect(sent).toEqual({ id: 1 });
    expect(screen.getByDisplayValue('Waters the tomato trials daily.')).toBeInTheDocument();
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
  });

  it('shows why a start failed, and stays open', async () => {
    const user = userEvent.setup();
    withArchive();
    testServer.use(
      http.post(`/api/classes/${SLUG}/archive/start`, () =>
        HttpResponse.json({ message: 'Starting from an archived JD is unavailable — no AI provider is configured.' }, { status: 503 })
      )
    );
    renderRoute({ initialPath: `/class/${SLUG}` });

    await user.click(await screen.findByRole('button', { name: /^Built from \d+ job descriptions?: see them, and work from one$/ }));
    await user.click(within(screen.getByTestId('archive-list')).getByRole('button', { name: /Insectary Assistant/ }));
    await user.click(screen.getByRole('button', { name: 'Work from this JD' }));

    expect(await screen.findByRole('alert')).toHaveTextContent('no AI provider is configured');
    expect(screen.getByRole('dialog')).toBeInTheDocument();
  });

  it('opens a shared link on that JD’s preview, and copies a JD’s link to share', async () => {
    const user = userEvent.setup();
    const writeText = vi.fn().mockResolvedValue(undefined);
    Object.defineProperty(navigator, 'clipboard', { configurable: true, value: { writeText } });
    withArchive();
    renderRoute({ initialPath: `/class/${SLUG}?jd=2` });

    const preview = await screen.findByTestId('archive-preview');
    expect(screen.getByRole('heading', { name: 'Insectary Assistant' })).toBeInTheDocument();
    expect(preview).toHaveTextContent('Rears insect colonies.');

    await user.click(screen.getByRole('button', { name: 'Copy link to share' }));
    expect(writeText).toHaveBeenCalledWith(`${window.location.origin}/class/${SLUG}?jd=2`);
    expect(screen.getByText('Link copied.')).toBeInTheDocument();
  });

  it('opens the list when a shared link names a JD the class doesn’t have', async () => {
    withArchive();
    renderRoute({ initialPath: `/class/${SLUG}?jd=999` });

    expect(await screen.findByTestId('archive-list')).toBeInTheDocument();
  });
});
