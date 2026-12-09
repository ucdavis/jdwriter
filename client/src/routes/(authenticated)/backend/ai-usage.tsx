import { messageOf } from '@/features/browse/NlIntake.tsx';
import type { AiUsageModelRow, AiUsageTotals } from '@/lib/contracts.ts';
import type { RouterContext } from '@/main.tsx';
import { aiUsageQueryOptions, aiUsageUserQueryOptions, useSetAiPrice } from '@/queries/admin.ts';
import { isAdmin } from '@/queries/user.ts';
import { AdminOnly } from '@/shared/ui/AppShell.tsx';
import { Card, Eyebrow, Note, PageHeader } from '@/shared/ui/primitives.tsx';
import { usePageTitle } from '@/shared/ui/usePageTitle.ts';
import { useQuery } from '@tanstack/react-query';
import { createFileRoute } from '@tanstack/react-router';
import { useState } from 'react';

const DEFAULT_DAYS = 30;

export const Route = createFileRoute('/(authenticated)/backend/ai-usage')({
  component: AiUsagePage,
  loader: async ({ context }: { context: RouterContext }) => {
    if (await isAdmin(context.queryClient)) {
      await context.queryClient.ensureQueryData(aiUsageQueryOptions(DEFAULT_DAYS));
    }
  },
});

function AiUsagePage() {
  usePageTitle('AI usage · Back end');
  return (
    <AdminOnly>
      <AiUsageContent />
    </AdminOnly>
  );
}

const periods = [
  { days: 1, label: '24 hours' },
  { days: 7, label: '7 days' },
  { days: 30, label: '30 days' },
] as const;

const count = (v: number) => v.toLocaleString();

/** Dollars; a few small calls still show as something rather than $0.00. */
const dollars = (v: number) =>
  v > 0 && v < 0.01 ? '< $0.01' : v.toLocaleString(undefined, { currency: 'USD', style: 'currency' });

const Tile = ({ label, value }: { label: string; value: string }) => (
  <div className="rounded-lg border border-base-300 p-4">
    <Eyebrow>{label}</Eyebrow>
    <div className="mt-1 text-3xl font-bold leading-none tnum">{value}</div>
  </div>
);

const NumberCells = ({ row }: { row: AiUsageTotals }) => (
  <>
    <td className="text-right tnum">{count(row.calls)}</td>
    <td className="text-right tnum">{count(row.inputTokens)}</td>
    <td className="text-right tnum">{count(row.outputTokens)}</td>
    <td className="text-right font-semibold tnum">{dollars(row.cost)}</td>
  </>
);

const NumberHeads = () => (
  <>
    <th className="text-right">Calls</th>
    <th className="text-right">Tokens in</th>
    <th className="text-right">Out</th>
    <th className="text-right">Est. cost</th>
  </>
);

