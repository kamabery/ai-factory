import { LinkButton } from '@/components/ui/button'

/**
 * Opens an idea's prototype in a window of its own (spec 30), from the session window's bar: its main button while the
 * prototype is what the human decides (`main`, spec 40, U9). Its CSP's `sandbox allow-scripts` holds at the top level
 * too, so it runs in an opaque origin; the link's noopener and noreferrer keep it from the board's window.
 */
export function PrototypeLink({ idea, main }: { idea: string; main: boolean }) {
  return (
    <LinkButton id="prototype-btn" variant={main ? 'primary' : 'secondary'} data-open-prototype={idea} href={`/api/ideas/${idea}/prototype/index.html`}>
      Open prototype
    </LinkButton>
  )
}
