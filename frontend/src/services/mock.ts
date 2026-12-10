import { createFixture, questions } from '../data/fixtures'
import type { TutorRequest } from '../domain/models'
import type { AssessmentGateway, DemoAuthGateway, DocumentGateway, TutorGateway, WorkspaceRepository } from './contracts'

export const storageKey = 'neurolearn.workspace'
const version = 1
export const workspaceRepository: WorkspaceRepository = {
  read() {
    try {
      const raw = localStorage.getItem(storageKey)
      if (raw) {
        const snapshot = JSON.parse(raw)
        if (snapshot.version === version && snapshot.workspace?.preferences && Array.isArray(snapshot.workspace.concepts)) return snapshot.workspace
      }
    } catch {
      // Storage can be unavailable or contain a damaged snapshot; start from fixtures.
    }
    return createFixture()
  },
  write(workspace) {
    localStorage.setItem(storageKey, JSON.stringify({ version, workspace }))
  },
}

const delay = (ms: number) => new Promise<void>((resolve) => setTimeout(resolve, ms))
export const demoAuth: DemoAuthGateway = {
  enter: (profile) => profile,
  async recover() {
    await delay(350)
    return { delivered: false }
  },
}

export const assessmentGateway: AssessmentGateway = {
  async load(subjectId, conceptId) {
    await delay(240)
    return questions.filter((question) => question.subjectId === subjectId && (!conceptId || question.conceptId === conceptId))
  },
}

const tutorExamples: Record<string, { hint: string; steps: string; practice: string }> = {
  loops: { hint: 'Write down the value of the counter before the first iteration. When does the test become false?', steps: '1. Record the starting counter.\n2. Check the condition before running the body.\n3. Update the counter and repeat the check.', practice: 'A counter starts at 1. It increases by 2 while it is less than 6. List the values it takes and find the final value.' },
  recursion: { hint: 'Find the input for which the function returns immediately. Does each call get closer to that input?', steps: '1. Name the base case.\n2. Write out the smaller calls.\n3. Substitute the returned values from the base case back up.', practice: 'Suppose sum(0) = 0 and sum(n) = n + sum(n − 1). Trace sum(3) without running code.' },
}

export const mockTutor: TutorGateway = {
  async reply(request: TutorRequest) {
    await delay(450)
    if (!request.message.trim()) throw new Error('Enter a question and try again.')
    const concept = request.concept?.name ?? request.subject?.name ?? 'the study material'
    const summary = request.concept?.summary ?? request.document?.summary ?? 'Start by identifying the main idea, then connect it to a specific example from your notes.'
    const example = request.concept && tutorExamples[request.concept.id]
    const followupModes: Record<string, TutorRequest['mode']> = {
      'What mistake should I watch for?': 'Hint first',
      'Give me a practice question': 'Practice question',
      [`Show an example of ${concept}`]: 'Step by step',
    }
    const text = {
      'Hint first': example ? example.hint : `Think about ${concept.toLowerCase()}. What information are you given, and what would a very small example look like?`,
      'Simple explanation': summary,
      'Step by step': example ? example.steps : `1. State the key idea: ${summary}\n2. Choose a small example.\n3. Explain why the example matches the idea.`,
      'Practice question': example ? example.practice : `Explain ${concept.toLowerCase()} in your own words, then give one example and one counterexample.`,
    }[Object.hasOwn(followupModes, request.message) ? followupModes[request.message] : request.mode]
    const citation = request.document ? { label: request.document.name, detail: 'Demo document summary' } :
      request.concept ? { label: request.concept.name, detail: 'Demo concept notes' } : undefined
    return { text, citation, followups: [`Show an example of ${concept}`, 'What mistake should I watch for?', 'Give me a practice question'] }
  },
}

export const mockDocuments: DocumentGateway = {
  async process(record, concepts) {
    await delay(550)
    const subjectConcepts = concepts.filter((concept) => concept.subjectId === record.subjectId).slice(0, 4)
    return {
      summary: subjectConcepts.length
        ? `Demo study notes for ${subjectConcepts[0].topic}: ${subjectConcepts.map((concept) => concept.summary).join(' ')}`
        : 'This simulated result has no linked concepts yet. Add concepts to the subject to get subject-specific demo notes.',
      conceptIds: subjectConcepts.map((concept) => concept.id),
    }
  },
}
