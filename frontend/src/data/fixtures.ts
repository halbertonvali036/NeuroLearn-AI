import { day, score } from '../domain/learning'
import type { Concept, Question, Subject, Workspace } from '../domain/models'

export const subjects: Subject[] = [
  { id: 'cs', name: 'Computer Science', description: 'Programming foundations and algorithmic thinking', color: 'violet' },
  { id: 'math', name: 'Mathematics', description: 'Algebra, functions and quantitative reasoning', color: 'blue' },
  { id: 'english', name: 'English', description: 'Close reading and persuasive writing', color: 'rose' },
  { id: 'physics', name: 'Physics', description: 'Forces, motion and energy', color: 'amber' },
]

export const concepts: Concept[] = [
  { id: 'variables', subjectId: 'cs', topic: 'Programming basics', name: 'Variables', summary: 'A variable gives a value a name so that a program can read or update it later.', prerequisites: [], mastery: 91 },
  { id: 'conditionals', subjectId: 'cs', topic: 'Programming basics', name: 'Conditionals', summary: 'A conditional chooses which instructions to run based on whether an expression is true.', prerequisites: ['variables'], mastery: 81 },
  { id: 'loops', subjectId: 'cs', topic: 'Programming basics', name: 'Loops', summary: 'A loop repeats instructions for items in a collection or while a condition holds. Trace the counter one step at a time.', prerequisites: ['conditionals'], mastery: 42 },
  { id: 'functions', subjectId: 'cs', topic: 'Problem solving', name: 'Functions', summary: 'A function groups a reusable operation. Arguments go in, and a return value can come out.', prerequisites: ['variables'], mastery: 67 },
  { id: 'arrays', subjectId: 'cs', topic: 'Problem solving', name: 'Arrays', summary: 'An array is an ordered collection. In many languages its first element is at index zero.', prerequisites: ['variables'], mastery: 74 },
  { id: 'recursion', subjectId: 'cs', topic: 'Problem solving', name: 'Recursion', summary: 'A recursive function solves a problem using a smaller version of itself and stops at a base case.', prerequisites: ['loops', 'functions'], mastery: 36 },
  { id: 'equations', subjectId: 'math', topic: 'Algebra', name: 'Linear equations', summary: 'Keep an equation balanced by applying the same operation to both sides.', prerequisites: [], mastery: 87 },
  { id: 'quadratics', subjectId: 'math', topic: 'Algebra', name: 'Quadratic functions', summary: 'A quadratic is a degree-two function whose graph is a parabola.', prerequisites: ['equations'], mastery: 58 },
  { id: 'thesis', subjectId: 'english', topic: 'Academic writing', name: 'Thesis statements', summary: 'A thesis states the central, arguable claim of an essay.', prerequisites: [], mastery: 83 },
  { id: 'evidence', subjectId: 'english', topic: 'Academic writing', name: 'Textual evidence', summary: 'Use specific excerpts and explain how they support an interpretation.', prerequisites: ['thesis'], mastery: 69 },
  { id: 'motion', subjectId: 'physics', topic: 'Mechanics', name: 'Newton’s laws', summary: 'Net force equals mass times acceleration. A balanced net force means no acceleration.', prerequisites: [], mastery: 77 },
  { id: 'energy', subjectId: 'physics', topic: 'Mechanics', name: 'Conservation of energy', summary: 'In an isolated system total energy stays constant, though it can change forms.', prerequisites: ['motion'], mastery: 48 },
]

function question(conceptId: string, difficulty: Question['difficulty'], prompt: string, options: string[], correct: number, explanation: string): Question {
  return { id: `${conceptId}-${difficulty}`, subjectId: concepts.find((concept) => concept.id === conceptId)!.subjectId, conceptId, difficulty, prompt, options, correct, explanation }
}

