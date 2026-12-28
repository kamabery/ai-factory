import { describe, expect, it } from 'vitest'
import { cardState, doing, phaseSteps, prototypeApproved, sessionLog, waitingText, type Phase } from './session'

const scaffold = (stage: string): Phase => ({ name: 'scaffold', job: 'J-2', stage, pr: null })

describe('the session stepper', () => {
  it('lights the current phase; the ones before it are done', () => {
    expect(phaseSteps({ name: 'brief' }, 'J-2')).toEqual([
      { key: 'brief', label: 'Brief', state: 'now' }, { key: 'scaffold', label: 'Scaffold (J-2)', state: 'todo' },
      { key: 'specs', label: 'Specs', state: 'todo' }, { key: 'build', label: 'Build', state: 'todo' },
    ])
    expect(phaseSteps({ name: 'specs' }, 'J-2').map((s) => s.state)).toEqual(['done', 'done', 'now', 'todo'])
    expect(phaseSteps({ name: 'build', jobs: [] }, 'J-2').map((s) => s.state)).toEqual(['done', 'done', 'done', 'now'])
    // Before the brief is confirmed there is no bootstrap yet.
    expect(phaseSteps({ name: 'brief' }, null)[1].label).toBe('Scaffold')
    // An existing repo has nothing to scaffold (spec 40).
    expect(phaseSteps({ name: 'specs' }, null, false, true, false).map((s) => `${s.label}:${s.state}`)).toEqual(['Brief:done', 'Prototype:done', 'Specs:now', 'Build:todo'])
  })

  it('says in plain text what each phase waits on', () => {
    const s = { status: 'idle', target: 'sim/shelf', newTarget: true }
    expect(waitingText({ name: 'brief' }, { ...s, pending: { name: 'submit_brief' } })).toBe('Confirm the brief below. Confirming it also approves the bootstrap job that creates the repo.')
    expect(waitingText({ name: 'brief' }, s)).toBe('Answer Claude: it grills you, then proposes a brief.')
    expect(waitingText(scaffold('build'), s)).toBe('J-2 is scaffolding shelf (building). Nothing to do until it is ready for review.')
    expect(waitingText(scaffold('review'), s)).toBe('J-2 is scaffolding shelf (in review). Nothing to do until it is ready for review.')
    expect(waitingText(scaffold('ready'), s)).toBe('J-2 is ready for review: merge the shelf scaffold. Claude then writes the specs, with no click.')
    expect(waitingText(scaffold('backlog'), s)).toBe('J-2 was not approved: its approval was refused. Approve it on its row in Ideas once that is fixed.')
    expect(waitingText(scaffold('blocked'), s)).toBe('J-2 is blocked: open it on the board to see why.')
    expect(waitingText({ name: 'specs' }, { ...s, status: 'running' })).toBe('Claude is reading the new repo and writing the specs.')
    expect(waitingText({ name: 'specs' }, { ...s, specs: [{ k: 1 }] })).toBe('Decide each spec below.')
    expect(waitingText({ name: 'specs' }, { ...s, status: 'error' })).toBe('Writing the specs failed: Retry below.')
    expect(waitingText({ name: 'specs' }, s)).toBe('Starting the specs…')
    expect(waitingText({ name: 'build', jobs: [{ id: 'J-3', stage: 'build' }, { id: 'J-4', stage: 'backlog' }] }, s)).toBe('The approved specs are building: follow them here or on the board.')
    expect(waitingText({ name: 'build', jobs: [{ id: 'J-4', stage: 'backlog' }] }, s)).toBe('The specs wait for approval: approve them on this card in Ideas when you are ready.')
  })
})

