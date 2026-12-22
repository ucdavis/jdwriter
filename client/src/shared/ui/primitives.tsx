import { Link } from '@tanstack/react-router';
import type { ReactNode } from 'react';

/**
 * Walter's card: a white surface on a light ground, hairline border, soft shadow.
 * Expressed with DaisyUI roles rather than the POC's raw hex so gunrock owns the palette.
 */
export const Card = ({
  children,
  className = '',
}: {
  children: ReactNode;
  className?: string;
}) => (
  <div
    className={`jd-surface rounded-xl border border-base-300 bg-base-100 shadow-[0_1px_3px_rgba(0,0,0,0.04)] ${className}`}
  >
    {children}
  </div>
);

/**
 * Status tones. Each maps to a DaisyUI semantic role so a palette change lands in one
 * place, and each is a foreground/soft-background pair — the signature Walter accent.
 */
export type Tone =
  | 'accent'
  | 'green'
  | 'yellow'
  | 'orange'
  | 'red'
  | 'purple'
  | 'teal'
  | 'muted';

const toneClass: Record<Tone, string> = {
  accent: 'text-primary bg-primary/10',
  green: 'text-success-ink bg-success/10',
  // DaisyUI has one warning role; the POC distinguished yellow from orange by
  // severity, so orange borrows error at low opacity to stay visibly hotter.
  muted: 'text-base-content/75 bg-base-300/60',
  orange: 'text-error bg-error/10',
  purple: 'text-secondary-ink bg-secondary/15',
  red: 'text-error bg-error/10',
  teal: 'text-info-ink bg-info/10',
  yellow: 'text-warning-ink bg-warning/10',
};

export const Badge = ({
  children,
  tone = 'muted',
}: {
  children: ReactNode;
  tone?: Tone;
}) => (
  <span
    className={`inline-flex max-w-full items-center rounded-full px-2.5 py-[3px] text-sm font-semibold ${toneClass[tone]}`}
  >
    {children}
  </span>
);

export const Eyebrow = ({ children }: { children: ReactNode }) => (
  <div className="eyebrow">{children}</div>
);

/**
 * Beside an AI step while it runs. They take a while — the model weighs the request against many
 * classes — and a button that just says "Checking…" for a minute reads as stuck.
 */
export const SlowNote = ({ show }: { show: boolean }) =>
  show ? (
    <span className="text-sm text-base-content/70" data-testid="slow-note">
      This can take a minute or so.
    </span>
  ) : null;

/** An inline message. Errors and warnings are the only two the POC used. */
export const Note = ({
  children,
  tone,
}: {
  children: ReactNode;
  tone: 'red' | 'yellow' | 'green';
}) => {
  const cls =
    tone === 'red'
      ? 'bg-error/10 border-error/20 text-error'
      : tone === 'green'
        ? 'bg-success/10 border-success/20 text-success-ink'
        : 'bg-warning/10 border-warning/20 text-warning-ink';
  return (
    // An error is announced as it appears (WCAG 4.1.3); the other tones are read in their place.
    <div className={`rounded-lg border px-3.5 py-2.5 text-base ${cls}`} role={tone === 'red' ? 'alert' : undefined}>
      {children}
    </div>
  );
};

/**
 * Under any box whose words reach the AI: what someone types, pastes or uploads there is sent to
 * the AI provider, so nothing that identifies a person belongs in it. Quiet grey text, not a
 * warning box: it informs rather than alarms. `lead` says what the AI reads.
 */
/** What the personal-details check (server: PersonalInfo) finds. It does not look for names inside sentences. */
const RECOGNIZED =
  'names in fields such as Employee Name, Incumbent or Reports to, a name beside an email, and email addresses, phone numbers and employee IDs';

/**
 * Beside everything that sends text to the AI. `removed` says what the personal-details check did,
 * and only where it ran (asked 2026-12-10): `before-sending` for job descriptions uploaded, imported
 * or pasted to be classified; `when-added` for JDs already in the corpus. Text an author types while
 * writing (a build, a search, a vacancy request) is sent as written, so it gets the request alone.
 */
export const NoPersonalInfo = ({ lead, removed }: { lead: string; removed?: 'before-sending' | 'when-added' }) => (
  <p className="text-sm text-base-content/70" data-testid="no-personal-info">
    {lead}{' '}
    {removed === 'when-added'
      ? `Personal details we could recognize — ${RECOGNIZED} — were removed from each JD when it was added.`
      : 'Please leave out personal information, such as names, employee IDs, emails or phone numbers.'}
    {removed === 'before-sending'
      ? ` Any we can recognize — ${RECOGNIZED} — are removed before anything is sent.`
      : ''}
  </p>
);

/**
 * JDWriter helps people write job descriptions; it is not the authority on classification
 * (decided 2026-12-22). Compensation decides how every position is classified and what qualifies
 * for a class, so the footer says so on every page, and so does every place that suggests a class.
 */
export const COMPENSATION_DECIDES =
  'JDWriter helps you write a job description. It does not classify positions: Compensation decides how every position is classified, including whether the work qualifies for a class.';

