import { Card, Eyebrow, Field, NoPersonalInfo, Note, SlowNote } from '@/shared/ui/primitives.tsx';
import { AllocationBar } from './AllocationBar.tsx';
import { CheckResult } from './CheckResult.tsx';
import { DutiesEditor } from './DutiesEditor.tsx';
import { FinalJd } from './FinalJd.tsx';
import { Link } from '@tanstack/react-router';
import { useQuery } from '@tanstack/react-query';
import { messageOf } from '@/features/browse/NlIntake.tsx';
import { SectionEditor } from './SectionEditor.tsx';
import { SummaryEditor } from './SummaryEditor.tsx';
import {
  departmentsQueryOptions,
  useAssembleJd,
  useBetterFit,
  useEnvelopeCheck,
  useSaveDraft,
} from '@/queries/authoring.ts';
import type { EnvelopeCheckResponse } from '@/lib/contracts.ts';
import {
  type DraftState,
  type EnvelopeSections,
  type RoleDefaults,
  useBuildState,
  type YesNo,
} from './useBuildState.ts';
import { type ReactNode, useEffect, useRef, useState } from 'react';

type Step = 'duties' | 'final' | 'requirements';

const STEPS: Array<[Step, string]> = [
  ['duties', 'Duties'],
  ['requirements', 'Requirements'],
  ['final', 'Your JD'],
];

/**
 * Where the author is, as a progress bar with named steps. Earlier steps are links back; later
 * ones are reached only by passing the check, so they are not.
 */
const Progress = ({ onGo, step }: { onGo: (step: Step) => void; step: Step }) => {
  const current = STEPS.findIndex(([s]) => s === step);
  const done = step === 'final' ? STEPS.length : current;
  return (
    <div aria-label="Progress" data-testid="build-progress">
      <progress
        aria-label={`Step ${current + 1} of ${STEPS.length}`}
        className="progress progress-primary h-2 w-full"
        max={STEPS.length}
        value={done}
      />
      <ol className="mt-2 flex justify-between">
        {STEPS.map(([key, label], i) => (
          <li
            aria-current={i === current ? 'step' : undefined}
            className={`flex items-center gap-1.5 text-base font-semibold ${
              i <= current ? 'text-primary' : 'text-base-content/70'
            }`}
            key={key}
          >
            <span
              className={`flex h-6 w-6 items-center justify-center rounded-full text-sm ${
                i < done
                  ? 'bg-primary text-primary-content'
                  : i === current
                    ? 'border border-primary bg-primary/10'
                    : 'bg-base-300'
              }`}
            >
              {i < done ? '✓' : i + 1}
            </span>
            {i < current ? (
              <button
                className="font-semibold underline-offset-4 hover:underline"
                onClick={() => onGo(key)}
                title={`Back to ${label.toLowerCase()}`}
                type="button"
              >
                {label}
              </button>
            ) : (
              label
            )}
          </li>
        ))}
      </ol>
    </div>
  );
};

/**
 * The guided build, in three steps a new author can follow without scrolling past the envelope:
 *
 * 1. Duties — tailor the key responsibilities to 100% time, then check them against the class.
 *    The check's result shows on this page, each added or edited line with its own verdict, and
 *    the author continues only once the check is current: an edit after it means checking again.
 *    A build that changed nothing from the standard is answered at once, without the model.
 * 2. Requirements — qualifications, work environment and the rest. The final check runs when they
 *    assemble; if nothing it reads changed since the duties check, it is not asked twice.
 * 3. Your JD — it passed, what to do next, downloads, and a way back to make changes.
 *
 * The envelope check polices ADDITIONS only, and routes work that has outgrown the class to a real
 * neighbouring class rather than just warning about it — which is what keeps the corpus from
 * drifting one JD at a time.
 */
