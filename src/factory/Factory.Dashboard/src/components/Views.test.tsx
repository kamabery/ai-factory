import { fireEvent, waitFor } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { fakeServer, find, job, renderApp, writes } from '@/test/server'

afterEach(() => vi.unstubAllGlobals())

const evals = [
  { job: 'J-1', title: 'Book search', rating: 'good', stage: 'done', round: 1, gate: 'green', decision: 'APPROVE', merged: '8729d06aa', costUsd: 0.42, durationMs: 95000, gateMs: 2000,
    evaluatedAt: '2026-11-15T10:00:00Z', models: { 'claude-opus-5-5': { costUsd: 0.38, outputTokens: 4200 }, 'claude-sonnet-5-5': { costUsd: 0.04 } },
    agents: [{ agent: 'builder', round: 1, ms: 1000 }, { agent: 'approver', round: 1 }] },
  { job: 'J-2', title: 'Sort', rating: 'mixed', stage: 'ready', round: 3, flag: 'max-rounds', human: { rating: 'poor' } },
]

describe('the toast', () => {
  it('a refusal is large and stays until dismissed; an ordinary message fades', async () => {
    fakeServer({ 'POST /api/jobs/J-5/move': { ok: false, message: 'move refused: not a human move' } }, { jobs: [job('J-5', 'backlog')], ideas: [] })
    const { $ } = renderApp()
    fireEvent.click(await find('[data-card="J-5"]'))
    fireEvent.click(await find('#approve-btn'))
    await waitFor(() => expect($('#toast')).toHaveTextContent('move refused: not a human move'))
    expect($('#toast')).toHaveAttribute('data-sticky', '1')
    expect($('#toast')).toHaveClass('text-base')
    await new Promise((r) => setTimeout(r, 4300))
    expect($('#toast')).toHaveTextContent('move refused')
    fireEvent.click($('#toast-close')!)
    expect($('#toast')).not.toHaveTextContent('move refused')
  }, 10_000)
})

describe('the Evaluations tab', () => {
  it('lists every evaluation and every done job not yet evaluated, newest first, and opens one', async () => {
    fakeServer({
      'GET /api/evals': evals,
      'GET /state/evals/J-1.md': '# Eval: J-1',
      'GET /state/evals/J-1.feedback.md': '',
    }, { jobs: [job('J-3', 'done'), job('J-4', 'backlog'), job('J-5', 'discarded')], ideas: [] })
    const { $, $$ } = renderApp()
    fireEvent.click(await find('[data-view="evals"]'))
    expect($('#board')).toBeNull()
    await waitFor(() => expect($$('[data-eval]').map((e) => e.dataset.eval)).toEqual(['J-3', 'J-2', 'J-1']))
    expect($('[data-eval="J-3"][data-pending] [data-rating]')).toHaveTextContent('not evaluated')
    expect($('[data-eval="J-2"] [data-human-rating]')).toHaveTextContent('you: poor')
    expect($('[data-eval="J-2"]')).toHaveTextContent('max-rounds')
    expect($('[data-eval-body]')).toHaveTextContent('Pick an evaluation.')
    fireEvent.click($('[data-eval="J-1"]')!)
    await waitFor(() => expect($('[data-eval-body] h1')).toHaveTextContent('Eval: J-1'))
    expect($('[data-eval-body] > :first-child')).toHaveAttribute('data-eval-facts', '')
    expect($('[data-fact="gate"]')).toHaveTextContent('green')
    expect($('[data-fact="time"]')).toHaveTextContent('1m 35s')
    expect($('[data-model="claude-opus-5-5"]')).toHaveTextContent('$0.38 · 4,200 out')
    expect($('[data-agent="approver"]')).toHaveTextContent('0s')
    fireEvent.click($('[data-eval="J-3"]')!)
    expect($('[data-eval-body]')).toHaveTextContent('factory eval J-3 -File')
    expect($('[data-feedback]')).toBeNull()
    fireEvent.click($('[data-view="board"]')!)
    await find('#board')
  })

  it('says which the factory wrote and what they cost, and what became of one it still owes', async () => {
    fakeServer({ 'GET /api/evals': [{ ...evals[0], by: 'factory', evalCostUsd: 0.6 }, { ...evals[1], by: 'session' }], 'GET /state/evals/J-1.md': '# Eval: J-1' },
      { jobs: [job('J-3', 'done', { eval: { status: 'failed', detail: 'no eval.md' } })], ideas: [] })
    const { $ } = renderApp()
    fireEvent.click(await find('[data-view="evals"]'))
    fireEvent.click(await find('[data-eval="J-1"]'))
    expect($('[data-eval="J-1"] [data-by]')).toHaveTextContent('by the factory')
    expect($('[data-eval="J-2"] [data-by]')).toBeNull()
    await waitFor(() => expect($('[data-fact="eval-cost"]')).toHaveTextContent('$0.60'))
    fireEvent.click($('[data-eval="J-3"]')!)
    expect($('[data-eval-body]')).toHaveTextContent('Last attempt: no eval.md. To evaluate J-3 by hand')
  })

  it('with none says how a job is evaluated, and facts without logs say so', async () => {
    fakeServer({ 'GET /api/evals': [] })
    const { $ } = renderApp()
    fireEvent.click(await find('[data-view="evals"]'))
    await waitFor(() => expect($('#evals')).toHaveTextContent('No evaluations yet'))
  })

  it('the human rates and notes an evaluation; the draft survives polls; Save writes it', async () => {
    const calls = fakeServer({
      'GET /api/evals': [{ ...evals[1], agents: [], models: { m: {} } }],
      'GET /state/evals/J-2.md': '# Eval: J-2',
      'GET /state/evals/J-2.feedback.md': 'Rating: mixed\n\nearlier note\n',
      'PUT /api/evals/J-2/feedback': { ok: true, message: 'feedback saved' },
    })
    const { $ } = renderApp()
    fireEvent.click(await find('[data-view="evals"]'))
    fireEvent.click(await find('[data-eval="J-2"]'))
    await waitFor(() => expect($('[data-feedback] textarea')).toHaveValue('earlier note'))
    expect($('[data-human="mixed"]')).toHaveClass('on')
    expect($('[data-fact="rounds"]')).toHaveTextContent('flag max-rounds')
    expect($('[data-eval-facts]')).toHaveTextContent('no agent events')
    fireEvent.click($('[data-human="poor"]')!)
    fireEvent.change($('[data-feedback] textarea')!, { target: { value: 'split it' } })
    fireEvent.click($('[data-save-feedback]')!)
    await waitFor(() => expect($('#toast')).toHaveTextContent('feedback saved'))
    expect(writes(calls)).toEqual([{ method: 'PUT', url: '/api/evals/J-2/feedback', body: 'Rating: poor\n\nsplit it\n' }])
  })

  it('Save without a rating asks for one', async () => {
    fakeServer({ 'GET /api/evals': [evals[0]], 'GET /state/evals/J-1.feedback.md': '' })
    const { $ } = renderApp()
    fireEvent.click(await find('[data-view="evals"]'))
    fireEvent.click(await find('[data-eval="J-1"]'))
    fireEvent.click(await find('[data-save-feedback]'))
    expect($('#toast')).toHaveTextContent('Pick a rating first')
  })
})
