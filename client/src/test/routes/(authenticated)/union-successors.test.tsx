import { renderRoute, setupRouteTest } from '@/test/renderRoute.tsx';
import { testServer } from '@/test/mswUtils.ts';
import type { UnionSuccessorReview } from '@/lib/contracts.ts';
import { screen, within } from '@testing-library/react';
import { userEvent } from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';

const spelled = {
  active: true,
  code: '005726',
  grandfathered: false,
  jds: 4,
  latestUnionJdAt: null,
  suggestions: [{ active: true, code: '004464', jds: 2, sameTitle: true, score: 1, title: 'BEH HEALTH PSYCHTRC PROFL 4 HX' }],
  title: 'BEH HEALTH PSYCHIATRIC PROFL 4',
  unionJds: 0,
  units: [],
};

const flagged = {
  active: true,
  code: '007300',
  grandfathered: false,
  jds: 3,
  latestUnionJdAt: '2026-12-10T17:00:00Z',
  suggestions: [],
  title: 'LAB ANL 2',
  unionJds: 1,
  units: ['CX'],
};

const review = (over: Partial<UnionSuccessorReview> = {}): UnionSuccessorReview => ({
  confirmed: [],
  dismissed: [],
  items: [flagged, spelled],
  ...over,
});

/** Serves the review and records every decision posted. */
const serve = (data: UnionSuccessorReview) => {
  const decisions: unknown[] = [];
  testServer.use(
    http.get('/api/admin/union-successors', () => HttpResponse.json(data)),
    http.post('/api/admin/union-successors', async ({ request }) => {
      decisions.push(await request.json());
      return HttpResponse.json({ ok: true });
    })
  );
  return decisions;
};

const item = async (title: string) =>
  (await screen.findByText(title, { exact: false })).closest('li') as HTMLElement;

describe('confirming new union codes', () => {
  setupRouteTest();

  it('shows the same job spelled two ways, and a class flagged by its JDs', async () => {
    serve(review());
    renderRoute({ initialPath: '/backend/standards' });

    expect(await screen.findByTestId('union-successor-summary')).toHaveTextContent('2 classes to review · 0 confirmed');
    const psych = await item('BEH HEALTH PSYCHIATRIC PROFL 4');
    expect(psych).toHaveTextContent('same job, spelled differently');
    expect(psych).toHaveTextContent('004464');

    const lab = await item('LAB ANL 2');
    expect(lab).toHaveTextContent('JDs list CX');
    expect(lab).toHaveTextContent('1 of its 3 JDs lists CX');
    expect(lab).toHaveTextContent('No union code like it in the reference yet');
  });

  it('confirms the code that replaces a class, and says to retire it', async () => {
    const user = userEvent.setup();
    const decisions = serve(review());
    renderRoute({ initialPath: '/backend/standards' });

    await user.click(within(await item('BEH HEALTH PSYCHIATRIC PROFL 4')).getByRole('button', { name: 'Replaces it' }));

    expect(decisions).toEqual([{ fromCode: '005726', match: true, toCode: '004464' }]);
    expect(await screen.findByTestId('union-successor-confirmed')).toHaveTextContent('Retire it below');
  });

  it('stops flagging a class that is not being replaced, or takes a typed code', async () => {
    const user = userEvent.setup();
    const decisions = serve(review());
    renderRoute({ initialPath: '/backend/standards' });

    const lab = await item('LAB ANL 2');
    await user.click(within(lab).getByRole('button', { name: 'Not replaced — stop flagging' }));
    await user.type(within(lab).getByLabelText('Union code for LAB ANL 2'), '005999');
    await user.click(within(lab).getByRole('button', { name: 'Use this code' }));

    expect(decisions).toEqual([
      { fromCode: '007300', match: false, toCode: '' },
      { fromCode: '007300', match: true, toCode: '005999' },
    ]);
  });

  it('says what confirming a grandfathered code does', async () => {
    serve(
      review({
        items: [
          spelled,
          { ...spelled, code: '006377', grandfathered: true, title: 'BEH HEALTH PSYCH PROFL 4 HX GF' },
        ],
      })
    );
    renderRoute({ initialPath: '/backend/standards' });

    const gf = await item('BEH HEALTH PSYCH PROFL 4 HX GF');
    expect(gf).toHaveTextContent('grandfathered');
    expect(within(gf).getByTestId('grandfathered-note')).toHaveTextContent('Its employees keep this code');
    expect(within(await item('BEH HEALTH PSYCHIATRIC PROFL 4')).queryByTestId('grandfathered-note')).toBeNull();
  });

  it('offers no dismissal for a class only titled like a union code', async () => {
    serve(review({ items: [spelled] }));
    renderRoute({ initialPath: '/backend/standards' });

    const psych = await item('BEH HEALTH PSYCHIATRIC PROFL 4');
    expect(within(psych).queryByRole('button', { name: /stop flagging/ })).toBeNull();
    expect(within(psych).getByRole('button', { name: 'None of these' })).toBeInTheDocument();
  });

  it('tells the admin home when there is something to review', async () => {
    serve(review());
    renderRoute({ initialPath: '/backend' });

    expect(await screen.findByTestId('union-successor-notice')).toHaveTextContent(
      '2 classes may have a new union code — 1 because its JDs list a union.'
    );
  });

  it('says nothing on the admin home when there is nothing to review', async () => {
    serve(review({ items: [] }));
    renderRoute({ initialPath: '/backend' });

    await screen.findByRole('heading', { name: 'Envelopes' });
    expect(screen.queryByTestId('union-successor-notice')).toBeNull();
  });
});
