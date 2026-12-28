/** A review's Note, which blocked nothing and is still open (spec 43). */
export type OpenNote = { role: string; text: string }

/** Each bullet under a review's `## Notes`, its wrapped lines joined. */
export function openNotes(review: string | null | undefined): string[] {
  const body = /^## Notes[ \t]*\n([\s\S]*?)(?=^## |(?![\s\S]))/m.exec((review ?? '').replaceAll('\r', ''))?.[1] ?? ''
  const notes: string[] = []
  let inBullet = false
  for (const line of body.replace(/<!--[\s\S]*?-->/g, '').split('\n')) {
    const bullet = /^[-*]\s+(.*)$/.exec(line)
    if (bullet) { notes.push(bullet[1].trim()); inBullet = true }
    else if (inBullet && /^\s+\S/.test(line)) notes[notes.length - 1] += ` ${line.trim()}`
    else inBullet = false
  }
  return notes.filter((n) => n && !/^none\.?$/i.test(n))
}

/** The rework note as the builder reads it: the human's words, then the notes they left ticked. */
export const withNotes = (note: string, ticked: OpenNote[]) =>
  ticked.length === 0 ? note : `${note}\n\nAlso fix these notes from the reviews:\n${ticked.map((n) => `- [${n.role}] ${n.text}`).join('\n')}`
