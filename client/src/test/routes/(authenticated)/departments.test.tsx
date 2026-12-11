import { renderRoute, setupRouteTest } from '@/test/renderRoute.tsx';
import { testServer } from '@/test/mswUtils.ts';
import { fillDepartment } from '@/test/build.ts';
import type { BuildRequest, DepartmentGroupsResponse, DepartmentTemplateInfo } from '@/lib/contracts.ts';
import { mockClassProfile } from '@/mocks/handlers.ts';
import { screen, waitFor, within } from '@testing-library/react';
import { userEvent } from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { describe, expect, it, vi } from 'vitest';

const SLUG = '009605-lab-ast-1';

// Synthetic: the shape of a class's department templates, none of the corpus's content.
const templates: DepartmentTemplateInfo[] = [
  { id: 5, jdCount: 6, label: 'Med: Int Med Cardiology', unitName: 'UC Davis Health' },
  { id: 6, jdCount: 4, label: 'Med: Pediatrics', unitName: 'UC Davis Health' },
  { id: 7, jdCount: 52, label: 'Cmp: Plant Sciences', unitName: 'Campus' },
];

const withTemplates = () =>
  testServer.use(http.get('/api/classes/:slug', ({ params, request }) => mockClassProfile(String(params.slug), request, templates)));

describe('department templates on the class page', () => {
  setupRouteTest();

  it('lists none when the class has none', async () => {
    renderRoute({ initialPath: `/class/${SLUG}` });

    await screen.findByTestId('duties-intro');
    expect(screen.queryByTestId('department-templates')).not.toBeInTheDocument();
  });

  it('lists the class’s department templates by unit, Med first, each opening on its template', async () => {
    withTemplates();
    renderRoute({ initialPath: `/class/${SLUG}` });

    const list = await screen.findByTestId('department-templates');
    expect(within(list).getAllByRole('listitem').map((li) => li.textContent)).toEqual([
      'UC Davis Health: Med: Int Med Cardiology (6 JDs) · Med: Pediatrics (4 JDs)',
      'Campus: Cmp: Plant Sciences (52 JDs)',
    ]);
    expect(within(list).getByRole('link', { name: 'Med: Pediatrics' })).toHaveAttribute('href', `/class/${SLUG}?dept=6`);
    // Below how many JDs the class's envelope was built from.
    expect(screen.getByText(/^Built from \d+ job descriptions?$/).compareDocumentPosition(list) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
  });

  it('marks the template being built from', async () => {
    withTemplates();
    renderRoute({ initialPath: `/class/${SLUG}?dept=5` });

    const list = await screen.findByTestId('department-templates');
    expect(within(list).queryByRole('link', { name: 'Med: Int Med Cardiology' })).not.toBeInTheDocument();
    expect(within(list).getByText('Med: Int Med Cardiology (6 JDs)')).toHaveAttribute('aria-current', 'page');
  });

  it('builds from a department template: named on the page, and sent with every check', async () => {
    const user = userEvent.setup();
    let sent: BuildRequest | null = null;
    testServer.use(
      http.post('/api/build/check', async ({ request }) => {
        sent = (await request.json()) as BuildRequest;
        return HttpResponse.json({ rationale: 'Nothing was added.', verdict: 'in-envelope' });
      })
    );
    renderRoute({ initialPath: `/class/${SLUG}?dept=5` });

    expect(await screen.findByText('Department template · Med: Int Med Cardiology')).toBeInTheDocument();
    expect(screen.getByText('Med: Int Med Cardiology template · built from 6 job descriptions')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: "Use the class's template instead" })).toHaveAttribute('href', `/class/${SLUG}`);
    expect(screen.queryByRole('button', { name: /^Built from/ })).not.toBeInTheDocument();

    await fillDepartment(user);
    await user.click(screen.getByRole('button', { name: 'Check my duties' }));
    await waitFor(() => expect(sent).not.toBeNull());
    expect(sent!.departmentTemplateId).toBe(5);
    expect(sent!.slug).toBe(SLUG);
  });

  it('builds from the class’s own template without one', async () => {
    const user = userEvent.setup();
    let sent: BuildRequest | null = null;
    testServer.use(
      http.post('/api/build/check', async ({ request }) => {
        sent = (await request.json()) as BuildRequest;
        return HttpResponse.json({ rationale: 'Nothing was added.', verdict: 'in-envelope' });
      })
    );
    renderRoute({ initialPath: `/class/${SLUG}` });

    await fillDepartment(user);
    await user.click(await screen.findByRole('button', { name: 'Check my duties' }));
    await waitFor(() => expect(sent).not.toBeNull());
    expect(sent!.departmentTemplateId).toBeNull();
  });
});

