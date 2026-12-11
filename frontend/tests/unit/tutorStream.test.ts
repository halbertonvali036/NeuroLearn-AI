import assert from 'node:assert/strict'
import { test } from 'node:test'
import { parseSseFrames } from '../../src/services/sseFrames'

test('parseSseFrames extracts complete data frames and keeps a partial tail for the next read', () => {
  const chunk1 = 'data: {"deltaText":"Hel","isFinal":false}\n\ndata: {"deltaText":"lo","isFinal":false}\n\nda'
  const first = parseSseFrames(chunk1)
  assert.deepEqual(first.frames, [{ deltaText: 'Hel', isFinal: false }, { deltaText: 'lo', isFinal: false }])
  assert.equal(first.rest, 'da')

  const second = parseSseFrames(first.rest + 'ta: {"deltaText":"!","isFinal":true}\n\n')
  assert.deepEqual(second.frames, [{ deltaText: '!', isFinal: true }])
  assert.equal(second.rest, '')
})

test('parseSseFrames surfaces an error frame and ignores a malformed one rather than throwing', () => {
  const { frames } = parseSseFrames('data: not json at all\n\ndata: {"error":true,"title":"AI tutor is temporarily unavailable"}\n\n')
  assert.deepEqual(frames, [{ error: true, title: 'AI tutor is temporarily unavailable' }])
})

test('parseSseFrames returns no frames for an empty or partial-only buffer', () => {
  assert.deepEqual(parseSseFrames(''), { frames: [], rest: '' })
  assert.deepEqual(parseSseFrames('data: {"deltaT'), { frames: [], rest: 'data: {"deltaT' })
})
