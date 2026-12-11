import { renderRoute, setupRouteTest } from '@/test/renderRoute.tsx';
import { testServer } from '@/test/mswUtils.ts';
import { checkAndContinue, fillDepartment } from '@/test/build.ts';
import type { BuildRequest, SavedJd, SavedJdSummary } from '@/lib/contracts.ts';
import { screen, waitFor } from '@testing-library/react';
import { userEvent } from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { describe, expect, it, vi } from 'vitest';

const summary = (over: Partial<SavedJdSummary>): SavedJdSummary => ({
  assembled: true,
  createdAt: '2026-10-01T00:00:00Z',
  createdBy: 'Sample User',
  department: 'Plant Sciences',
  id: 1,
  slug: '009605-lab-ast-1',
  status: 'ready',
  title: 'Lab Ast 1',
  ucJobCode: '009605',
  unallocatedPct: 0,
  updatedAt: '2026-10-01T00:00:00Z',
  workingTitle: 'Greenhouse Technician',
  ...over,
});

const saved = (over: Partial<SavedJd> = {}): SavedJd => ({
  assembled: true,
  authorAdditions: ['Coordinates the annual plant sale'],
  authoredJdId: 7,
  bargainingUnit: 'TX',
  canPublish: true,
  complianceEdits: [],
  corpusNote: 'Added to this class’s corpus. It counts the next time the class is rebuilt.',
  createdAt: '2026-10-01T00:00:00Z',
  createdBy: 'Sample User',
  department: 'Plant Sciences',
  draftState: null,
  flsaStatus: 'Non-Exempt',
  fromEnvelope: false,
  inCorpus: true,
  jd: {
    conditionsOfEmployment: [],
    education: ['High school diploma'],
    jobSummary: 'Supports greenhouse research.',
    keyResponsibilities: [{ duties: ['Waters plants'], functionName: 'Plant care', pctTime: 100 }],
    licensesCertifications: [],
    minKSA: [],
    physicalRequirements: [],
    prefKSA: [],
    workEnvironment: [],
    workExperience: [],
  },
  notes: 'Replaces a retiring incumbent.',
  salaryGrade: 'STEPS',
  shareKey: null,
  slug: '009605-lab-ast-1',
  status: 'ready',
  title: 'Lab Ast 1',
  ucJobCode: '009605',
  unallocatedPct: 0,
  updatedAt: '2026-10-01T00:00:00Z',
  workingTitle: 'Greenhouse Technician',
  ...over,
});

