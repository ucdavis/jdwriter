import { renderRoute, setupRouteTest } from '@/test/renderRoute.tsx';
import { testServer } from '@/test/mswUtils.ts';
import type { BuildRequest } from '@/lib/contracts.ts';
import { screen, waitFor } from '@testing-library/react';
import { userEvent } from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';

const SLUG = '009605-lab-ast-1';

const department = () => screen.findByLabelText(/^Department(?! code)/);
const code = () => screen.findByLabelText(/^Department code/);

describe('department and department code fill each other', () => {
  setupRouteTest();

  it('fills the code from a known department', async () => {
    const user = userEvent.setup();
    renderRoute({ initialPath: `/class/${SLUG}` });

    await user.type(await department(), 'plant pathology');

    expect(await code()).toHaveValue('030300');
  });

  it('fills the department from a known code', async () => {
    const user = userEvent.setup();
    renderRoute({ initialPath: `/class/${SLUG}` });

    await user.type(await code(), '030003');

    expect(await department()).toHaveValue('Plant Sciences');
  });

  it('clears a code that belonged to another department, and keeps one the list doesn’t know', async () => {
    const user = userEvent.setup();
    renderRoute({ initialPath: `/class/${SLUG}` });

    await user.type(await department(), 'Plant Sciences');
    expect(await code()).toHaveValue('030003');
    await user.clear(await department());
    await user.type(await department(), 'New Research Unit');
    expect(await code()).toHaveValue('');

    await user.type(await code(), '039999');
    await user.type(await department(), ' West');
    expect(await code()).toHaveValue('039999');
  });

  it('sends the code with the build', async () => {
    const user = userEvent.setup();
    let sent: BuildRequest | null = null;
    testServer.use(
      http.post('/api/build/check', async ({ request }) => {
        sent = (await request.json()) as BuildRequest;
        return HttpResponse.json({ rationale: 'Nothing was added.', verdict: 'in-envelope' });
      })
    );
    renderRoute({ initialPath: `/class/${SLUG}` });

    await user.type(await department(), 'Animal Science');
    await user.click(screen.getByRole('button', { name: 'Check my duties' }));

    await waitFor(() => expect(sent).not.toBeNull());
    expect(sent!.department).toBe('Animal Science');
    expect(sent!.departmentCode).toBe('030045');
  });
});