describe('a New repo session (spec 22)', () => {
  const s = { status: 'idle', target: 'sim/todo', newTarget: true }
  it('steps Grill → Scaffold → Review → Merged', () => {
    expect(phaseSteps({ name: 'review', job: 'J-2', stage: 'ready' }, 'J-2', true).map((x) => `${x.label}:${x.state}`))
      .toEqual(['Grill:done', 'Scaffold (J-2):done', 'Review:now', 'Merged:todo'])
  })
  it('says what each step waits on, and whose move it is', () => {
    expect(waitingText({ name: 'grill' }, { ...s, pending: { name: 'submit_product' } })).toBe('Confirm the product below. Confirming it also approves the bootstrap job that creates the repo, with it as docs/PRODUCT.md.')
    expect(waitingText({ name: 'review', job: 'J-2', stage: 'ready' }, s)).toBe('J-2 is ready for review: merge the todo scaffold. Then start its features one at a time, on the Epics page.')
    expect(waitingText({ name: 'merged' }, s)).toBe('The todo scaffold is merged. Start its features one at a time with Implement, on the Epics page.')
    const x = { id: 'S-1', text: 't', status: 'idle', bootstrap: 'J-2' }
    expect(cardState({ ...x, phase: { name: 'review', job: 'J-2', stage: 'ready' } })).toBe('Ready: merge the scaffold')
    expect(cardState({ ...x, phase: { name: 'merged' } })).toBe('start a feature')
  })
})

describe('the session card', () => {
  const x = { id: 'S-1', text: 't', status: 'idle', bootstrap: 'J-2', target: 'sim/shelf', newTarget: true }
  it('says where a new-repo session is, in one line', () => {
    expect(cardState({ ...x, phase: scaffold('review') })).toBe('waiting for bootstrap J-2 (in review)')
    expect(cardState({ ...x, phase: scaffold('approved') })).toBe('waiting for bootstrap J-2 (approved)')
    expect(cardState({ ...x, phase: scaffold('ready') })).toBe('Ready: merge the scaffold')
    expect(cardState({ ...x, status: 'running', phase: { name: 'specs', undecided: 0 } })).toBe('writing the specs')
    expect(cardState({ ...x, phase: { name: 'specs', undecided: 2 } })).toBe('specs ready to approve')
  })
  // J-070: the card left Prototype for Ideas saying only "Claude is working", which read as a rejected prototype.
  it('says the prototype was approved while the specs are written, on an existing repo too', () => {
    const old = { ...x, bootstrap: null, newTarget: false }
    expect(cardState({ ...old, status: 'running', phase: { name: 'specs', undecided: 0 } }, true)).toBe('prototype approved, writing the specs')
    expect(cardState({ ...old, status: 'running', phase: { name: 'specs', undecided: 0 } })).toBe('writing the specs')
    expect(cardState({ ...old, phase: { name: 'specs', undecided: 1 } }, true)).toBe('spec ready to approve')
    // Claude asked something before writing any, or is changing one it wrote.
    expect(cardState({ ...old, phase: { name: 'specs', undecided: 0 } }, true)).toBe('your turn')
    expect(cardState({ ...old, status: 'running', phase: { name: 'specs', undecided: 1 } }, true)).toBe('Claude is working')
  })
  it('says where the card went when its prototype is approved', () => {
    expect(prototypeApproved({ bootstrap: null })).toBe('Prototype approved. The card is in Ideas now: Claude writes the specs there, then you approve them.')
    expect(prototypeApproved({ bootstrap: 'J-2' })).toBe('Prototype approved. The card is in Ideas now: the specs come once the scaffold is merged.')
    expect(prototypeApproved({ bootstrap: 'J-2', kind: 'repo' })).toBe('Prototype approved. The card is in Ideas now, until the scaffold is merged.')
  })
  it('otherwise says whose turn it is', () => {
    expect(cardState({ ...x, status: 'running', phase: { name: 'brief' } })).toBe('Claude is working')
    expect(cardState({ ...x, phase: { name: 'brief' } })).toBe('your turn')
    expect(cardState({ ...x })).toBe('your turn')
  })
})

