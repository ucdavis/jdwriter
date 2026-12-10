import { fetchJson } from '../lib/api.ts';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import type { SavedJd, SavedJdListResponse, SharedJdPreview } from '../lib/contracts.ts';

export type JdScope = 'all' | 'mine';

export const savedJdsQueryOptions = (scope: JdScope = 'mine') => ({
  queryFn: () =>
    fetchJson<SavedJdListResponse>(scope === 'all' ? '/api/jds?scope=all' : '/api/jds'),
  queryKey: ['jds', scope] as const,
});

export const useSavedJds = (scope: JdScope = 'mine') => useQuery(savedJdsQueryOptions(scope));

export const savedJdQueryOptions = (id: number) => ({
  queryFn: () => fetchJson<SavedJd>(`/api/jds/${id}`),
  queryKey: ['jds', 'one', id] as const,
});

/** Delete a saved JD. Its corpus copy, if it has one, goes with it. */
export const useDeleteJd = () => {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: (id: number) => fetchJson<{ ok: true }>(`/api/jds/${id}`, { method: 'DELETE' }),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ['jds'] }),
  });
};

/** Share one of your finished JDs by link, or stop sharing it (the link stops working). */
export const useShareJd = (id: number) => {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: (share: boolean) =>
      fetchJson<{ ok: true } | { shareKey: string }>(`/api/jds/${id}/share`, { method: share ? 'POST' : 'DELETE' }),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ['jds', 'one', id] }),
  });
};

export const sharedJdQueryOptions = (key: string) => ({
  queryFn: () => fetchJson<SharedJdPreview>(`/api/jds/shared/${encodeURIComponent(key)}`),
  queryKey: ['jds', 'shared', key] as const,
});

/** Work from a shared JD: a copy saved as your own draft. */
export const useCopySharedJd = (key: string) =>
  useMutation({
    mutationFn: () =>
      fetchJson<{ authoredJdId: number; slug: string }>(`/api/jds/shared/${encodeURIComponent(key)}/copy`, {
        method: 'POST',
      }),
  });
