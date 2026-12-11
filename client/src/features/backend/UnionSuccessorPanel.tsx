import { messageOf } from '@/features/browse/NlIntake.tsx';
import type { UnionSuccessorItem } from '@/lib/contracts.ts';
import { useDecideUnionSuccessor, useUndoUnionSuccessor, useUnionSuccessors } from '@/queries/admin.ts';
import { Badge, Card, Eyebrow, Note } from '@/shared/ui/primitives.tsx';
import { Link } from '@tanstack/react-router';
import { useState } from 'react';

const plural = (n: number, one: string, many = `${one}s`) => `${n} ${n === 1 ? one : many}`;

const day = (iso: string) => new Date(iso).toLocaleDateString(undefined, { day: 'numeric', month: 'short', year: 'numeric' });

/** Why the class is here, in a line. */
const evidence = (item: UnionSuccessorItem) =>
  item.unionJds > 0
    ? `${item.unionJds} of its ${plural(item.jds, 'JD')} list${item.unionJds === 1 ? 's' : ''} ${item.units.join(', ')}` +
      (item.latestUnionJdAt ? ` · latest added ${day(item.latestUnionJdAt)}` : '')
    : `${plural(item.jds, 'JD')} · titled like a union code`;

/**
 * Classes a union code may have replaced without the derived pairing seeing it (decided 2026-12-11):
 * the same job spelled two ways ("PSYCHIATRIC" / "PSYCHTRC"), or a JD filed under the class naming a
 * union whose members get their own code. The first such JD flags the class, so new accretions show
 * up as JDs come in. Nothing is paired without an admin; a confirmed pair is then retired by the
 * panel below, which moves the class's JDs and saved JDs to the union code.
 */
