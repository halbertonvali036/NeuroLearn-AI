/** Splits a raw SSE byte buffer into complete `data: {...}` frames, returning the leftover partial tail to prepend next read. */
export function parseSseFrames(buffer: string): { frames: unknown[]; rest: string } {
  const parts = buffer.split('\n\n')
  const rest = parts.pop() ?? ''
  const frames: unknown[] = []
  for (const part of parts) {
    const line = part.split('\n').find((candidate) => candidate.startsWith('data:'))
    if (!line) continue
    const payload = line.slice(5).trim()
    if (!payload) continue
    try { frames.push(JSON.parse(payload)) } catch { /* ignore a malformed frame rather than aborting the stream */ }
  }
  return { frames, rest }
}
