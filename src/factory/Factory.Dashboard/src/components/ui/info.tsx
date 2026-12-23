import { useId, useState } from 'react'

const WIDTH = 288
/** Room the longest text needs below its button; with less, it opens above. */
const ROOM = 180

/**
 * A round "i" that explains what it sits beside: on hover, on keyboard focus and on a tap; Escape or leaving closes it; one that
 * has the focus stays open when the pointer moves away.
 * The text is placed in the window rather than the page, so a scrolling board cannot clip it.
 */
export function Info({ label, text }: { label: string; text: string }) {
  const id = useId()
  const [at, setAt] = useState<{ left: number; top?: number; bottom?: number } | null>(null)
  const show = (el: HTMLElement) => {
    const r = el.getBoundingClientRect()
    const left = Math.max(8, Math.min(r.left, window.innerWidth - WIDTH - 8))
    const above = window.innerHeight - r.bottom < ROOM && r.top > ROOM
    setAt(above ? { left, bottom: window.innerHeight - r.top + 6 } : { left, top: r.bottom + 6 })
  }
  const hide = () => setAt(null)
  return (
    <>
      <button type="button" data-info aria-label={`About ${label}`} aria-describedby={at ? id : undefined}
        onMouseEnter={(e) => show(e.currentTarget)} onMouseLeave={(e) => { if (document.activeElement !== e.currentTarget) hide() }}
        onFocus={(e) => show(e.currentTarget)} onBlur={hide} onClick={(e) => show(e.currentTarget)}
        onKeyDown={(e) => { if (e.key === 'Escape') hide() }}
        className="inline-flex size-[18px] shrink-0 cursor-pointer items-center justify-center rounded-pill border border-border-strong text-[11px] leading-none font-normal text-content-muted hover:border-brand hover:text-content focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-focus-ring">
        i
      </button>
      {at && (
        <span role="tooltip" id={id} style={{ ...at, width: WIDTH }}
          className="pointer-events-none fixed z-40 rounded-surface border border-border-strong bg-surface-raised px-3.5 py-3 text-[13px] leading-normal font-normal text-content shadow-overlay [writing-mode:horizontal-tb]">
          {text}
        </span>
      )}
    </>
  )
}
