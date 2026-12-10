import { renderRoute, setupRouteTest } from '@/test/renderRoute.tsx';
import { testServer } from '@/test/mswUtils.ts';
import type { SavedJd, SharedJdPreview } from '@/lib/contracts.ts';
import { screen, waitFor } from '@testing-library/react';
import { userEvent } from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';

const KEY = '00000000-0000-0000-0000-000000000001';

// Synthetic: the shape of a shared JD, none of a real one's content.
const shared: SharedJdPreview = {
  classTitle: 'Lab Ast 1',
  department: 'Plant Sciences',
  responsibilities: [{ duties: ['Waters the tomato trials daily.'], functionName: 'Plant care', pct: 100 }],
  sections: [{ items: ['Pesticide applicator certificate'], label: 'Licenses and certifications' }],
  slug: '009605-lab-ast-1',
  summary: 'Runs the teaching greenhouse.',
  ucJobCode: '009605',
  workingTitle: 'Greenhouse Assistant',
};

// The reader's own copy, as the builder loads it.
const copy: SavedJd = {
  assembled: false,
  authorAdditions: [],
  authoredJdId: 12,
  bargainingUnit: null,
  canPublish: false,
  complianceEdits: [],
  corpusNote: '',
  createdAt: '2026-12-10T00:00:00Z',
  createdBy: 'Sample User',
  department: 'Plant Sciences',
  draftState: null,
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
  slug: '009605-lab-ast-1',
  status: 'draft',
  title: 'Lab Ast 1',
  ucJobCode: '009605',
  unallocatedPct: 0,
  updatedAt: '2026-12-10T00:00:00Z',
  workingTitle: 'Greenhouse Assistant',
};

describe('a JD shared by link', () => {
  setupRouteTest();

  it('shows the JD, and working from it saves a copy and opens it in the builder', async () => {
    const user = userEvent.setup();
    let copied = false;
    testServer.use(
      http.get(`/api/jds/shared/${KEY}`, () => HttpResponse.json(shared)),
      http.post(`/api/jds/shared/${KEY}/copy`, () => {
        copied = true;
        return HttpResponse.json({ authoredJdId: 12, slug: '009605-lab-ast-1' });
      }),
      http.get('/api/jds/12', () => HttpResponse.json(copy))
    );
    renderRoute({ initialPath: `/shared/${KEY}` });

    const jd = await screen.findByTestId('shared-jd');
    expect(screen.getByRole('heading', { name: 'Greenhouse Assistant' })).toBeInTheDocument();
    expect(jd).toHaveTextContent('100% Plant care');
    expect(jd).toHaveTextContent('Waters the tomato trials daily.');
    expect(jd).toHaveTextContent('Pesticide applicator certificate');

    await user.click(screen.getByRole('button', { name: 'Work from this JD' }));
    await waitFor(() => expect(copied).toBe(true));
    await screen.findByTestId('duties-intro');
  });

  it('says so when the link no longer works', async () => {
    testServer.use(
      http.get(`/api/jds/shared/${KEY}`, () =>
        HttpResponse.json({ message: 'This link no longer works — the JD’s author may have stopped sharing it.' }, { status: 404 })
      )
    );
    renderRoute({ initialPath: `/shared/${KEY}` });

    expect(await screen.findByRole('alert')).toHaveTextContent('This link no longer works');
  });
});