export const BuildFlow = ({
  departmentTemplateId,
  draft,
  envelope,
  overview,
  role,
  slug,
  title,
}: {
  /** Building from a department template: every request names it, so the server reads its envelope. */
  departmentTemplateId?: number | null;
  /** A saved JD to continue: its id and the build screen as it was left. */
  draft?: { id: number; state: DraftState | null } | null;
  envelope: EnvelopeSections;
  /** The class's envelope at a glance, shown above the duties step only. */
  overview?: ReactNode;
  /** What the class implies about supervision: defaults, and whether it may supervise at all. */
  role?: RoleDefaults;
  slug: string;
  title: string;

}) => {
  const [step, setStep] = useState<Step>('duties');
  const state = useBuildState(envelope, draft?.state, role, title);
  const buildRequest = () => ({ ...state.buildRequest(slug), departmentTemplateId: departmentTemplateId ?? null });
  // Suggestions only: if they can't be fetched, the department is typed as before.
  const departments = useQuery(departmentsQueryOptions());
  const knownDepartments = departments.data ?? [];
  const byName = (v: string) => knownDepartments.find((d) => d.name.toLowerCase() === v.trim().toLowerCase());
  const byCode = (v: string) =>
    v.trim() === '' ? undefined : knownDepartments.find((d) => d.code !== '' && d.code.toLowerCase() === v.trim().toLowerCase());
  // Department and code fill each other (decided 2026-12-10): picking a known department fills its
  // code, and a known code fills its department. A code that belonged to another department is
  // cleared when the department changes; one the list doesn't know is the author's, and stays.
  const pickDepartment = (v: string) => {
    state.setDepartment(v);
    const hit = byName(v);
    const codeOf = byCode(state.departmentCode);
    if (hit && hit.code !== '') {
      state.setDepartmentCode(hit.code);
    } else if (codeOf && codeOf.name.toLowerCase() !== v.trim().toLowerCase()) {
      state.setDepartmentCode('');
    }
  };
  const pickCode = (v: string) => {
    state.setDepartmentCode(v);
    const hit = byCode(v);
    if (hit) {
      state.setDepartment(hit.name);
    }
  };
  const saveDraft = useSaveDraft();
  const check = useEnvelopeCheck();
  const betterFit = useBetterFit();
  const assemble = useAssembleJd();
  // Set by the first assemble; sent back on later ones so they revise the same saved JD.
  const [savedId, setSavedId] = useState<number | null>(draft?.id ?? null);
  const [dutiesCheck, setDutiesCheck] = useState<{ key: string; result: EnvelopeCheckResponse } | null>(null);
  const [finalCheck, setFinalCheck] = useState<{ key: string; result: EnvelopeCheckResponse } | null>(null);
  const firstRender = useRef(true);

  // Each step reads as a new page: start it at the very top, title included. Not on first load,
  // which the browser already shows from the top.
  useEffect(() => {
    if (firstRender.current) {
      firstRender.current = false;
      return;
    }
    document.documentElement.scrollTop = 0;
    document.body.scrollTop = 0;
  }, [step]);

  const error = check.error ?? assemble.error;
  const busy = check.isPending || assemble.isPending;
  const balanced = state.totalPct === 100;
  const hasDepartment = state.department.trim().length > 0;
  const ready =
    balanced && hasDepartment && state.supervisionReady && state.emptyFunctions.length === 0 && state.summary.trim() !== '';

  // The duties check, while it still describes the build: an edit since makes it stale.
  const dutiesCurrent = dutiesCheck !== null && dutiesCheck.key === state.checkKey ? dutiesCheck.result : null;
  // Each checked line's verdict, by its text, to show under the line itself.
  const verdicts = new Map((dutiesCurrent?.changes ?? []).map((c) => [c.text.trim(), c]));
  // The final check's, likewise, on the requirements step — while it still describes the build.
  const finalVerdicts =
    finalCheck !== null && finalCheck.key === state.checkKey
      ? new Map((finalCheck.result.changes ?? []).map((c) => [c.text.trim(), c]))
      : undefined;

  const go = (next: Step) => {
    // A step change answers afresh; an earlier search described a different build.
    betterFit.reset();
    setFinalCheck(null);
    setStep(next);
  };

  // A check with something to read stays on this page, so the author sees how each change was
  // judged before moving on. One with nothing to review — the duties fit and no line was added or
  // reworded — moves straight on.
  const checkDuties = () => {
    const key = state.checkKey;
    check.mutate(buildRequest(), {
      onSuccess: (result) => {
        setDutiesCheck({ key, result });
        if (result.verdict === 'in_envelope' && (result.changes ?? []).length === 0) {
          go('requirements');
        }
      },
    });
  };

  const runAssemble = () =>
    assemble.mutate(
      { ...buildRequest(), authoredJdId: savedId, draftState: state.snapshot() },
      {
        onSuccess: (result) => {
          setSavedId(result.authoredJdId);
          go('final');
        },
      }
    );

  // The final check: skipped when nothing it reads changed since the duties check, assembled
  // straight away when it fits, and shown for a decision when it doesn't. Asked again on an
  // unchanged build, it is the author's decision to go ahead.
  const accepted = finalCheck !== null && finalCheck.key === state.checkKey;
  const checkAndAssemble = () => {
    if (accepted || (dutiesCheck && dutiesCheck.key === state.checkKey)) {
      runAssemble();
      return;
    }
    const key = state.checkKey;
    check.mutate(buildRequest(), {
      onSuccess: (result) => {
        if (result.verdict === 'in_envelope') {
          runAssemble();
        } else {
          setFinalCheck({ key, result });
        }
      },
    });
  };

  // Why the author can't continue yet, most fundamental first.
  const gateReason = !hasDepartment
    ? 'Enter the department before continuing.'
    : !state.supervisionReady
      ? 'Enter how many people this position supervises.'
      : state.summary.trim() === ''
        ? 'Write a job summary, or use the class’s.'
      : state.emptyFunctions.length > 0
        ? `“${state.emptyFunctions[0]}” has no duties left — keep at least one, or drop the whole responsibility.`
      : balanced
      ? null
      : state.totalPct < 100
        ? `${100 - state.totalPct}% of time is unallocated — assign it before continuing.`
        : `${state.totalPct - 100}% over-allocated — reduce it before continuing.`;

  const draftButton = (
    <>
      <button
        className="btn btn-ghost btn-sm"
        disabled={saveDraft.isPending}
        onClick={() =>
          saveDraft.mutate(
            { ...buildRequest(), authoredJdId: savedId, draftState: state.snapshot() },
            { onSuccess: (r) => setSavedId(r.authoredJdId) }
          )
        }
        type="button"
      >
        {saveDraft.isPending ? 'Saving…' : 'Save draft'}
      </button>
      {saveDraft.isSuccess && !saveDraft.isPending ? (
        <span className="text-base text-success-ink" data-testid="draft-saved">
          Draft saved ·{' '}
          <Link className="underline" to="/jds">
            My JDs
          </Link>
        </span>
      ) : null}
      {saveDraft.error ? <span className="text-base text-error">{messageOf(saveDraft.error)}</span> : null}
    </>
  );

  // What a screen reader is told as a check or an assembly runs and lands (WCAG 4.1.3). The region
  // is always there, so a change to its text is announced.
  const fitWords = (v: EnvelopeCheckResponse['verdict']) =>
    v === 'out_of_envelope' ? 'do not fit the class' : v === 'borderline' ? 'stretch the class but fit it' : 'fit the class';
  const shownCheck = step === 'duties' ? dutiesCurrent : accepted ? finalCheck.result : null;
  // The duties check moved the author on by itself: nothing to review.
  const passedClean =
    step === 'requirements' && dutiesCurrent?.verdict === 'in_envelope' && (dutiesCurrent.changes ?? []).length === 0;
  const announcement = check.isPending
    ? 'Checking…'
    : assemble.isPending
      ? 'Assembling your job description…'
      : step === 'final' && assemble.data
        ? 'Your job description is assembled.'
        : passedClean && !finalCheck
          ? 'Check complete: your duties fit the class, with nothing to review. Now on the requirements step.'
        : shownCheck
          ? `Check complete: your changes ${fitWords(shownCheck.verdict)}.${
              (shownCheck.changes?.length ?? 0) > 0 ? ' Each change shows its verdict and reason under it.' : ''
            }`
          : '';

  return (
    <div className="space-y-5">
      <p className="sr-only" role="status">
        {announcement}
      </p>
      {step === 'duties' ? overview : null}
      <Progress onGo={go} step={step} />
      {error ? <Note tone="red">{messageOf(error)}</Note> : null}

      {step === 'duties' ? (
        <>
          <div>
          <Eyebrow>Build your job description</Eyebrow>
          <p className="mt-1 text-base leading-relaxed" data-testid="duties-intro">
            Here is where you build your custom job description (JD) based on the standard
            envelope. Below are the standard duties for the job. Uncheck what you&apos;d like to
            remove, edit any line in place, or add the items you want in each section. Then make
            sure the total balances to 100% time. When you&apos;re done, check your duties: we&apos;ll
            show right here how each change fits the standard before you move on.
          </p>
          <div className="mt-3">
            <NoPersonalInfo lead="AI reads your edits, additions and notes to check them and write the final JD." />
          </div>
          </div>

          <Card className="p-5">
            <Eyebrow>Position details</Eyebrow>
            <div className="mt-2 grid grid-cols-1 gap-3 md:grid-cols-[1fr_1fr_11rem]">
              <Field
                label="Working title"
                onChange={state.setWorkingTitle}
                placeholder={title}
                value={state.workingTitle}
              />
              <Field
                label="Department"
                onChange={pickDepartment}
                placeholder="Start typing, e.g. Plant Pathology"
                required
                suggestions={knownDepartments.map((d) => d.name)}
                value={state.department}
              />
              <Field
                label="Department code"
                onChange={pickCode}
                placeholder="e.g. 030003"
                suggestions={knownDepartments.filter((d) => d.code !== '').map((d) => ({ label: d.name, value: d.code }))}
                value={state.departmentCode}
              />
            </div>
            <div className="mt-3 grid grid-cols-1 gap-3 md:grid-cols-3">
              <YesNoField
                disabled={Boolean(role?.cannotSupervise)}
                label="Supervises"
                onChange={state.setSupervises}
                value={state.supervises}
              />
              {state.supervises === 'yes' ? (
                <label className="block">
                  <span className="eyebrow">
                    How many people<span aria-hidden className="text-error"> *</span>
                  </span>
                  <input
                    aria-required
                    className="input input-bordered mt-1 w-full text-base tnum"
                    inputMode="numeric"
                    max={10_000}
                    min={1}
                    onChange={(e) => state.setSupervisesCount(e.target.value)}
                    placeholder="e.g. 4"
                    type="number"
                    value={state.supervisesCount}
                  />
                </label>
              ) : null}
              <YesNoField label="Leads" onChange={state.setLeads} value={state.leads} />
            </div>
            {role?.cannotSupervise ? (
              <p className="mt-2 text-base text-base-content/70" data-testid="cannot-supervise">
                {role.cannotSupervise}
              </p>
            ) : null}
          </Card>

          <SummaryEditor
            classSummary={envelope.summary}
            edited={state.summaryEdited}
            onChange={state.setSummary}
            summary={state.summary}
            verdict={dutiesCurrent && state.summaryEdited ? verdicts.get(state.summary.trim()) : undefined}
          />

          <AllocationBar onRedistribute={state.setResps} resps={state.resps} totalPct={state.totalPct} />
          <DutiesEditor state={state} verdicts={dutiesCurrent ? verdicts : undefined} />

          {dutiesCurrent ? (
            <CheckResult
              betterFit={betterFit}
              check={dutiesCurrent}
              currentTitle={title}
              heading={dutiesCurrent.verdict === 'out_of_envelope' ? 'Check completed — take a look' : 'Check completed!'}
              onLookForBetterFit={() => betterFit.mutate(buildRequest())}
            />
          ) : dutiesCheck ? (
            <p className="text-base text-base-content/70" data-testid="check-stale">
              You&apos;ve changed your duties since the check — check them again before continuing.
            </p>
          ) : null}

          <div className="flex flex-wrap items-center gap-3">
            {dutiesCurrent ? (
              <button
                className={`btn btn-sm ${dutiesCurrent?.verdict === 'out_of_envelope' ? 'btn-outline' : 'btn-primary'}`}
                disabled={busy || !ready}
                onClick={() => go('requirements')}
                type="button"
              >
                {dutiesCurrent?.verdict === 'out_of_envelope' ? 'Continue anyway →' : 'Continue to requirements →'}
              </button>
            ) : (
              <>
                <button
                  className="btn btn-primary btn-sm"
                  disabled={busy || !ready}
                  onClick={checkDuties}
                  type="button"
                >
                  {busy ? 'Checking…' : 'Check my duties'}
                </button>
                <SlowNote show={busy} />
              </>
            )}
            {draftButton}
            {gateReason ? (
              <span className="text-base text-warning-ink" data-testid="build-gate-reason">
                {gateReason}
              </span>
            ) : null}
          </div>
        </>
      ) : null}

      {step === 'requirements' ? (
        <>
          <div>
          <Eyebrow>Finish the requirements</Eyebrow>
          <p className="mt-1 text-base leading-relaxed" data-testid="requirements-intro">
            Now, let&apos;s finish the requirements for the job. Uncheck what you&apos;d like to
            remove, or add your own in the sections below. Once you&apos;re done, we&apos;ll do a
            final check and let you know if we need to change anything.
          </p>
          {passedClean ? (
            <p className="mt-2 text-base text-success-ink" data-testid="duties-passed">
              ✓ Your duties fit the class, with no added or reworded lines to review.
            </p>
          ) : null}
          </div>

          <SectionEditor guardAdd={state.guardAdd} items={state.certs} setItems={state.setCerts} title="Licenses & certifications" verdicts={finalVerdicts} />
          <SectionEditor guardAdd={state.guardAdd} items={state.education} setItems={state.setEducation} title="Education" verdicts={finalVerdicts} />
          <SectionEditor guardAdd={state.guardAdd} items={state.workExp} setItems={state.setWorkExp} title="Work experience" verdicts={finalVerdicts} />
          <SectionEditor
            guardAdd={state.guardAdd}
            items={state.minKSA}
            setItems={state.setMinKSA}
            title="Minimum knowledge, skills & abilities"
            verdicts={finalVerdicts}
          />
          <SectionEditor guardAdd={state.guardAdd} items={state.prefKSA} setItems={state.setPrefKSA} title="Preferred qualifications" verdicts={finalVerdicts} />
          <SectionEditor guardAdd={state.guardAdd} items={state.workEnv} setItems={state.setWorkEnv} title="Work environment" verdicts={finalVerdicts} />

          <Card className="p-5">
            <Eyebrow>Included automatically</Eyebrow>
            <p className="mt-2 text-base text-base-content/70">
              Conditions of Employment and Physical Requirements are standard UC language, added
              to the final JD for you.
            </p>
          </Card>

          <Card className="p-5">
            <Eyebrow>Anything else (optional)</Eyebrow>
            <textarea
              aria-label="Additional context"
              className="textarea textarea-bordered mt-2 w-full resize-none text-base"
              onChange={(e) => state.setNotes(e.target.value)}
              placeholder="Special context for this position…"
              rows={2}
              value={state.notes}
            />
          </Card>

          {finalCheck ? (
            <CheckResult
              betterFit={betterFit}
              check={finalCheck.result}
              currentTitle={title}
              heading="Final check — a few things to look at"
              onLookForBetterFit={() => betterFit.mutate(buildRequest())}
            />
          ) : null}

          <div className="flex flex-wrap items-center gap-3">
            <button
              className="btn btn-primary btn-sm"
              // Balance is re-checked here, not just on the previous step: the author can go back,
              // edit, and return, and the server refuses a non-zero shortfall anyway.
              disabled={busy || !ready}
              onClick={checkAndAssemble}
              type="button"
            >
              {busy ? 'Checking and assembling…' : accepted ? 'Assemble anyway →' : 'Assemble the JD →'}
            </button>
            <SlowNote show={busy} />
            {draftButton}
            {gateReason ? (
              <span className="text-base text-warning-ink" data-testid="build-gate-reason">
                {gateReason}
              </span>
            ) : null}
          </div>
        </>
      ) : null}

      {step === 'final' && assemble.data ? (
        // Assembling again after "Make changes" revises this same saved JD rather than adding one.
        <FinalJd onEdit={() => go('duties')} result={assemble.data} />
      ) : null}
    </div>
  );
};

const YesNoField = ({
  disabled = false,
  label,
  onChange,
  value,
}: {
  disabled?: boolean;
  label: string;
  onChange: (v: YesNo) => void;
  value: YesNo;
}) => (
  <label className="block">
    <span className="eyebrow">{label}</span>
    <select
      className="select select-bordered mt-1 w-full text-base"
      disabled={disabled}
      onChange={(e) => onChange(e.target.value as YesNo)}
      value={value}
    >
      <option value="no">No</option>
      <option value="yes">Yes</option>
    </select>
  </label>
);
