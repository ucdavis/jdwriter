import { renderRoute, setupRouteTest } from '@/test/renderRoute.tsx';
import { testServer } from '@/test/mswUtils.ts';
import { checkAndContinue, fillDepartment } from '@/test/build.ts';
import type { BuildRequest, CheckedChange, EnvelopeCheckResponse } from '@/lib/contracts.ts';
import { screen, waitFor, within } from '@testing-library/react';
import { userEvent } from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import profilesFixture from '@/mocks/profiles.json' with { type: 'json' };
import { describe, expect, it } from 'vitest';

const verdict = (v: EnvelopeCheckResponse['verdict']): EnvelopeCheckResponse => ({
  betterFitChecked: false,
  matchedSignals: v === 'in_envelope' ? [] : ['Sets the unit budget'],
  rationale: v === 'in_envelope' ? 'These fit the class.' : 'Budget authority belongs to a higher class.',
  suggestedClass: '',
  suggestedRationale: '',
  suggestedSlug: '',
  verdict: v,
});

/** Counts envelope checks, answering each from the given verdicts in turn. */
const countChecks = (...verdicts: Array<EnvelopeCheckResponse['verdict']>) => {
  const seen: BuildRequest[] = [];
  testServer.use(
    http.post('/api/build/check', async ({ request }) => {
      const body = (await request.json()) as BuildRequest;
      seen.push(body);
      const v = verdicts[Math.min(seen.length - 1, verdicts.length - 1)];
      // Like the server: each addition and edit comes back with its verdict.
      const changes: CheckedChange[] = [
        ...body.addedItems.map((text) => ({ kind: 'added' as const, original: null, reason: '', text, verdict: v })),
        ...(body.editedItems ?? []).map((e) => ({ kind: 'edited' as const, original: e.original, reason: '', text: e.text, verdict: v })),
      ];
      return HttpResponse.json({ ...verdict(v), changes });
    })
  );
  return seen;
};

const open = () => renderRoute({ initialPath: '/class/009605-lab-ast-1' });

/** The default test class, retitled or marked represented. */
const asClass = (over: Record<string, unknown>) => {
  const base = (profilesFixture as Array<Record<string, unknown>>).find((p) => p.slug === '009605-lab-ast-1');
  testServer.use(http.get('/api/classes/:slug', () => HttpResponse.json({ ...base, ...over })));
};

/** The build request the duties check sent. */
const sentOnCheck = async (user: ReturnType<typeof userEvent.setup>) => {
  const checks = countChecks('in_envelope');
  await fillDepartment(user);
  await user.click(screen.getByRole('button', { name: 'Check my duties' }));
  await waitFor(() => expect(checks).toHaveLength(1));
  return checks[0];
};

