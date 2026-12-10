import { appUrl } from '@/lib/basePath.ts';
import { useState } from 'react';

/** The full address of an app page, as someone else would open it. */
export const shareUrl = (path: string): string => new URL(appUrl(path), window.location.origin).href;

/**
 * Copies a link to the clipboard and says so. Where the browser won't allow it, the link is shown
 * to copy by hand instead.
 */
export const CopyLink = ({ className, label = 'Copy link', path }: { className?: string; label?: string; path: string }) => {
  const [state, setState] = useState<'copied' | 'failed' | 'idle'>('idle');
  const url = shareUrl(path);

  const copy = async () => {
    try {
      await navigator.clipboard.writeText(url);
      setState('copied');
    } catch {
      setState('failed');
    }
  };

  return (
    <span className="inline-flex flex-wrap items-center gap-2">
      <button className={className ?? 'btn btn-ghost btn-sm'} onClick={() => void copy()} type="button">
        {label}
      </button>
      <span className="text-sm text-base-content/70" role="status">
        {state === 'copied' ? 'Link copied.' : ''}
      </span>
      {state === 'failed' ? (
        <input
          aria-label="Link to copy"
          className="input input-bordered input-sm w-full max-w-md"
          onFocus={(e) => e.target.select()}
          readOnly
          value={url}
        />
      ) : null}
    </span>
  );
};