export const questions = [
  question('variables', 'standard', 'If x starts at 4 and you assign x = x + 2, what is x now?', ['4', '6', '2', '8'], 1, 'The right side reads the old value 4, adds 2, and writes 6 back to x.'),
  question('variables', 'intro', 'What is a variable used for?', ['Naming a value', 'Repeating a block', 'Stopping every program'], 0, 'A variable is a name used to access a value.'),
  question('conditionals', 'intro', 'What happens when an if condition is false and there is an else block?', ['Both blocks run', 'The if block runs', 'The else block runs'], 2, 'The else block is chosen when the if condition is false.'),
  question('conditionals', 'challenge', 'Which expression is true only when x is between 2 and 8, excluding the endpoints?', ['x > 2 OR x < 8', 'x > 2 AND x < 8', 'x >= 2 AND x <= 8'], 1, 'Both strict bounds must be true at the same time.'),
  question('loops', 'intro', 'How many times does a loop run over the list [2, 4, 6]?', ['2 times', '4 times', '3 times'], 2, 'Each of the three list items gets one iteration.'),
  question('loops', 'standard', 'A counter starts at 0. While it is less than 3, the loop adds 1. What is the final value?', ['2', '3', '4', '0'], 1, 'The counter takes values 1, 2, then 3. At 3 the condition becomes false.'),
  question('loops', 'challenge', 'An outer loop runs 3 times. Its inner loop runs 4 times each time. How many inner iterations occur?', ['7', '9', '16', '12'], 3, 'There are 4 inner iterations for each of 3 outer iterations.'),
  question('functions', 'standard', 'What does a return statement do?', ['Names a variable', 'Sends a value back to the caller', 'Restarts a loop'], 1, 'Return exits the function and can provide a value to its caller.'),
  question('functions', 'intro', 'Why write a function?', ['To give a reusable operation a name', 'To make every value global', 'To avoid input'], 0, 'A function packages an operation so it can be called again.'),
  question('arrays', 'intro', 'What is the first index in a zero-indexed array?', ['1', '0', '-1'], 1, 'With zero-based indexing the first element is at position 0.'),
  question('arrays', 'standard', 'In a zero-indexed array [7, 8, 9], what is the value at index 2?', ['8', '7', '9'], 2, 'Index 2 refers to the third element, which is 9.'),
  question('recursion', 'intro', 'What stops a recursive function from calling itself forever?', ['A base case', 'A longer function name', 'An array'], 0, 'A base case returns without making another recursive call.'),
  question('recursion', 'standard', 'If f(0) = 1 and f(n) = n × f(n - 1), what is f(3)?', ['3', '9', '6', '0'], 2, 'Expand f(3) as 3 × 2 × 1 × f(0), which equals 6.'),
  question('recursion', 'challenge', 'A recursive function adds n to the result for n − 1, and returns 0 for n = 0. What does it return for n = 4?', ['4', '10', '16'], 1, 'Unrolling the calls gives 4 + 3 + 2 + 1 + 0 = 10.'),
  question('equations', 'intro', 'Solve x + 5 = 9.', ['4', '9', '14'], 0, 'Subtract 5 from both sides.'),
  question('quadratics', 'standard', 'Which shape is the graph of y = x²?', ['Line', 'Circle', 'Parabola'], 2, 'The highest power is two, which produces a parabola.'),
  question('thesis', 'intro', 'Which belongs in a thesis statement?', ['A page number', 'An arguable central claim', 'A list of sources'], 1, 'The thesis gives the essay a claim that its evidence can support.'),
  question('evidence', 'standard', 'What should follow a quotation in an analytical paragraph?', ['A description of how it supports the claim', 'An unrelated quote', 'A new title'], 0, 'Analysis connects concrete evidence to the argument.'),
  question('motion', 'standard', 'What is the acceleration of an object when its net force is zero?', ['It doubles', 'It is zero', 'It equals its velocity'], 1, 'Newton’s second law gives acceleration as net force divided by mass.'),
  question('energy', 'intro', 'As a ball falls without air resistance, gravitational potential energy becomes what?', ['Electric charge', 'Mass', 'Kinetic energy'], 2, 'The ball speeds up as gravitational potential energy converts to kinetic energy.'),
]

