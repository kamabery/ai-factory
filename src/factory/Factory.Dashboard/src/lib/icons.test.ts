/// <reference types="node" />
// The installable app's icon (spec 25) is a factory: a sawtooth roof with a tall chimney at the right and a row of
// windows, white on the brand blue. scripts/make-icons.mjs writes the PNGs with filter 0 on every row.
// Read from public/ under the package root, where Vitest runs.
import { readFileSync } from 'node:fs'
import { resolve } from 'node:path'
import { inflateSync } from 'node:zlib'
import { describe, expect, it } from 'vitest'

function pixels(file: string) {
  const png = readFileSync(resolve(process.cwd(), 'public', file))
  const size = png.readUInt32BE(16)
  const idat: Buffer[] = []
  for (let o = 8; o < png.length; ) {
    const len = png.readUInt32BE(o)
    if (png.toString('ascii', o + 4, o + 8) === 'IDAT') idat.push(png.subarray(o + 8, o + 8 + len))
    o += 12 + len
  }
  const raw = inflateSync(Buffer.concat(idat))
  // At (x, y) in the drawing's 64-unit grid: 'white', 'blue' or something in between.
  return (x: number, y: number) => {
    const px = Math.floor((x / 64) * size), py = Math.floor((y / 64) * size)
    const o = py * (size * 4 + 1) + 1 + px * 4
    const [r, g, b] = [raw[o], raw[o + 1], raw[o + 2]]
    if (r > 240 && g > 240 && b > 240) return 'white'
    if (r === 0x1f && g === 0x5f && b === 0xc4) return 'blue'
    return `rgb(${r},${g},${b})`
  }
}

describe.each(['icon-192.png', 'icon-512.png'])('%s', (file) => {
  const at = pixels(file)

  it('has a tall chimney at the right, white to near the top', () => {
    expect(at(49.5, 14)).toBe('white')
  })

  it('has blue windows in the white building', () => {
    expect(at(19.5, 41.5)).toBe('blue')
    expect(at(14, 48)).toBe('white')
  })

  it('has the sawtooth: white under a tooth, blue above its slope', () => {
    expect(at(21, 24)).toBe('white')
    expect(at(13, 24)).toBe('blue')
  })
})