/**
 * Beside a suggested class (Classify, the AI request). Quiet grey text, like NoPersonalInfo: it
 * sets expectations rather than warning. `lead` says what the suggestion is.
 */
export const CompensationDecides = ({ lead }: { lead?: string }) => (
  <p className="text-sm text-base-content/70" data-testid="compensation-decides">
    {lead ? `${lead} ` : ''}
    {COMPENSATION_DECIDES}
  </p>
);

/**
 * Eyebrow + bold title page header, with an optional back link. Sits below the brand
 * bar rather than inside it, as in the POC.
 */
export const PageHeader = ({
  back,
  eyebrow,
  sub,
  title,
}: {
  back?: { label: string; params?: Record<string, string>; to: string; };
  eyebrow?: string;
  sub?: string;
  title: string;
}) => (
  <div className="mb-7">
    {back ? (
      <Link
        className="text-base font-semibold text-primary hover:underline"
        params={back.params}
        to={back.to}
      >
        ← {back.label}
      </Link>
    ) : null}
    {eyebrow ? <div className="eyebrow mt-2">{eyebrow}</div> : null}
    <h1 className="mt-1 text-3xl font-bold tracking-tight">{title}</h1>
    {sub ? (
      <p className="mt-1.5 max-w-2xl text-base text-base-content/70">{sub}</p>
    ) : null}
  </div>
);

/** A labelled statistic. Values are tabular so columns of them line up. */
export const Stat = ({ label, value }: { label: string; value: string }) => (
  <div>
    <Eyebrow>{label}</Eyebrow>
    <div className="mt-0.5 text-base font-semibold tnum">{value}</div>
  </div>
);

/**
 * A consensus fact: a value plus how much of the corpus agreed on it. The agreement
 * figure is shown only when it is less than total, because "100% agreement" is noise.
 */
export const Fact = ({
  agreement,
  label,
  value,
}: {
  agreement: number;
  label: string;
  value: string;
}) => (
  <div>
    <Eyebrow>{label}</Eyebrow>
    <div className="mt-0.5 text-base font-semibold">{value}</div>
    {agreement < 1 ? (
      <div className="mt-0.5 text-sm text-base-content/70 tnum">
        {Math.round(agreement * 100)}% agreement
      </div>
    ) : null}
  </div>
);

/** A labelled text input. */
const listId = (label: string) => `${label.toLowerCase().replaceAll(/[^\da-z]+/g, '-')}-suggestions`;

/** Type-ahead choices for an input, through the browser's own list: free text still allowed. */
/** A suggestion: its text, or its text with a label shown beside it (a code with its department's name). */
export type Suggestion = string | { label: string; value: string };

export const Suggestions = ({ id, values }: { id: string; values: Suggestion[] }) => (
  <datalist id={id}>
    {values.map((v) =>
      typeof v === 'string' ? (
        <option key={v} value={v} />
      ) : (
        <option key={v.value} label={v.label} value={v.value} />
      )
    )}
  </datalist>
);

export const Field = ({
  label,
  onChange,
  placeholder,
  required = false,
  suggestions,
  value,
}: {
  label: string;
  onChange: (v: string) => void;
  placeholder?: string;
  /** Marked in the label and on the input; the caller decides what it blocks. */
  required?: boolean;
  /** Offered as the author types; anything else may still be entered. */
  suggestions?: Suggestion[];
  value: string;
}) => (
  <label className="block">
    <span className="eyebrow">
      {label}
      {required ? (
        <span aria-hidden className="text-error">
          {' '}*
        </span>
      ) : null}
    </span>
    <input
      aria-required={required || undefined}
      className="input input-bordered mt-1 w-full text-base"
      list={suggestions ? listId(label) : undefined}
      onChange={(e) => onChange(e.target.value)}
      placeholder={placeholder}
      value={value}
    />
    {suggestions ? <Suggestions id={listId(label)} values={suggestions} /> : null}
  </label>
);

/**
 * Add-an-item row. Enter submits, because these are used in long checklists where
 * reaching for the button every time is friction.
 */
export const AddRow = ({
  onAdd,
  onChange,
  placeholder,
  value,
}: {
  onAdd: () => void;
  onChange: (v: string) => void;
  placeholder: string;
  value: string;
}) => (
  <div className="mt-2 flex gap-2">
    <input
      className="input input-bordered input-sm flex-1 text-base"
      onChange={(e) => onChange(e.target.value)}
      onKeyDown={(e) => {
        if (e.key === 'Enter') {
          e.preventDefault();
          onAdd();
        }
      }}
      placeholder={placeholder}
      value={value}
    />
    <button className="btn btn-outline btn-sm" onClick={onAdd} type="button">
      Add
    </button>
  </div>
);

/** A horizontal progress meter. Tone shifts with the value, as in the POC. */
export const Meter = ({ pct }: { pct: number }) => {
  const clamped = Math.min(100, Math.max(0, pct));
  const bar =
    clamped >= 80 ? 'bg-success' : clamped >= 50 ? 'bg-warning' : 'bg-error';
  return (
    <div className="h-1.5 w-full overflow-hidden rounded-full bg-base-300">
      <div className={`h-full rounded-full ${bar}`} style={{ width: `${clamped}%` }} />
    </div>
  );
};