export function createFixture(date = new Date()): Workspace {
  const stamp = (offset: number) => new Date(`${day(date, offset)}T${offset === 0 ? '00' : '12'}:00:00`).toISOString()
  const seedAnswers = [{ questionId: 'variables-standard', conceptId: 'variables', correct: true }, { questionId: 'loops-standard', conceptId: 'loops', correct: false }, { questionId: 'recursion-standard', conceptId: 'recursion', correct: false }]
  const currentMastery = Object.fromEntries(concepts.map((concept) => [concept.id, concept.mastery]))
  return {
    profile: null,
    preferences: {
      theme: 'light', language: 'en', font: 100, contrast: false, motion: false, spacing: false, notifications: true,
      studyReminders: true, examReminders: true, planNotifications: true, announcements: true,
      preferredStudyMinutes: 25, sidebarCompact: false,
    },
    subjects: subjects.map((subject) => ({ ...subject })),
    concepts: concepts.map((concept) => ({ ...concept, prerequisites: [...concept.prerequisites] })),
    assessments: [
      { id: 'seed-diagnostic', subjectId: 'cs', mode: 'diagnostic', at: stamp(-2), answers: seedAnswers, score: score(seedAnswers), mastery: currentMastery },
      { id: 'seed-practice', subjectId: 'math', mode: 'practice', at: stamp(-5), answers: [{ questionId: 'equations-intro', conceptId: 'equations', correct: true }], score: 100, mastery: { ...currentMastery, equations: 78, variables: 76, arrays: 61 } },
    ],
    tasks: [
      { id: 'task-1', title: 'Review programming notes', date: day(date), minutes: 20, priority: 'Medium', done: true, kind: 'study', conceptId: 'variables' },
      { id: 'task-2', title: 'Practice Loops', date: day(date), minutes: 25, priority: 'High', done: false, kind: 'study', conceptId: 'loops' },
      { id: 'task-3', title: 'Review quadratic functions', date: day(date), minutes: 20, priority: 'Medium', done: false, kind: 'study', conceptId: 'quadratics' },
      { id: 'deadline-1', title: 'Programming foundations quiz', date: day(date, 3), minutes: 0, priority: 'High', done: false, kind: 'deadline' },
      { id: 'deadline-2', title: 'Mechanics check-in', date: day(date, 6), minutes: 0, priority: 'Medium', done: false, kind: 'deadline' },
    ],
    study: [32, 56, 42, 76, 60, 91, 65, 42, 50, 30].map((minutes, index) => ({
      id: `seed-study-${index}`, title: ['Programming notes', 'Algebra review', 'Reading and annotation', 'Mechanics practice'][index % 4], minutes, at: stamp(index < 7 ? index - 6 : index - 16), kind: index === 6 ? 'focus' : 'study',
      subjectId: subjects[index % subjects.length].id,
    })),
    documents: [
      { id: 'doc-cs', subjectId: 'cs', name: 'Programming foundations.txt', kind: 'TXT', status: 'ready', summary: 'A short guide to reading and tracing simple programs: variables, conditionals, loops and functions.', conceptIds: ['variables', 'conditionals', 'loops', 'functions'], text: 'Programming foundations\n\n1. Variables give values names.\n2. Conditionals select a branch based on a boolean expression.\n3. Trace a loop by writing down the counter after each iteration.\n4. A function can take inputs and return an output.' },
      { id: 'doc-math', subjectId: 'math', name: 'Algebra field notes.txt', kind: 'TXT', status: 'ready', summary: 'Balance linear equations and recognize quadratic graphs.', conceptIds: ['equations', 'quadratics'], text: 'Algebra field notes\n\nApply the same operation to both sides of an equation.\nA degree-two function graphs as a parabola.' },
    ],
    decks: [{ id: 'deck-cs', name: 'Programming recall', cards: [
      { id: 'card-1', front: 'What is the purpose of a base case?', back: 'It stops recursion by returning without another recursive call.', due: day(date), interval: 0 },
      { id: 'card-2', front: 'How do you trace a loop?', back: 'Record the counter and changed values after each iteration.', due: day(date), interval: 0 },
    ] }],
    conversations: [],
  }
}

export const classroom = {
  title: 'Programming foundations · Group A',
  students: [{ name: 'Avery Chen', mastery: 72, concept: 'Loops' }, { name: 'Sam Rivera', mastery: 58, concept: 'Recursion' }, { name: 'Riley Noor', mastery: 81, concept: 'Recursion' }, { name: 'Casey Brooks', mastery: 66, concept: 'Arrays' }],
}