describe('the guided build', () => {
  setupRouteTest();

  it('opens on the duties step with the envelope at a glance, and the requirements on the next step', async () => {
    open();

    await screen.findByTestId('duties-intro');
    expect(screen.getByRole('textbox', { name: 'Job summary' })).not.toHaveValue('');
    expect(screen.getByTestId('envelope-facts')).toHaveTextContent('UC job code');
    expect(screen.getByRole('listitem', { current: 'step' })).toHaveTextContent('Duties');
    // Qualifications wait for step 2, so the duties are not pushed below the fold.
    expect(screen.queryByText('Preferred qualifications')).not.toBeInTheDocument();
  });

  it('shows the standard and the out-of-envelope signals only when asked', async () => {
    const user = userEvent.setup();
    open();

    await screen.findByTestId('duties-intro');
    expect(screen.queryByTestId('outside-envelope')).not.toBeInTheDocument();

    await user.click(screen.getByLabelText(/Show what.s outside this envelope/));
    expect(screen.getByTestId('outside-envelope')).toHaveTextContent('Not part of this class');

    await user.click(screen.getByLabelText('Show the job standard'));
    expect(await screen.findByText(/Authoritative baseline/)).toBeInTheDocument();
  });

  it('checks the duties on the same page, then continues to the requirements without the envelope overview', async () => {
    const user = userEvent.setup();
    countChecks('in_envelope');
    open();

    await fillDepartment(user);
    await user.type(screen.getAllByRole('textbox', { name: /^Wording: / })[0], ' Weekly.');
    await user.click(await screen.findByRole('button', { name: 'Check my duties' }));

    // A change to read: the result is shown on the duties step, before moving on.
    expect(await screen.findByText('Check completed!')).toBeInTheDocument();
    expect(screen.getByTestId('duties-intro')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Continue to requirements →' }));
    expect(await screen.findByTestId('requirements-intro')).toBeInTheDocument();
    expect(screen.getByText('Preferred qualifications')).toBeInTheDocument();
    expect(screen.queryByRole('textbox', { name: 'Job summary' })).not.toBeInTheDocument();
    expect(screen.getByRole('listitem', { current: 'step' })).toHaveTextContent('Requirements');
  });

  it('starts with the class title as the working title, and suggests departments as one is typed', async () => {
    open();

    expect(await screen.findByLabelText('Working title')).toHaveValue('Lab Ast 1');
    const department = screen.getByLabelText(/^Department(?! code)/);
    await waitFor(() => expect(department.getAttribute('list')).toBeTruthy());
    const options = [...document.querySelectorAll(`#${CSS.escape(department.getAttribute('list')!)} option`)].map((o) =>
      o.getAttribute('value')
    );
    expect(options).toEqual(['Animal Science', 'Entomology/Nematology', 'Plant Pathology', 'Plant Sciences']);
  });

  it('moves straight on to the requirements when the check has nothing to review', async () => {
    const user = userEvent.setup();
    countChecks('in_envelope');
    open();

    await fillDepartment(user);
    await user.click(await screen.findByRole('button', { name: 'Check my duties' }));

    expect(await screen.findByTestId('requirements-intro')).toBeInTheDocument();
    expect(screen.getByTestId('duties-passed')).toHaveTextContent('Your duties fit the class');
    expect(screen.getByRole('listitem', { current: 'step' })).toHaveTextContent('Requirements');
  });

  it('starts from the class’s summary, which is sent only once the author rewrites it', async () => {
    const user = userEvent.setup();
    open();
    const box = await screen.findByRole('textbox', { name: 'Job summary' });

    // Unchanged (case and spacing aside), the class's summary stands.
    await user.type(box, '  ');
    expect((await sentOnCheck(user)).jobSummary).toBeNull();
  });

  it('checks a rewritten summary with the other changes, shows its verdict under it, and can put the class’s back', async () => {
    const user = userEvent.setup();
    const seen: BuildRequest[] = [];
    testServer.use(
      http.post('/api/build/check', async ({ request }) => {
        const body = (await request.json()) as BuildRequest;
        seen.push(body);
        return HttpResponse.json<EnvelopeCheckResponse>({
          ...verdict('in_envelope'),
          changes: [
            { kind: 'summary', original: 'x', reason: 'Describes the same plant care work.', text: body.jobSummary ?? '', verdict: 'in_envelope' },
          ],
        });
      })
    );
    open();
    const box = await screen.findByRole('textbox', { name: 'Job summary' });
    const classSummary = (box as HTMLTextAreaElement).value;
    await user.clear(box);
    await user.type(box, 'Runs the teaching greenhouse.');
    expect(screen.getByText('edited')).toBeInTheDocument();
    await fillDepartment(user);
    await user.click(screen.getByRole('button', { name: 'Check my duties' }));

    expect(await screen.findByTestId('line-verdict')).toHaveTextContent('✓ Fits the class — Describes the same plant care work.');
    expect(seen[0].jobSummary).toBe('Runs the teaching greenhouse.');

    await user.click(screen.getByRole('button', { name: 'Use the class’s summary' }));
    expect(box).toHaveValue(classSummary);
    expect(screen.queryByTestId('line-verdict')).not.toBeInTheDocument();
  });

  it('needs a summary before the duties can be checked', async () => {
    const user = userEvent.setup();
    open();
    await fillDepartment(user);
    await user.clear(await screen.findByRole('textbox', { name: 'Job summary' }));

    expect(screen.getByText('A job description needs a summary.')).toBeInTheDocument();
    expect(screen.getByTestId('build-gate-reason')).toHaveTextContent('Write a job summary, or use the class’s.');
    expect(screen.getByRole('button', { name: 'Check my duties' })).toBeDisabled();
  });

  it('says a check can take a minute or so while it runs', async () => {
    const user = userEvent.setup();
    const { promise: answered, resolve: release } = Promise.withResolvers<void>();
    testServer.use(
      http.post('/api/build/check', async () => {
        await answered;
        return HttpResponse.json(verdict('in_envelope'));
      })
    );
    open();
    await fillDepartment(user);

    await user.click(await screen.findByRole('button', { name: 'Check my duties' }));
    expect(await screen.findByTestId('slow-note')).toHaveTextContent('This can take a minute or so.');

    release();
    await screen.findByTestId('requirements-intro');
    expect(screen.queryByTestId('slow-note')).not.toBeInTheDocument();
  });

  it('does not check twice when nothing changed since the duties check', async () => {
    const user = userEvent.setup();
    const checks = countChecks('in_envelope');
    open();

    await fillDepartment(user);
    await checkAndContinue(user);
    await user.click(await screen.findByRole('button', { name: 'Assemble the JD →' }));

    expect(await screen.findByTestId('build-outcome')).toHaveTextContent('Great! Your JD passed.');
    expect(checks).toHaveLength(1);
  });

  it('checks again when a requirement was added, and lets the author decide when it does not fit', async () => {
    const user = userEvent.setup();
    const checks = countChecks('in_envelope', 'out_of_envelope');
    open();

    await fillDepartment(user);
    await checkAndContinue(user);
    await user.type(await screen.findByPlaceholderText('Add to preferred qualifications…'), 'Sets the unit budget{Enter}');
    await user.click(screen.getByRole('button', { name: 'Assemble the JD →' }));

    expect(await screen.findByText('Final check — a few things to look at')).toBeInTheDocument();
    expect(checks).toHaveLength(2);
    expect(checks[1].addedItems).toContain('Sets the unit budget');

    // The same build again is the author's decision to go ahead — not a third check.
    await user.click(screen.getByRole('button', { name: 'Assemble anyway →' }));
    expect(await screen.findByTestId('build-outcome')).toBeInTheDocument();
    expect(checks).toHaveLength(2);
  });

  it('ends with the outcome, downloads and next steps, and goes back to make changes', async () => {
    const user = userEvent.setup();
    countChecks('in_envelope');
    open();

    await fillDepartment(user);
    await checkAndContinue(user);
    await user.click(await screen.findByRole('button', { name: 'Assemble the JD →' }));

    expect(await screen.findByTestId('build-outcome')).toHaveTextContent('Great! Your JD passed.');
    expect(screen.getByRole('button', { name: '⤓ Download PDF' })).toBeEnabled();
    expect(screen.getByRole('region', { name: 'Send this job description to the Service Channel' })).toBeInTheDocument();
    expect(screen.getByRole('listitem', { current: 'step' })).toHaveTextContent('Your JD');

    await user.click(screen.getByRole('button', { name: 'Make changes' }));
    await waitFor(() => expect(screen.getByTestId('duties-intro')).toBeInTheDocument());
  });

  it('says plainly whether the build fits, and offers no better-fit search when it does', async () => {
    const user = userEvent.setup();
    countChecks('borderline');
    open();

    await fillDepartment(user);
    await user.click(await screen.findByRole('button', { name: 'Check my duties' }));

    expect(await screen.findByText('Check completed!')).toBeInTheDocument();
    expect(screen.getByText('Fits class')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Look for a better fit' })).not.toBeInTheDocument();
  });

  it('says plainly when the build does not fit', async () => {
    const user = userEvent.setup();
    countChecks('out_of_envelope');
    open();

    await fillDepartment(user);
    await user.click(await screen.findByRole('button', { name: 'Check my duties' }));

    expect(await screen.findByText('Doesn’t fit class')).toBeInTheDocument();
    expect(screen.getByText('Check completed — take a look')).toBeInTheDocument();
  });

  it('edits a duty in place: marked edited, not counted as customization, and undoable', async () => {
    const user = userEvent.setup();
    open();
    await screen.findByTestId('duties-intro');

    const box = screen.getAllByRole('textbox', { name: /^Wording: / })[0] as HTMLTextAreaElement;
    const original = box.value;
    expect(screen.queryByText('edited')).not.toBeInTheDocument();

    await user.clear(box);
    await user.type(box, 'Runs the greenhouse irrigation schedule.');

    expect(screen.getByText('edited')).toBeInTheDocument();
    // Its checkbox still names the standard line, so it can be found after the edit.
    expect(screen.getByRole('checkbox', { name: `Include: ${original}` })).toBeChecked();

    // Undo puts the standard wording back, and it no longer counts.
    await user.click(screen.getByRole('button', { name: 'Undo edit' }));
    expect(screen.getAllByRole('textbox', { name: /^Wording: / })[0]).toHaveValue(original);
    expect(screen.queryByText('edited')).not.toBeInTheDocument();
    expect(screen.queryByTestId('customization')).not.toBeInTheDocument();
  });

  it('sends an edited duty in place of the standard one, and to the envelope check as a comparison', async () => {
    const user = userEvent.setup();
    open();
    await screen.findByTestId('duties-intro');
    const box = screen.getAllByRole('textbox', { name: /^Wording: / })[0] as HTMLTextAreaElement;
    const original = box.value;
    await user.clear(box);
    await user.type(box, 'Runs the greenhouse irrigation schedule.');

    const sent = await sentOnCheck(user);

    const duties = sent.keptResponsibilities.flatMap((r) => r.duties);
    expect(duties).toContain('Runs the greenhouse irrigation schedule.');
    expect(duties).not.toContain(original);
    expect(sent.addedItems).not.toContain('Runs the greenhouse irrigation schedule.');
    expect(sent.editedItems).toEqual([{ original, text: 'Runs the greenhouse irrigation schedule.' }]);
  });

  it('shows each change\'s verdict and reason under the line itself, with no separate list', async () => {
    const user = userEvent.setup();
    testServer.use(
      http.post('/api/build/check', () =>
        HttpResponse.json<EnvelopeCheckResponse>({
          ...verdict('in_envelope'),
          changes: [
            { kind: 'added', original: null, reason: 'Falls within Plant care, which already covers growth records.', text: 'Logs greenhouse temperatures.', verdict: 'in_envelope' },
            { kind: 'edited', original: 'x', reason: 'The same duty, reworded.', text: 'Waters and feeds plants.', verdict: 'borderline' },
          ],
          rationale: 'Both changes sit within the class’s plant care duties, so the position still fits.',
        })
      )
    );
    open();
    await screen.findByTestId('duties-intro');
    const box = screen.getAllByRole('textbox', { name: /^Wording: / })[0];
    await user.clear(box);
    await user.type(box, 'Waters and feeds plants.');
    await user.type(screen.getAllByPlaceholderText('Add a duty to this function…')[0], 'Logs greenhouse temperatures.{Enter}');
    await fillDepartment(user);
    await user.click(screen.getByRole('button', { name: 'Check my duties' }));

    const verdicts = await screen.findAllByTestId('line-verdict');
    expect(verdicts.map((v) => v.textContent)).toEqual([
      '~ Stretches the class — The same duty, reworded.',
      '✓ Fits the class — Falls within Plant care, which already covers growth records.',
    ]);
    // Each sits under its own line.
    expect(verdicts[0].closest('li')).toContainElement(screen.getByDisplayValue('Waters and feeds plants.'));
    expect(screen.queryByTestId('checked-changes')).not.toBeInTheDocument();
  });

  it('needs checking again after an edit, and only then continues', async () => {
    const user = userEvent.setup();
    countChecks('in_envelope', 'in_envelope');
    open();
    await fillDepartment(user);
    const box = screen.getAllByRole('textbox', { name: /^Wording: / })[0];
    await user.type(box, ' Weekly.');
    await user.click(await screen.findByRole('button', { name: 'Check my duties' }));
    await screen.findByRole('button', { name: 'Continue to requirements →' });

    await user.type(box, ' Again.');

    expect(screen.getByTestId('check-stale')).toHaveTextContent('check them again');
    expect(screen.queryByRole('button', { name: 'Continue to requirements →' })).not.toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Check my duties' }));
    expect(await screen.findByRole('button', { name: 'Continue to requirements →' })).toBeEnabled();
  });

  it('needs at least one duty under each kept responsibility', async () => {
    const user = userEvent.setup();
    open();
    await fillDepartment(user);
    const duty = screen.getAllByRole('checkbox', { name: /^Include: / });
    const firstFunction = screen.getAllByRole('checkbox', { name: /^Include [^:]/ })[0];
    const card = firstFunction.closest('div.rounded-lg') as HTMLElement;
    for (const d of duty.filter((c) => card.contains(c))) {
      await user.click(d);
    }

    expect(within(card).getByTestId('function-needs-duty')).toHaveTextContent('Keep at least one duty');
    expect(screen.getByTestId('build-gate-reason')).toHaveTextContent(/has no duties left — keep at least one, or drop the whole responsibility/);
    expect(screen.getByRole('button', { name: 'Check my duties' })).toBeDisabled();

    // Dropping the whole responsibility instead is fine (once the time is rebalanced).
    await user.click(firstFunction);
    expect(screen.queryByTestId('function-needs-duty')).not.toBeInTheDocument();
  });

  it('drops a whole line with its checkbox, which then cannot be edited', async () => {
    const user = userEvent.setup();
    open();
    await screen.findByTestId('duties-intro');
    const box = screen.getAllByRole('textbox', { name: /^Wording: / })[0] as HTMLTextAreaElement;
    const text = box.value;

    await user.click(screen.getByRole('checkbox', { name: `Include: ${text}` }));

    expect(box).toBeDisabled();
    expect(box).toHaveClass('line-through');
    const sent = await sentOnCheck(user);
    expect(sent.keptResponsibilities.flatMap((r) => r.duties)).not.toContain(text);
  });

  it('explains why an added item that the class already covers was not included', async () => {
    const user = userEvent.setup();
    open();

    const add = (await screen.findAllByPlaceholderText('Add a duty to this function…'))[0];
    const existing = screen.getAllByRole('textbox', { name: /^Wording: / })[0] as HTMLTextAreaElement;
    const text = existing.value.trim();
    await user.type(add, `${text}{Enter}`);

    // Shown under the box it was typed in, not at the top of the page.
    const refusal = await screen.findByTestId('add-refusal');
    expect(refusal).toHaveTextContent(/^You added “.+”, and it already fits within “.+”, so it was not included\.$/);
    expect(add.parentElement?.parentElement).toContainElement(refusal);

    // Typing again clears it.
    await user.type(add, 'x');
    expect(screen.queryByTestId('add-refusal')).not.toBeInTheDocument();
  });

  it('goes back a step from the progress bar, with no separate back buttons', async () => {
    const user = userEvent.setup();
    countChecks('in_envelope');
    open();

    await fillDepartment(user);
    await checkAndContinue(user);
    expect(screen.queryByRole('button', { name: /Back to duties/ })).not.toBeInTheDocument();
    // Later steps are not links: they are reached by passing the check.
    expect(screen.queryByRole('button', { name: 'Your JD' })).not.toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Duties' }));
    expect(await screen.findByTestId('duties-intro')).toBeInTheDocument();
  });

  it('says how many job descriptions the envelope was built from', async () => {
    open();

    await screen.findByTestId('duties-intro');
    expect(screen.getByText(/^Built from \d+ job descriptions?$/)).toBeInTheDocument();
    expect(screen.queryByText('AI-synthesized')).not.toBeInTheDocument();
  });

  it('requires the department before the duties can be checked', async () => {
    const user = userEvent.setup();
    open();

    const check = await screen.findByRole('button', { name: 'Check my duties' });
    expect(check).toBeDisabled();
    expect(screen.getByTestId('build-gate-reason')).toHaveTextContent('Enter the department before continuing.');
    expect(screen.getByLabelText(/^Department(?! code)/)).toHaveAttribute('aria-required', 'true');

    await fillDepartment(user);
    expect(check).toBeEnabled();
    expect(screen.queryByTestId('build-gate-reason')).not.toBeInTheDocument();
  });

  describe('supervision', () => {
    it('locks a non-supervisory role at No, and lets it lead', async () => {
      const user = userEvent.setup();
      asClass({ cannotSupervise: 'Only supervisor and manager classes can supervise. This position may lead.', isSupervisory: false });
      open();

      const supervises = await screen.findByLabelText('Supervises');
      expect(supervises).toHaveValue('no');
      expect(supervises).toBeDisabled();
      expect(screen.getByTestId('cannot-supervise')).toHaveTextContent('Only supervisor and manager classes can supervise.');
      expect(screen.getByLabelText('Leads')).toBeEnabled();
      expect(screen.getByLabelText('Leads')).toHaveValue('no');
      expect(screen.queryByLabelText(/How many people/)).not.toBeInTheDocument();

      const sent = await sentOnCheck(user);
      expect([sent.supervises, sent.supervisesCount, sent.leads]).toEqual([false, null, false]);
    });

    it('starts a supervisor role at Supervises: Yes and Leads: No, and requires how many it supervises', async () => {
      const user = userEvent.setup();
      asClass({ cannotSupervise: null, isSupervisory: true, title: 'Lab Supervisor 2' });
      open();

      expect(await screen.findByLabelText('Supervises')).toHaveValue('yes');
      // A supervisor may also lead, but rarely does.
      expect(screen.getByLabelText('Leads')).toHaveValue('no');
      expect(screen.getByLabelText('Leads')).toBeEnabled();
      await fillDepartment(user);
      expect(screen.getByRole('button', { name: 'Check my duties' })).toBeDisabled();
      expect(screen.getByTestId('build-gate-reason')).toHaveTextContent('Enter how many people this position supervises.');

      await user.type(screen.getByLabelText(/How many people/), '4');
      const checks = countChecks('in_envelope');
      await user.click(screen.getByRole('button', { name: 'Check my duties' }));
      await waitFor(() => expect(checks).toHaveLength(1));
      expect([checks[0].supervises, checks[0].supervisesCount]).toEqual([true, 4]);
    });

    it('never lets a union-represented class supervise, but lets it lead', async () => {
      const user = userEvent.setup();
      asClass({
        bargainingUnit: 'SV',
        cannotSupervise: 'This is a union-represented class (SV), so it can’t supervise. It may lead.',
        isRepresented: true,
        isSupervisory: true,
        title: 'Student Services Supervisor 2 SV',
      });
      open();

      const supervises = await screen.findByLabelText('Supervises');
      expect(supervises).toHaveValue('no');
      expect(supervises).toBeDisabled();
      expect(screen.getByTestId('cannot-supervise')).toHaveTextContent(/union-represented class \(SV\), so it can.t supervise\. It may lead\./);
      expect(screen.getByLabelText('Leads')).toBeEnabled();

      await user.selectOptions(screen.getByLabelText('Leads'), 'yes');
      const sent = await sentOnCheck(user);
      expect([sent.supervises, sent.leads]).toEqual([false, true]);
    });

    it('shows the bargaining unit from the title suffix', async () => {
      asClass({ bargainingUnit: 'SV', isRepresented: true, title: 'Student Services Advisor 3 SV' });
      open();

      expect(await screen.findByTestId('envelope-facts')).toHaveTextContent('Bargaining unitSV');
    });
  });

  it('has a Home link in the top navigation', async () => {
    open();

    await screen.findByTestId('duties-intro');
    expect(screen.getByRole('link', { name: 'Home' })).toHaveAttribute('href', '/');
  });
});
