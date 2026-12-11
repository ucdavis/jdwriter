import { renderRoute, setupRouteTest } from '@/test/renderRoute.tsx';
import { screen, waitFor } from '@testing-library/react';
import { describe, expect, it } from 'vitest';
import '@/test/mswUtils.ts';

describe('home', () => {
  setupRouteTest();

  it('lists ingested classes without a JD count, and marks titles not available yet', async () => {
    renderRoute({ initialPath: '/' });

    await waitFor(() => {
      expect(screen.getByText('Start with the role')).toBeInTheDocument();
    });

    await waitFor(() => {
      expect(screen.getAllByText('not available yet').length).toBeGreaterThan(0);
    });
    // A class you can start carries no badge: the JD count and "ready" added nothing.
    expect(screen.queryByText(/JDs · ready$/)).not.toBeInTheDocument();
    expect(screen.getAllByRole('button', { name: /^Lab Ast 1/ })[0]).toBeEnabled();
  });

  it('warns that the role description is read by AI, so nothing personal belongs in it', async () => {
    renderRoute({ initialPath: '/' });

    expect(await screen.findByText(/^Your description is matched against every ingested job class\. AI reads your description/)).toHaveTextContent(
      /Please leave out personal information/
    );
    // Typed text is sent as written: the note must not claim anything is removed from it.
    expect(screen.getByTestId('no-personal-info')).not.toHaveTextContent(/removed/);
  });

  it('says how to start, and counts the classes available at the bottom of the list', async () => {
    renderRoute({ initialPath: '/' });

    expect(await screen.findByText('Select the job class below to start.')).toBeInTheDocument();
    expect(screen.queryByText(/awaiting ingestion/)).not.toBeInTheDocument();
    expect(await screen.findByTestId('classes-available')).toHaveTextContent(/^\d[\d,]* class(es)? available$/);
  });

  it('disables classes that have no ingested profile', async () => {
    renderRoute({ initialPath: '/' });

    // Authoring against a class with no corpus would produce a JD with no standard to
    // tailor, so the row stays visible for discoverability but is not actionable.
    const seedRow = await waitFor(() =>
      screen.getByRole('button', { name: /Project Policy Analyst 4/ })
    );
    expect(seedRow).toBeDisabled();
  });
});