export const UnionSuccessorPanel = () => {
  const review = useUnionSuccessors();
  const decide = useDecideUnionSuccessor();
  const undo = useUndoUnionSuccessor();
  const [typed, setTyped] = useState<Record<string, string>>({});
  const [rejecting, setRejecting] = useState<string | null>(null);
  const [confirmed, setConfirmed] = useState<string | null>(null);

  const items = review.data?.items ?? [];
  const busy = decide.isPending || undo.isPending || rejecting !== null;

  const confirm = (item: UnionSuccessorItem, toCode: string) =>
    decide.mutate(
      { fromCode: item.code, match: true, toCode },
      { onSuccess: () => setConfirmed(`${item.title} (${item.code})`) }
    );

  /** "None of these": reject each code shown, so the class isn't offered them again. */
  const rejectAll = async (item: UnionSuccessorItem) => {
    setRejecting(item.code);
    try {
      for (const s of item.suggestions) {
        await decide.mutateAsync({ fromCode: item.code, match: false, toCode: s.code });
      }
    } finally {
      setRejecting(null);
    }
  };

  return (
    <Card className="mb-5 p-5">
      <div id="union-successors">
        <Eyebrow>New union codes to confirm</Eyebrow>
        <p className="mt-1 text-base text-base-content/70">
          A class shows here when a union code is the same job spelled differently, or when a JD filed
          under it lists a union whose members get their own code — RP, CX, TX, RX, HX or SV. Confirm
          the code that replaces it, then retire the class under &ldquo;Superseded by a union
          title&rdquo; below so it leaves the class list and its JDs move with it. A grandfathered (GF)
          code goes the same way: its employees keep it, but its JDs join the union class&apos;s envelope.
        </p>
      </div>

      {review.data ? (
        <p className="mt-3 text-base" data-testid="union-successor-summary">
          {plural(items.length, 'class', 'classes')} to review · {review.data.confirmed.length} confirmed
        </p>
      ) : review.isPending ? (
        <p className="mt-3 text-base text-base-content/70">Loading…</p>
      ) : null}
      {review.error || decide.error || undo.error ? (
        <div className="mt-3">
          <Note tone="red">{messageOf(review.error ?? decide.error ?? undo.error)}</Note>
        </div>
      ) : null}
      {confirmed && !decide.error ? (
        <div className="mt-3" data-testid="union-successor-confirmed">
          <Note tone="green">
            Confirmed for {confirmed}. Retire it below to move its JDs to the union code.
          </Note>
        </div>
      ) : null}

      {items.length > 0 ? (
        <ul className="mt-3 max-h-[560px] space-y-3 overflow-y-auto" data-testid="union-successor-list">
          {items.map((item) => (
            <li className="rounded-lg border border-base-300 p-3" key={item.code}>
              <div className="flex flex-wrap items-center gap-2">
                <span className="text-base font-semibold">
                  {item.title} <span className="tnum font-normal text-base-content/70">({item.code})</span>
                </span>
                {item.grandfathered ? <Badge tone="teal">grandfathered</Badge> : null}
                {item.unionJds > 0 && !item.grandfathered ? <Badge tone="red">JDs list {item.units.join(', ')}</Badge> : null}
                {item.active ? null : <Badge>not active</Badge>}
              </div>
              <div className="mt-0.5 text-sm text-base-content/70 tnum">{evidence(item)}</div>
              {item.grandfathered ? (
                <p className="mt-1 text-sm text-base-content/70" data-testid="grandfathered-note">
                  Its employees keep this code, but new JDs go under the union code. Confirming takes it
                  out of the list people write from and adds its JDs to the union class&apos;s envelope,
                  alongside the plain code&apos;s — confirm both.
                </p>
              ) : null}

              {item.suggestions.length > 0 ? (
                <ul className="mt-2 space-y-1.5">
                  {item.suggestions.map((s) => (
                    <li className="flex flex-wrap items-center justify-between gap-2" key={s.code}>
                      <span className="text-base">
                        <span className="tnum">{s.code}</span> {s.title}{' '}
                        {s.sameTitle ? (
                          <Badge tone="accent">same job, spelled differently</Badge>
                        ) : (
                          <span className="text-sm text-base-content/70 tnum">{Math.round(s.score * 100)}% alike</span>
                        )}{' '}
                        <span className="text-sm text-base-content/70 tnum">· {plural(s.jds, 'JD')}</span>
                      </span>
                      <button
                        className="btn btn-primary btn-sm"
                        disabled={busy}
                        onClick={() => confirm(item, s.code)}
                        type="button"
                      >
                        Replaces it
                      </button>
                    </li>
                  ))}
                </ul>
              ) : (
                <p className="mt-2 text-sm text-base-content/70">
                  No union code like it in the reference yet. Type it below if you know it, or load the
                  newest title listing under Codes.
                </p>
              )}

              <div className="mt-2.5 flex flex-wrap items-center gap-2 border-t border-base-300 pt-2.5">
                {item.suggestions.length > 0 ? (
                  <button
                    className="btn btn-ghost btn-sm"
                    disabled={busy}
                    onClick={() => void rejectAll(item)}
                    type="button"
                  >
                    {rejecting === item.code ? 'Rejecting…' : 'None of these'}
                  </button>
                ) : null}
                {item.unionJds > 0 ? (
                  <button
                    className="btn btn-ghost btn-sm"
                    disabled={busy}
                    onClick={() => decide.mutate({ fromCode: item.code, match: false, toCode: '' })}
                    type="button"
                  >
                    Not replaced — stop flagging
                  </button>
                ) : null}
                <input
                  aria-label={`Union code for ${item.title}`}
                  className="input input-sm input-bordered w-32 tnum"
                  inputMode="numeric"
                  onChange={(e) => setTyped((t) => ({ ...t, [item.code]: e.target.value }))}
                  placeholder="Job code"
                  value={typed[item.code] ?? ''}
                />
                <button
                  className="btn btn-outline btn-sm"
                  disabled={busy || !(typed[item.code] ?? '').trim()}
                  onClick={() => confirm(item, (typed[item.code] ?? '').trim())}
                  type="button"
                >
                  Use this code
                </button>
              </div>
            </li>
          ))}
        </ul>
      ) : review.data ? (
        <p className="mt-3 text-base text-base-content/70">Nothing to review.</p>
      ) : null}

      {review.data && review.data.confirmed.length > 0 ? (
        <details className="mt-4">
          <summary className="cursor-pointer text-base font-semibold">
            Confirmed ({review.data.confirmed.length})
          </summary>
          <p className="mt-1 text-sm text-base-content/70">
            Undoing one doesn&apos;t bring back a class already retired; it stops new JDs under the old code
            moving to the union code.
          </p>
          <ul className="mt-2 divide-y divide-base-300 rounded-lg border border-base-300" data-testid="union-successor-confirmed-list">
            {review.data.confirmed.map((p) => (
              <li className="flex items-center justify-between gap-3 px-3 py-2" key={`${p.fromCode}|${p.toCode}`}>
                <span className="text-base">
                  {p.fromTitle} <span className="tnum">({p.fromCode})</span> → {p.toTitle}{' '}
                  <span className="tnum">({p.toCode})</span>
                </span>
                <button
                  className="btn btn-ghost btn-sm"
                  disabled={busy}
                  onClick={() => undo.mutate({ fromCode: p.fromCode, toCode: p.toCode })}
                  type="button"
                >
                  Undo
                </button>
              </li>
            ))}
          </ul>
        </details>
      ) : null}

      {review.data && review.data.dismissed.length > 0 ? (
        <details className="mt-3">
          <summary className="cursor-pointer text-base font-semibold">
            Not replaced ({review.data.dismissed.length})
          </summary>
          <ul className="mt-2 divide-y divide-base-300 rounded-lg border border-base-300">
            {review.data.dismissed.map((d) => (
              <li className="flex items-center justify-between gap-3 px-3 py-2" key={d.code}>
                <span className="text-base">
                  {d.title} <span className="tnum">({d.code})</span>
                </span>
                <button
                  className="btn btn-ghost btn-sm"
                  disabled={busy}
                  onClick={() => undo.mutate({ fromCode: d.code, toCode: '' })}
                  type="button"
                >
                  Undo
                </button>
              </li>
            ))}
          </ul>
        </details>
      ) : null}
    </Card>
  );
};

/**
 * On the admin home: classes waiting on this review, so one flagged by an incoming JD is seen without
 * opening Standards. Nothing when there are none.
 */
export const UnionSuccessorNotice = () => {
  const { data } = useUnionSuccessors();
  const items = data?.items ?? [];
  if (items.length === 0) {
    return null;
  }

  const fromJds = items.filter((i) => i.unionJds > 0).length;
  return (
    <div className="mb-5" data-testid="union-successor-notice">
      <Note tone="yellow">
        {plural(items.length, 'class', 'classes')} may have a new union code
        {fromJds > 0 ? ` — ${fromJds} because ${fromJds === 1 ? 'its' : 'their'} JDs list a union` : ''}.{' '}
        <Link className="font-semibold underline" hash="union-successors" to="/backend/standards">
          Review them
        </Link>
      </Note>
    </div>
  );
};