// Spec 30: a brief or product that says Prototype: yes has a Prototype step, before the scaffold.
describe('a session with a prototype', () => {
  const s = { status: 'idle', target: 'sim/shelf', newTarget: true }
  it('steps through Prototype before the scaffold, and keeps it once approved', () => {
    expect(phaseSteps({ name: 'prototype', files: 2 }, 'J-2', false, true).map((x) => `${x.label}:${x.state}`))
      .toEqual(['Brief:done', 'Prototype:now', 'Scaffold (J-2):todo', 'Specs:todo', 'Build:todo'])
    expect(phaseSteps({ name: 'specs' }, 'J-2', false, true).map((x) => x.state)).toEqual(['done', 'done', 'done', 'now', 'todo'])
    expect(phaseSteps({ name: 'prototype', files: 0 }, 'J-2', true, true).map((x) => x.label)).toEqual(['Grill', 'Prototype', 'Scaffold (J-2)', 'Review', 'Merged'])
    expect(phaseSteps({ name: 'specs' }, 'J-2').map((x) => x.key)).not.toContain('prototype')
  })
  it('says what the prototype waits on', () => {
    expect(waitingText({ name: 'prototype', files: 2 }, { ...s, pending: { name: 'submit_prototype' } }))
      .toBe('Open the prototype: approve it, or say what to change.')
    expect(waitingText({ name: 'prototype', files: 0 }, { ...s, status: 'running' })).toBe('Claude is designing the prototype.')
    expect(waitingText({ name: 'prototype', files: 0 }, s)).toBe('Answer Claude: it designs the screens, then opens them in a window of their own.')
    expect(cardState({ status: 'idle', phase: { name: 'prototype', files: 2 } })).toBe('your turn')
    expect(cardState({ status: 'running', phase: { name: 'prototype', files: 0 } })).toBe('designing the prototype')
  })
})

describe('what the conversation leaves out', () => {
  it('is what the tools tell the model, and a question round with no questions', () => {
    const use = (id: string, name: string, input: object) => ({ role: 'assistant', content: [{ type: 'tool_use', id, name, input }] })
    const result = (id: string, content: string) => ({ role: 'user', content: [{ type: 'tool_result', tool_use_id: id, content }] })
    const log = sessionLog({ text: 'A todo app', status: 'idle' }, [
      { role: 'user', content: 'prompt' } as never,
      use('q1', 'ask_questions', { questions: [{ question: 'Who uses it?' }] }) as never,
      result('q1', 'Shown to the human. Your turn is over: stop now, say nothing more and call no other tool.') as never,
      use('q2', 'ask_questions', { questions: [] }) as never,
      result('q1', 'Who uses it?\n→ Me') as never,
      use('p', 'submit_product', { markdown: '# P' }) as never,
      result('q2', 'your turn ended with submit_product: stop now and wait for the human\'s answer') as never,
    ], [])
    expect(log.map((e) => [e.kind, e.text])).toEqual([
      ['you', 'A todo app'], ['tool', '? Who uses it?'], ['you', 'Who uses it?\n→ Me'], ['tool', '▸ proposed the product'],
    ])
  })
})

describe('what Claude is doing', () => {
  const p = (d: string, chars = 0) => ({ type: 'progress', doing: d, chars })
  it('is the last thing it started and has not finished', () => {
    expect(doing([])).toBe('Claude is working')
    expect(doing([{ type: 'start' }, p('thinking')])).toBe('Claude is thinking')
    expect(doing([p('write_prototype', 400)])).toBe('Claude is writing the prototype')
    expect(doing([p('write_prototype', 24_300)])).toBe('Claude is writing the prototype: 24 KB so far')
    expect(doing([p('write_prototype', 24_300), { type: 'tool', name: 'write_prototype' }])).toBe('Claude is working')
    expect(doing([p('thinking'), { type: 'text', text: 'Hello' }])).toBe('Claude is working')
    expect(doing([p('submit_specs', 2_000)])).toBe('Claude is writing the specs: 2 KB so far')
    expect(doing([p('read_file')])).toBe('Claude is using read_file')
  })
})
