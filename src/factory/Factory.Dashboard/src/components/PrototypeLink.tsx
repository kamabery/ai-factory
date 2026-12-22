/**
 * Opens an idea's prototype in a window of its own (spec 30), styled and placed as a job's Open preview: beside Abandon
 * in the session's modal. Its CSP's `sandbox allow-scripts` holds at the top level too, so it runs in an opaque origin;
 * noopener and noreferrer keep it from the board's window.
 */
export function PrototypeLink({ idea }: { idea: string }) {
  return (
    <a className="button" id="prototype-btn" data-open-prototype={idea} href={`/api/ideas/${idea}/prototype/index.html`}
      target="_blank" rel="noopener noreferrer">
      <span className="inline-flex items-center rounded-control border border-border-subtle bg-surface-raised px-3.5 py-2 text-sm font-medium text-content hover:border-brand">
        Open prototype
      </span>
    </a>
  )
}