// Inside the gate so the admin-only query never fires for an Author.
function AiUsageContent() {
  const [days, setDays] = useState<number>(DEFAULT_DAYS);
  // undefined: nobody picked; null: the calls made with nobody signed in.
  const [picked, setPicked] = useState<number | null | undefined>(undefined);
  const usage = useQuery(aiUsageQueryOptions(days));
  const data = usage.data;

  return (
    <>
      <PageHeader
        eyebrow="Back end · AI usage"
        sub="Who uses the AI and roughly what it costs, to spot a heavy user. Counts only — never what was sent or answered. Kept 30 days."
        title="AI usage"
      />

      <div aria-label="Period" className="join mb-5" role="group">
        {periods.map((p) => (
          <button
            aria-pressed={days === p.days}
            className={`btn join-item btn-sm ${days === p.days ? 'btn-primary' : ''}`}
            key={p.days}
            onClick={() => setDays(p.days)}
            type="button"
          >
            Last {p.label}
          </button>
        ))}
      </div>

      {usage.error ? <Note tone="red">{messageOf(usage.error)}</Note> : null}

      {data ? (
        <>
          <Card className="p-5">
            <div className="grid grid-cols-2 gap-3 md:grid-cols-4">
              <Tile label="Calls" value={count(data.totals.calls)} />
              <Tile label="Tokens in" value={count(data.totals.inputTokens)} />
              <Tile label="Tokens out" value={count(data.totals.outputTokens)} />
              <Tile label="Estimated cost" value={dollars(data.totals.cost)} />
            </div>
          </Card>

          <Card className="mt-5 p-5">
            <h2 className="eyebrow">By person</h2>
            <p className="mt-1 text-base text-base-content/70">Most costly first. Pick a person to see their use by day and by step.</p>
            {data.users.length === 0 ? (
              <p className="mt-3 text-base text-base-content/70" data-testid="ai-usage-empty">
                No AI calls in this period.
              </p>
            ) : (
              <div aria-label="AI use by person" className="mt-3 overflow-x-auto" role="region" tabIndex={0}>
                <table className="table table-sm" data-testid="ai-usage-users">
                  <thead>
                    <tr>
                      <th>Person</th>
                      <NumberHeads />
                      <th>Last used</th>
                    </tr>
                  </thead>
                  <tbody>
                    {data.users.map((u) => (
                      <tr className={picked === u.userId ? 'bg-base-200' : ''} key={u.userId ?? 'none'}>
                        <td>
                          <button
                            aria-expanded={picked === u.userId}
                            className="link link-primary text-left font-semibold"
                            onClick={() => setPicked(picked === u.userId ? undefined : u.userId)}
                            type="button"
                          >
                            {u.name}
                          </button>
                          {u.email ? <div className="text-sm text-base-content/70">{u.email}</div> : null}
                        </td>
                        <NumberCells row={u} />
                        <td className="whitespace-nowrap">{new Date(u.lastAt).toLocaleString()}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )}
          </Card>

          {picked === undefined ? null : <PersonDetail days={days} userId={picked} />}

          <Prices models={data.models} />
        </>
      ) : null}
    </>
  );
}

function PersonDetail({ days, userId }: { days: number; userId: number | null }) {
  const { data, error } = useQuery(aiUsageUserQueryOptions(userId, days));
  if (error) {
    return <Note tone="red">{messageOf(error)}</Note>;
  }

  if (!data) {
    return null;
  }

  return (
    <Card className="mt-5 p-5">
      <h2 className="text-xl font-bold" data-testid="ai-usage-person">
        {data.name}
      </h2>
      <p className="mt-1 text-base text-base-content/70">
        {count(data.totals.calls)} calls, about {dollars(data.totals.cost)}.
      </p>
      <div className="mt-3 grid gap-5 lg:grid-cols-2">
        <div aria-label="By step" className="overflow-x-auto" role="region" tabIndex={0}>
          <Eyebrow>By step</Eyebrow>
          <table className="table table-sm" data-testid="ai-usage-steps">
            <thead>
              <tr>
                <th>Step</th>
                <NumberHeads />
              </tr>
            </thead>
            <tbody>
              {data.perStep.map((s) => (
                <tr key={s.label}>
                  <td className="font-mono text-sm">{s.label}</td>
                  <NumberCells row={s} />
                </tr>
              ))}
            </tbody>
          </table>
        </div>
        <div aria-label="By day" className="overflow-x-auto" role="region" tabIndex={0}>
          <Eyebrow>By day</Eyebrow>
          <table className="table table-sm" data-testid="ai-usage-days">
            <thead>
              <tr>
                <th>Day</th>
                <NumberHeads />
              </tr>
            </thead>
            <tbody>
              {data.perDay.map((d) => (
                <tr key={d.day}>
                  <td className="whitespace-nowrap">
                    {new Date(`${d.day}T12:00:00`).toLocaleDateString(undefined, { day: 'numeric', month: 'short', weekday: 'short' })}
                  </td>
                  <NumberCells row={d} />
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </div>
    </Card>
  );
}

function Prices({ models }: { models: AiUsageModelRow[] }) {
  return (
    <Card className="mt-5 p-5">
      <h2 className="eyebrow">Prices</h2>
      <p className="mt-1 text-base text-base-content/70">
        Dollars per million tokens, $2 in and out until you set them. A change reprices every estimate on this page. The
        estimate ignores discounts such as cached input, so it errs high.
      </p>
      {models.length === 0 ? (
        <p className="mt-3 text-base text-base-content/70">No model has been used yet.</p>
      ) : (
        <div className="mt-3 space-y-3">
          {models.map((m) => (
            <PriceRow key={m.model} row={m} />
          ))}
        </div>
      )}
    </Card>
  );
}

function PriceRow({ row }: { row: AiUsageModelRow }) {
  const save = useSetAiPrice();
  const [input, setInput] = useState(String(row.price.inputPerMillion));
  const [output, setOutput] = useState(String(row.price.outputPerMillion));
  const inputValue = Number(input);
  const outputValue = Number(output);
  const valid =
    input.trim() !== '' &&
    output.trim() !== '' &&
    inputValue >= 0 &&
    outputValue >= 0 &&
    inputValue <= 1000 &&
    outputValue <= 1000;
  const changed = inputValue !== row.price.inputPerMillion || outputValue !== row.price.outputPerMillion;

  return (
    <form
      aria-label={`Price for ${row.model}`}
      className="flex flex-wrap items-end gap-3 rounded-lg border border-base-300 p-3"
      onSubmit={(e) => {
        e.preventDefault();
        save.mutate({ inputPerMillion: inputValue, model: row.model, outputPerMillion: outputValue });
      }}
    >
      <div className="min-w-48 grow">
        <div className="font-mono text-sm font-semibold">{row.model}</div>
        <div className="text-sm text-base-content/70">
          {row.provider} · {count(row.calls)} calls · {row.price.isDefault ? 'default price' : 'price set'}
        </div>
      </div>
      <label className="text-sm">
        <span className="block font-semibold">Input, $ per million</span>
        <input
          className="input input-sm w-28"
          inputMode="decimal"
          max={1000}
          min={0}
          onChange={(e) => setInput(e.target.value)}
          step="any"
          type="number"
          value={input}
        />
      </label>
      <label className="text-sm">
        <span className="block font-semibold">Output, $ per million</span>
        <input
          className="input input-sm w-28"
          inputMode="decimal"
          max={1000}
          min={0}
          onChange={(e) => setOutput(e.target.value)}
          step="any"
          type="number"
          value={output}
        />
      </label>
      <button className="btn btn-primary btn-sm" disabled={!valid || !changed || save.isPending} type="submit">
        {save.isPending ? 'Saving…' : 'Save price'}
      </button>
      {row.price.isDefault ? null : (
        <button
          className="btn btn-ghost btn-sm"
          disabled={save.isPending}
          onClick={() => {
            setInput('2');
            setOutput('2');
            save.mutate({ inputPerMillion: null, model: row.model, outputPerMillion: null });
          }}
          type="button"
        >
          Use the $2 default
        </button>
      )}
      {save.error ? (
        <div className="w-full">
          <Note tone="red">{messageOf(save.error)}</Note>
        </div>
      ) : null}
    </form>
  );
}
