import { fetchJson } from '../lib/api.ts';
import { uploadBody } from '../lib/uploads.ts';
import { queryOptions, useMutation, useQueryClient } from '@tanstack/react-query';
import type {
  DepartmentOption,
  AssembledJd,
  BetterFitResponse,
  BuildRequest,
  ClassifyProposedRequest,
  ClassifyRequest,
  ClassifyResponse,
  ClassifyStartRequest,
  CoverageCheckRequest,
  CoverageReport,
  EnvelopeCheckResponse,
  EnvelopeSaveRequest,
  EnvelopeSaveResponse,
  ExtractResponse,
  FitRewriteRequest,
  FitRewriteResponse,
  FitReview,
  FitSuggestRequest,
  FitSuggestResponse,
  IntakeRequest,
  IntakeResponse,
  ProposedAssessment,
} from '../lib/contracts.ts';

const post = <TBody, TResult>(url: string) => (body: TBody) =>
  fetchJson<TResult>(url, { body: JSON.stringify(body), method: 'POST' });

/**
 * Departments to suggest as one is typed: every department a JD names or an author typed on a
 * finished JD, once each, in readable case, with its UCPath code where one is known. Suggestions
 * only — a department or code not on the list is still accepted. Keyed under 'jds' so saving a JD
 * (which invalidates 'jds') brings a new one in at once.
 */
export const departmentsQueryOptions = () =>
  queryOptions({
    queryFn: () => fetchJson<{ departments: DepartmentOption[] }>('/api/build/departments'),
    queryKey: ['jds', 'departments'] as const,
    select: (data) => data.departments,
    staleTime: 60 * 60 * 1000,
  });

/** Free-text role description to ranked classes. */
export const useIntakeMatch = () =>
  useMutation({
    mutationFn: post<IntakeRequest, IntakeResponse>('/api/intake/match'),
  });

/**
 * Upload a document and get its text back WITHOUT classifying it. Deliberate: it lets
 * the user see a mangled PDF and fix it before spending a classification call.
 */
export const useExtractDocument = () =>
  useMutation({
    mutationFn: async (file: File) => {
      // No Content-Type header — the browser must set the multipart boundary itself.
      return fetchJson<ExtractResponse>('/api/classify/extract', {
        body: await uploadBody([file]),
        method: 'POST',
      });
    },
  });

export const useClassify = () =>
  useMutation({
    mutationFn: post<ClassifyRequest, ClassifyResponse>('/api/classify'),
  });

/**
 * The unit's proposed code, assessed against a ranked description. Asked for once the ranking is
 * back — a second request, so neither runs long — and kept for the session, so leaving the page
 * and returning doesn't ask again. Not retried: each try is a model call.
 */
export const proposedAssessmentQueryOptions = (body: ClassifyProposedRequest) =>
  queryOptions({
    queryFn: () =>
      fetchJson<{ proposed: ProposedAssessment | null }>('/api/classify/proposed', {
        body: JSON.stringify(body),
        method: 'POST',
      }),
    queryKey: ['classify', 'proposed', body] as const,
    retry: false,
    staleTime: Infinity,
  });

/**
 * Start a JD in a recommended class from the description just classified: the class's standard,
 * with the description's own work merged in. Saved as a draft to open in the build screen.
 */
export const useStartJdFromClass = () => {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: post<ClassifyStartRequest, FitRewriteResponse>('/api/classify/start-jd'),
    // The draft appears in the saved-JD lists, and the JD is now dealt with on Reclassification.
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: ['jds'] });
      void queryClient.invalidateQueries({ queryKey: ['fit'] });
    },
  });
};

export const useEnvelopeCheck = () =>
  useMutation({
    mutationFn: post<BuildRequest, EnvelopeCheckResponse>('/api/build/check'),
  });

/** Is there a class that fits this build better than its own? One model call, any verdict. */
export const useBetterFit = () =>
  useMutation({
    mutationFn: post<BuildRequest, BetterFitResponse>('/api/build/better-fit'),
  });

export const useAssembleJd = () => {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: post<BuildRequest, AssembledJd>('/api/build/assemble'),
    // Every assembly is saved, so the saved-JD lists are stale afterwards.
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ['jds'] }),
  });
};

/** Save the build as a draft: no model, never in the corpus, reopened with Continue editing. */
export const useSaveDraft = () => {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: post<BuildRequest, { authoredJdId: number }>('/api/build/draft'),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ['jds'] }),
  });
};

export const useSaveEnvelope = () => {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: post<EnvelopeSaveRequest, EnvelopeSaveResponse>('/api/envelope/save'),
    onSuccess: (_result, variables) => {
      // The saved envelope drives the authoring flow, so every view of this class is
      // now stale — including the list, where the source badge changes to edited.
      void queryClient.invalidateQueries({ queryKey: ['classes', variables.slug] });
      void queryClient.invalidateQueries({ queryKey: ['classes'] });
    },
  });
};

/** Checks the envelope currently on screen, not the saved one. */
export const useCheckCoverage = () =>
  useMutation({
    mutationFn: post<CoverageCheckRequest, CoverageReport>('/api/envelope/coverage'),
  });

export const useSuggestClass = () =>
  useMutation({
    mutationFn: post<FitSuggestRequest, FitSuggestResponse>('/api/fit/suggest'),
  });

/** Mark a low-coverage JD as reviewed: it belongs in its class. */
export const useReviewFit = () => {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: (body: { note?: string; slug: string; sourceFile: string }) =>
      fetchJson<FitReview>('/api/fit/reviews', { body: JSON.stringify(body), method: 'POST' }),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ['fit'] }),
  });
};

/** Undo a review: the JD goes back to the work queue. */
export const useUnreviewFit = () => {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: (sourceFile: string) =>
      fetchJson<null>(`/api/fit/reviews?sourceFile=${encodeURIComponent(sourceFile)}`, { method: 'DELETE' }),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ['fit'] }),
  });
};

/** How a JD in a class was dealt with on Reclassification, or null. */
export const fitReviewQueryOptions = (slug: string, sourceFile: string) => ({
  queryFn: () =>
    fetchJson<FitReview | null>(
      `/api/fit/reviews?slug=${encodeURIComponent(slug)}&sourceFile=${encodeURIComponent(sourceFile)}`
    ),
  queryKey: ['fit', 'review', slug, sourceFile] as const,
});

/**
 * Rewrite a misfitting JD to fit a class, saved as a draft for review. One model call that
 * only maps the incumbent's work onto the class's functions; the text and % time are built
 * from the envelope and the incumbent's own JD.
 */
export const useRewriteToFit = () => {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: post<FitRewriteRequest, FitRewriteResponse>('/api/fit/rewrite'),
    // The draft appears in the saved-JD lists.
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ['jds'] }),
  });
};
