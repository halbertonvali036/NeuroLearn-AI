import assert from 'node:assert/strict'
import { test } from 'node:test'
import { createFixture, questions } from '../../src/data/fixtures'
import { learningPath, prerequisiteChoices } from '../../src/domain/conceptGraph'
import { completeAssessment, day, masteryState, nextQuestion, rateCard, scheduleStudy, score, updateMastery } from '../../src/domain/learning'
import { learningMetrics } from '../../src/domain/metrics'
import type { Answer, Task } from '../../src/domain/models'

const date = new Date(2026, 11, 11, 12)
const answer: Answer = { questionId: 'loops-standard', conceptId: 'loops', correct: false }

test('score derives from responses and defines an empty score', () => {
  assert.equal(score([]), 0)
  assert.equal(score([answer, { ...answer, correct: true }, { ...answer, correct: true }]), 67)
})

test('diagnostic and practice update only measured concepts using different weights', () => {
  const { concepts } = createFixture(date)
  const diagnostic = updateMastery(concepts, [answer], 'diagnostic')
  const practice = updateMastery(diagnostic, [{ ...answer, correct: true }], 'practice')
  assert.equal(diagnostic.find((item) => item.id === 'loops')?.mastery, 17)
  assert.equal(practice.find((item) => item.id === 'loops')?.mastery, 50)
  assert.equal(practice.find((item) => item.id === 'variables')?.mastery, 91)
  assert.equal(masteryState(49), 'Weak')
  assert.equal(masteryState(50), 'Developing')
  assert.equal(masteryState(75), 'Mastered')
})

test('adaptive ordering is deterministic, changes difficulty and avoids repeats', () => {
  const bank = questions.filter((question) => question.conceptId === 'loops')
  assert.equal(nextQuestion(bank, [], 'standard').id, 'loops-standard')
  assert.equal(nextQuestion(bank, [answer], 'standard').id, 'loops-intro')
  assert.equal(nextQuestion(bank, [{ ...answer, correct: true }], 'standard').id, 'loops-challenge')
  assert.equal(nextQuestion([bank[1]], [answer], 'standard'), undefined)
})

test('assessment completion is idempotent and feeds analytics and weak concepts', () => {
  const fixture = createFixture(date)
  const session = { id: 'attempt-test', subjectId: 'cs', mode: 'diagnostic' as const, answers: [answer], at: date.toISOString() }
  const after = completeAssessment(fixture, session)
  assert.equal(completeAssessment(after, session), after)
  assert.equal(after.assessments[0].mastery.loops, 17)
  assert.equal(after.assessments[0].score, 0)
  const metrics = learningMetrics(after, date)
  assert.equal(metrics.weak[0].id, 'loops')
  assert.equal(metrics.activity[0].id, session.id)
  assert.equal(metrics.weeklyMinutes, 422)
})

test('planner respects booked time, avoids duplicate concepts and inserts breaks', () => {
  const fixture = createFixture(date)
  const reserved: Task = { id: 'occupied', title: 'Existing practice', kind: 'study', priority: 'High', date: day(date), minutes: 20, done: false, conceptId: 'loops' }
  const slots = scheduleStudy(fixture.concepts, [reserved], date, 65, 1)
  assert.deepEqual(slots.map((slot) => slot.kind), ['study', 'break', 'study'])
  assert.equal(slots[0].conceptId, 'recursion')
  assert.equal(slots[2].conceptId, 'energy')
  assert.equal(slots.reduce((sum, slot) => sum + slot.minutes, reserved.minutes), 65)
  assert.deepEqual(scheduleStudy(fixture.concepts, [reserved, ...slots], date, 65, 7), [])
  assert.deepEqual(scheduleStudy(fixture.concepts, [], date, 10, 1), [])
})

test('spaced repetition schedules deterministic intervals and Again stays due', () => {
  const card = { id: 'card', front: 'Question', back: 'Answer', due: day(date), interval: 2 }
  assert.equal(rateCard(card, 'Again', date).due, day(date))
  assert.equal(rateCard(card, 'Hard', date).interval, 3)
  assert.equal(rateCard(card, 'Good', date).due, day(date, 4))
  assert.equal(rateCard(card, 'Easy', date).due, day(date, 6))
})

test('a learning path places unfinished prerequisites first and editing cannot introduce a cycle', () => {
  const concepts = createFixture(date).concepts.filter((concept) => concept.subjectId === 'cs')
  const order = learningPath(concepts).map((concept) => concept.id)
  assert.ok(order.indexOf('loops') < order.indexOf('recursion'))
  assert.ok(order.indexOf('functions') < order.indexOf('recursion'))
  assert.ok(!prerequisiteChoices(concepts, 'loops').some((concept) => concept.id === 'loops' || concept.id === 'recursion'))
})