const groups: DepartmentGroupsResponse = {
  groups: [
    {
      businessUnit: 'DVMED', classProfileId: 1, classTitle: 'Lab Ast 1', commonLicenses: ['ACLS certification'],
      department: 'Int Med Cardiology', jdCount: 6, label: 'Med: Int Med Cardiology', qualifies: true, slug: SLUG,
      templateId: null, templateJdCount: null, templateUpdatedAt: null, ucJobCode: '009605', unit: 'Med', unitName: 'UC Davis Health',
    },
    {
      businessUnit: 'DVCMP', classProfileId: 1, classTitle: 'Lab Ast 1', commonLicenses: [],
      department: 'Plant Sciences', jdCount: 54, label: 'Cmp: Plant Sciences', qualifies: true, slug: SLUG,
      templateId: 7, templateJdCount: 52, templateUpdatedAt: '2026-12-10T00:00:00Z', ucJobCode: '009605', unit: 'Cmp', unitName: 'Campus',
    },
  ],
  minJds: 4,
};

describe('department templates in the back end', () => {
  setupRouteTest();

  it('collapses to departments, flags a shared license, and creates a template', async () => {
    const user = userEvent.setup();
    const built: unknown[] = [];
    testServer.use(
      http.get('/api/admin/department-templates', () => HttpResponse.json(groups)),
      http.post('/api/admin/department-templates', async ({ request }) => {
        built.push(await request.json());
        return HttpResponse.json({ id: 8, jdCount: 6, label: 'Med: Int Med Cardiology' });
      })
    );
    renderRoute({ initialPath: '/backend/departments' });

    const med = await screen.findByTestId('groups-Med');
    const cardiology = within(med).getByTestId('department');
    expect(cardiology).not.toHaveAttribute('open');
    expect(cardiology.querySelector('summary')).toHaveTextContent('Int Med Cardiology1 class · 6 JDsShared license');

    const cmp = screen.getByTestId('groups-Cmp');
    expect(cmp.querySelector('summary')).not.toHaveTextContent('Shared license');
    expect(cmp).toHaveTextContent('2 new');

    await user.click(within(cardiology).getByText('Int Med Cardiology'));
    expect(cardiology).toHaveAttribute('open');
    expect(cardiology).toHaveTextContent('ACLS certification');
    await user.click(within(cardiology).getByRole('button', { name: 'Create' }));
    await waitFor(() =>
      expect(built).toEqual([{ businessUnit: 'DVMED', classProfileId: 1, department: 'Int Med Cardiology' }])
    );
  });

  it('shows only departments with a shared license when asked', async () => {
    const user = userEvent.setup();
    testServer.use(http.get('/api/admin/department-templates', () => HttpResponse.json(groups)));
    renderRoute({ initialPath: '/backend/departments' });

    await user.click(await screen.findByRole('checkbox', { name: 'Only departments with a shared license' }));
    expect(screen.getByTestId('groups-Med')).toBeInTheDocument();
    expect(screen.queryByTestId('groups-Cmp')).not.toBeInTheDocument();
  });

  it('removes a template after confirming', async () => {
    const user = userEvent.setup();
    const removed: string[] = [];
    vi.spyOn(window, 'confirm').mockReturnValue(true);
    testServer.use(
      http.get('/api/admin/department-templates', () => HttpResponse.json(groups)),
      http.delete('/api/admin/department-templates/:id', ({ params }) => {
        removed.push(String(params.id));
        return HttpResponse.json({ ok: true });
      })
    );
    renderRoute({ initialPath: '/backend/departments' });

    await user.click(within(await screen.findByTestId('groups-Cmp')).getByRole('button', { name: 'Remove' }));
    await waitFor(() => expect(removed).toEqual(['7']));
  });
});
