import type { StartAssessmentResult } from '../../services/contracts'
import { authorized, http, type RosterMember } from '../../services/http'

type Membership = { id: string; name: string; teacher: string; active: boolean; requestedByStudent: boolean; acceptedAt: string | null; expiresAt: string | null }
type Assignment = {
  id: string; title: string; dueAt: string; isAssessment: boolean
  started: boolean; completed: boolean; score: number | null
}
type QuestionBank = { id: string; name: string; subjectId: string; subject: string; topic: string; questions: number }
type Student = Omit<RosterMember, 'email'> & { id: string; requestedByStudent: boolean; expiresAt: string | null }

export const classroomApi = {
  request: (room: string) => authorized<void>(`/classrooms/${room}/requests`, 'POST'),
  decide: (room: string, request: string, accept: boolean) =>
    authorized<void>(`/teacher/classrooms/${room}/requests/${request}`, 'PUT', { accept }),
  memberships: () => authorized<Membership[]>('/classrooms/memberships'),
  membership: (room: string, accept: boolean) => authorized<void>(`/classrooms/${room}/membership`, accept ? 'PUT' : 'DELETE'),
  assignments: (room: string) => authorized<Assignment[]>(`/classrooms/${room}/assignments`),
  complete: (room: string, id: string) => authorized<void>(`/classrooms/${room}/assignments/${id}/completion`, 'PUT'),
  start: (room: string, id: string) => authorized<StartAssessmentResult>(`/classrooms/${room}/assignments/${id}/session`, 'POST'),
  roster: (room: string) => authorized<Student[]>(`/teacher/classrooms/${room}/roster`),
  banks: () => authorized<QuestionBank[]>('/teacher/classrooms/question-banks'),
  async assign(room: string, title: string, dueAt: string, bank?: QuestionBank) {
    const assessment = bank && await authorized<{ id: string }>('/assessments', 'POST', {
      title, subjectId: bank.subjectId, conceptId: bank.id, difficulty: 'standard', mode: 'diagnostic',
      questionLimit: Math.min(bank.questions, 20),
    })
    return http.createAssignment(room, { title, dueAt, assessmentId: assessment?.id ?? null })
  },
}
