import { screen, waitFor } from '@testing-library/react';
import { expect } from 'vitest';
import type { userEvent } from '@testing-library/user-event';

/** The department is required before a build can be checked or assembled. */
export const fillDepartment = async (user: ReturnType<typeof userEvent.setup>) =>
  user.type(await screen.findByLabelText(/^Department(?! code)/), 'Plant Sciences');

/**
 * Check the duties on the duties step, then go on to the requirements. A check with changes to
 * read stays on the duties page until the author continues; one with nothing to review moves on
 * by itself.
 */
export const checkAndContinue = async (user: ReturnType<typeof userEvent.setup>) => {
  const continueButton = () => screen.queryByRole('button', { name: /^Continue (to requirements|anyway) →$/ });
  await user.click(await screen.findByRole('button', { name: 'Check my duties' }));
  await waitFor(() => {
    expect(continueButton() ?? screen.queryByTestId('requirements-intro')).toBeInTheDocument();
  });
  const next = continueButton();
  if (next) {
    await user.click(next);
  }
  await screen.findByTestId('requirements-intro');
};