describe('saved JDs', () => {
  setupRouteTest();

  it('lists my JDs with their status', async () => {
    testServer.use(
      http.get('/api/jds', () =>
        HttpResponse.json({
          jds: [summary({}), summary({ id: 2, status: 'draft', unallocatedPct: 20, workingTitle: 'Field Aide' })],
        })
      )
    );
    renderRoute({ initialPath: '/jds' });

    await screen.findByText('Greenhouse Technician');
    expect(screen.getByText('Ready')).toBeInTheDocument();
    expect(screen.getByText('Draft · 20% unallocated')).toBeInTheDocument();
  });

  it('shows an empty state that says how JDs get saved', async () => {
    testServer.use(http.get('/api/jds', () => HttpResponse.json({ jds: [] })));
    renderRoute({ initialPath: '/jds' });

    await screen.findByText(/it is saved as soon as you assemble it/);
  });

  it('lets an admin switch to everyone’s JDs, and not an author', async () => {
    const user = userEvent.setup();
    const asked: string[] = [];
    testServer.use(
      http.get('/api/jds', ({ request }) => {
        asked.push(new URL(request.url).search);
        return HttpResponse.json({ jds: [summary({ createdBy: 'Someone Else' })] });
      })
    );
    renderRoute({ initialPath: '/jds' });

    await user.click(await screen.findByRole('button', { name: 'Everyone’s' }));
    await screen.findByText(/by Someone Else/);
    expect(asked).toContain('?scope=all');
  });

  it('opens a saved JD with what the author added and their notes', async () => {
    testServer.use(http.get('/api/jds/:id', () => HttpResponse.json(saved())));
    renderRoute({ initialPath: '/jds/7' });

    await screen.findByText('Coordinates the annual plant sale');
    expect(screen.getByText('Replaces a retiring incumbent.')).toBeInTheDocument();
    expect(screen.getByText('Supports greenhouse research.')).toBeInTheDocument();
  });

  it('names the department with its code', async () => {
    testServer.use(http.get('/api/jds/:id', () => HttpResponse.json(saved({ departmentCode: '030003' }))));
    renderRoute({ initialPath: '/jds/7' });

    expect(await screen.findByText(/^Plant Sciences \(030003\) · UC Job Code/)).toBeInTheDocument();
  });

  it('labels the JD, on screen and in print, as written with the help of AI', async () => {
    testServer.use(http.get('/api/jds/:id', () => HttpResponse.json(saved())));
    renderRoute({ initialPath: '/jds/7' });

    expect(await screen.findByTestId('ai-disclosure')).toHaveTextContent(
      'Portions of this document were generated and/or assisted with the use of artificial intelligence (AI) technologies.'
    );
  });

  it('shows a summary the author already rewrote as theirs', async () => {
    testServer.use(http.get('/api/jds/:id', () => HttpResponse.json(saved({ summaryEdited: true }))));
    renderRoute({ initialPath: '/jds/7' });

    expect(await screen.findByTestId('summary-edited')).toHaveTextContent('Written by the author');
  });

  it('assembling saves the JD, and assembling again revises the same one', async () => {
    const user = userEvent.setup();
    const sent: Array<number | null | undefined> = [];
    testServer.use(
      http.post('/api/build/assemble', async ({ request }) => {
        const body = (await request.json()) as BuildRequest;
        sent.push(body.authoredJdId);
        return HttpResponse.json(saved({ authoredJdId: 42 }));
      })
    );
    renderRoute({ initialPath: '/class/009605-lab-ast-1' });

    await fillDepartment(user);
    await checkAndContinue(user);
    await user.click(await screen.findByRole('button', { name: /Assemble the JD/ }));
    expect(await screen.findByTestId('saved-status')).toHaveTextContent('Saved as Ready');
    expect(screen.getByTestId('corpus-note')).toHaveTextContent(/Added to this class’s corpus/);

    // Make changes and assemble again: the second request names the saved record.
    await user.click(screen.getByRole('button', { name: 'Make changes' }));
    await fillDepartment(user);
    await checkAndContinue(user);
    await user.click(await screen.findByRole('button', { name: /Assemble the JD/ }));
    await waitFor(() => expect(sent).toEqual([null, 42]));
  });

  it('sorts by date created, newest or oldest first', async () => {
    const user = userEvent.setup();
    testServer.use(
      http.get('/api/jds', () =>
        HttpResponse.json({
          jds: [
            summary({ createdAt: '2026-09-01T00:00:00Z', id: 1, workingTitle: 'September JD' }),
            summary({ createdAt: '2026-10-01T00:00:00Z', id: 2, workingTitle: 'October JD' }),
          ],
        })
      )
    );
    renderRoute({ initialPath: '/jds' });

    await screen.findByText('October JD');
    const order = () =>
      screen.getAllByText(/(September|October) JD/).map((el) => el.textContent);
    expect(order()).toEqual(['October JD', 'September JD']);

    await user.selectOptions(screen.getByLabelText('Sort by date created'), 'oldest');
    expect(order()).toEqual(['September JD', 'October JD']);
  });

  it('deletes a JD after confirming, and not without', async () => {
    const user = userEvent.setup();
    const deleted: string[] = [];
    let jds = [summary({ id: 5, workingTitle: 'To Delete' })];
    testServer.use(
      http.get('/api/jds', () => HttpResponse.json({ jds })),
      http.delete('/api/jds/:id', ({ params }) => {
        deleted.push(String(params.id));
        jds = [];
        return HttpResponse.json({ ok: true });
      })
    );
    const confirm = vi.spyOn(window, 'confirm').mockReturnValueOnce(false).mockReturnValueOnce(true);
    renderRoute({ initialPath: '/jds' });

    const button = await screen.findByRole('button', { name: 'Delete To Delete' });
    await user.click(button);
    expect(deleted).toEqual([]);

    await user.click(button);
    await screen.findByText(/Nothing saved yet/);
    expect(deleted).toEqual(['5']);
    confirm.mockRestore();
  });

  it('shows my three most recently created JDs on the home page', async () => {
    testServer.use(
      http.get('/api/jds', () =>
        HttpResponse.json({
          jds: [1, 2, 3, 4].map((n) =>
            summary({ createdAt: `2026-09-0${n}T00:00:00Z`, id: n, workingTitle: `JD number ${n}` })
          ),
        })
      )
    );
    renderRoute({ initialPath: '/' });

    await screen.findByText('Your recent JDs');
    await screen.findByText('JD number 4');
    expect(screen.getByText('JD number 3')).toBeInTheDocument();
    expect(screen.getByText('JD number 2')).toBeInTheDocument();
    expect(screen.queryByText('JD number 1')).not.toBeInTheDocument();
  });

  it('says when a JD was assembled straight from the envelope', async () => {
    const user = userEvent.setup();
    testServer.use(
      http.post('/api/build/assemble', () =>
        HttpResponse.json(saved({ authoredJdId: 9, fromEnvelope: true, inCorpus: false }))
      )
    );
    renderRoute({ initialPath: '/class/009605-lab-ast-1' });

    await fillDepartment(user);
    await checkAndContinue(user);
    await user.click(await screen.findByRole('button', { name: /Assemble the JD/ }));

    expect(await screen.findByTestId('from-envelope')).toHaveTextContent(/no AI review was needed/);
  });

  it('shares a finished JD by link, copies it, and stops sharing', async () => {
    const user = userEvent.setup();
    const writeText = vi.fn().mockResolvedValue(undefined);
    Object.defineProperty(navigator, 'clipboard', { configurable: true, value: { writeText } });
    let shareKey: null | string = null;
    const calls: string[] = [];
    testServer.use(
      http.get('/api/jds/:id', () => HttpResponse.json(saved({ canShare: true, shareKey }))),
      http.post('/api/jds/7/share', () => {
        calls.push('share');
        shareKey = '00000000-0000-0000-0000-000000000001';
        return HttpResponse.json({ shareKey });
      }),
      http.delete('/api/jds/7/share', () => {
        calls.push('stop');
        shareKey = null;
        return HttpResponse.json({ ok: true });
      })
    );
    renderRoute({ initialPath: '/jds/7' });

    await user.click(await screen.findByRole('button', { name: 'Share by link' }));
    await user.click(await screen.findByRole('button', { name: 'Copy link' }));
    expect(writeText).toHaveBeenCalledWith(`${window.location.origin}/shared/00000000-0000-0000-0000-000000000001`);

    await user.click(screen.getByRole('button', { name: 'Stop sharing' }));
    expect(await screen.findByRole('button', { name: 'Share by link' })).toBeInTheDocument();
    expect(calls).toEqual(['share', 'stop']);
  });

  it('offers no sharing on a JD the reader can’t share', async () => {
    testServer.use(http.get('/api/jds/:id', () => HttpResponse.json(saved({ canShare: false }))));
    renderRoute({ initialPath: '/jds/7' });

    await screen.findByText('Coordinates the annual plant sale');
    expect(screen.queryByTestId('share-jd')).not.toBeInTheDocument();
  });
});
