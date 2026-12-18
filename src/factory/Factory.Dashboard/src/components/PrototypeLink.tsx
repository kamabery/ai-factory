import { cn } from '@/lib/cn'

/**
 * Opens an idea's prototype in a window of its own (spec 30). Its CSP's `sandbox allow-scripts` holds at the top level
 * too, so it runs in an opaque origin; noopener and noreferrer keep it from the board's window.
 */
export function PrototypeLink({ idea, className }: { idea: string; className?: string }) {
  return (
    <a data-open-prototype={idea} href={`/api/ideas/${idea}/prototype/index.html`} target="_blank" rel="noopener noreferrer"
      onClick={(e) => e.stopPropagation()}
      className={cn('chip action cursor-pointer border-brand bg-surface-raised font-semibold text-brand no-underline', className)}>
      Open prototype ↗
    </a>
  )
}
