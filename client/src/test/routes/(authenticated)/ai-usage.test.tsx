import { renderRoute, setupRouteTest } from '@/test/renderRoute.tsx';
import { testServer } from '@/test/mswUtils.ts';
import type { AiUsageSummary, AiUsageUserDetail } from '@/lib/contracts.ts';
import { screen, within } from '@testing-library/react';
import { userEvent } from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';

const summary = (days: number): AiUsageSummary => ({
  days,
  models: [
    {
      calls: 3,
      cost: 10.2,
      inputTokens: 3_600_000,
      model: 'gpt-6-luna',
      outputTokens: 1_500_000,
      price: { inputPerMillion: 2, isDefault: true, outputPerMillion: 2 },
      provider: 'AzureOpenAi',
    },
  ],
  totals: { calls: days === 1 ? 1 : 3, cost: 10.2, inputTokens: 3_600_000, outputTokens: 1_500_000 },
  users: [
    {
      calls: 2,
      cost: 8,
      email: null,
      inputTokens: 2_500_000,
      lastAt: '2026-12-06T20:00:00Z',
      name: 'heavy',
      outputTokens: 1_500_000,
      userId: 2,
    },
    {
      calls: 1,
      cost: 0.004,
      email: 'light@example.edu',
      inputTokens: 2000,
      lastAt: '2026-12-08T19:00:00Z',
      name: 'Light User',
      outputTokens: 0,
      userId: 1,
    },
  ],
});

const heavy: AiUsageUserDetail = {
  days: 30,
  name: 'heavy',
  perDay: [
    { calls: 1, cost: 2, day: '2026-12-05', inputTokens: 500_000, outputTokens: 500_000 },
    { calls: 1, cost: 6, day: '2026-12-06', inputTokens: 2_000_000, outputTokens: 1_000_000 },
  ],
  perStep: [
    { calls: 1, cost: 6, inputTokens: 2_000_000, label: 'intake-rank', outputTokens: 1_000_000 },
    { calls: 1, cost: 2, inputTokens: 500_000, label: 'envelope-check', outputTokens: 500_000 },
  ],
  totals: { calls: 2, cost: 8, inputTokens: 2_500_000, outputTokens: 1_500_000 },
  userId: 2,
};

describe('back end: AI usage', () => {
  setupRouteTest();

  it('lists each person’s calls, tokens and estimated cost, and shows one person by step and by day', async () => {
    const user = userEvent.setup();
    const asked: string[] = [];
    testServer.use(
      http.get('/api/admin/ai-usage', ({ request }) => {
        const days = Number(new URL(request.url).searchParams.get('days'));
        asked.push(`summary ${days}`);
        return HttpResponse.json(summary(days));
      }),
      http.get('/api/admin/ai-usage/user', ({ request }) => {
        asked.push(`user ${new URL(request.url).searchParams.get('userId')}`);
        return HttpResponse.json(heavy);
      })
    );
    renderRoute({ initialPath: '/backend/ai-usage' });

    const table = await screen.findByTestId('ai-usage-users');
    const rows = within(table).getAllByRole('row').slice(1).map((r) => r.textContent);
    expect(rows[0]).toContain('heavy');
    expect(rows[0]).toContain('2,500,000');
    expect(rows[0]).toContain('$8.00');
    expect(rows[1]).toContain('light@example.edu');
    expect(rows[1]).toContain('< $0.01');
    expect(screen.getByRole('link', { name: 'AI usage' })).toHaveAttribute('aria-current', 'page');

    await user.click(screen.getByRole('button', { name: 'heavy' }));
    expect(await screen.findByTestId('ai-usage-person')).toHaveTextContent('heavy');
    const steps = within(screen.getByTestId('ai-usage-steps')).getAllByRole('row').slice(1);
    expect(steps[0]).toHaveTextContent('intake-rank');
    expect(steps[0]).toHaveTextContent('$6.00');
    expect(within(screen.getByTestId('ai-usage-days')).getAllByRole('row')).toHaveLength(3);
    expect(asked).toContain('user 2');

    await user.click(screen.getByRole('button', { name: 'Last 24 hours' }));
    expect(screen.getByRole('button', { name: 'Last 24 hours' })).toHaveAttribute('aria-pressed', 'true');
    expect(asked).toContain('summary 1');
  });

  it('says so when nobody has used the AI in the period', async () => {
    renderRoute({ initialPath: '/backend/ai-usage' });

    expect(await screen.findByTestId('ai-usage-empty')).toHaveTextContent('No AI calls in this period.');
  });

  it('sets a model’s price, and goes back to the $2 default', async () => {
    const user = userEvent.setup();
    const sent: unknown[] = [];
    let price = { inputPerMillion: 2, isDefault: true, outputPerMillion: 2 };
    testServer.use(
      http.get('/api/admin/ai-usage', () =>
        HttpResponse.json({ ...summary(30), models: [{ ...summary(30).models[0], price }] })
      ),
      http.put('/api/admin/ai-usage/price', async ({ request }) => {
        const body = (await request.json()) as { inputPerMillion: number | null; outputPerMillion: number | null };
        sent.push(body);
        price =
          body.inputPerMillion === null
            ? { inputPerMillion: 2, isDefault: true, outputPerMillion: 2 }
            : { inputPerMillion: body.inputPerMillion, isDefault: false, outputPerMillion: body.outputPerMillion ?? 0 };
        return new HttpResponse(null, { status: 204 });
      })
    );
    renderRoute({ initialPath: '/backend/ai-usage' });

    const form = await screen.findByRole('form', { name: 'Price for gpt-6-luna' });
    expect(within(form).getByText(/default price/)).toBeInTheDocument();
    const save = within(form).getByRole('button', { name: 'Save price' });
    expect(save).toBeDisabled();

    await user.clear(within(form).getByLabelText('Input, $ per million'));
    await user.type(within(form).getByLabelText('Input, $ per million'), '1.25');
    await user.clear(within(form).getByLabelText('Output, $ per million'));
    await user.type(within(form).getByLabelText('Output, $ per million'), '10');
    await user.click(save);

    expect(await within(form).findByText(/price set/)).toBeInTheDocument();
    expect(sent[0]).toEqual({ inputPerMillion: 1.25, model: 'gpt-6-luna', outputPerMillion: 10 });

    await user.click(within(form).getByRole('button', { name: 'Use the $2 default' }));
    expect(await within(form).findByText(/default price/)).toBeInTheDocument();
    expect(sent[1]).toEqual({ inputPerMillion: null, model: 'gpt-6-luna', outputPerMillion: null });
  });
});
