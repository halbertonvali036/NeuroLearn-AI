export type AdminRole = 'Student' | 'Teacher' | 'Administrator' | 'SuperAdmin'
export type AnnouncementAudience = 'all' | 'students' | 'teachers' | 'administrators'
export type AnnouncementStatus = 'draft' | 'published' | 'archived'
export type FeedbackCategory = 'general' | 'bug' | 'content' | 'ai' | 'account'
export type FeedbackStatus = 'open' | 'reviewed' | 'resolved' | 'dismissed'

export type AdminContext = {
  platformName: string
  supportEmail: string
  roles: string[]
  generatedAt: string
}

export type AdminOverview = {
  totalUsers: number; activeUsers30d: number; newUsers7d: number; students: number; teachers: number
  administrators: number; superAdmins: number; suspendedUsers: number; activeSessions: number
  totalSubjects: number; totalConcepts: number; totalDocuments: number; processingDocuments: number
  failedDocuments: number; assessmentsTaken: number; averageMastery: number | null; openFeedback: number
  publishedAnnouncements: number; aiRequests24h: number; aiFailures24h: number; aiRequests7d: number
  aiTokens7d: number; generatedAt: string
}

export type AdminUser = {
  id: string; email: string; displayName: string; roles: string[]; suspended: boolean
  createdAt: string; lastLoginAt: string | null; documents: number; aiRequests30d: number
  hasAvatar?: boolean; avatarVersion?: string | null; plan?: PlanTierKey
}

export type PlanTierKey = 'free' | 'pro'
export type TeacherApplicationStatus = 'Pending' | 'Approved' | 'Rejected' | 'Withdrawn'
export type AdminTeacherApplication = {
  id: string; userId: string; email: string; accountName: string; fullName: string; institution: string
  subjectArea: string; motivation: string; status: TeacherApplicationStatus; reviewNote: string | null
  createdAt: string; updatedAt: string; reviewedAt: string | null; reviewedByEmail: string | null
}

export type AdminUserFacets = {
  total: number; students: number; teachers: number; administrators: number; superAdmins: number; suspended: number
}

export type AdminUserPage = {
  items: AdminUser[]; offset: number; limit: number; total: number; facets: AdminUserFacets
}

export type AdminUserDetail = {
  user: AdminUser
  subjects: number; concepts: number; conversations: number; decks: number; feedbackSubmitted: number
  recentActivity: { action: string; at: string }[]
}

export type AdminRoleInfo = { name: AdminRole; description: string; userCount: number; permissions: string[] }
export type AdminPermissionInfo = { key: string; label: string; description: string; roles: string[] }
export type AdminRoles = { roles: AdminRoleInfo[]; permissions: AdminPermissionInfo[] }

export type AdminTeacher = {
  id: string; email: string; displayName: string; suspended: boolean; createdAt: string
  classrooms: number; students: number; assignments: number
  hasAvatar?: boolean; avatarVersion?: string | null; plan?: PlanTierKey
}

export type AdminAiProvider = { name: string; configured: boolean; streaming: boolean; embeddings: boolean }
export type AdminAiModelUsage = { provider: string; model: string; requests: number; failed: number; inputTokens: number; outputTokens: number }
export type AdminAiDayUsage = { date: string; requests: number; failed: number; tokens: number }
export type AdminAiUsage = {
  days: number; providers: AdminAiProvider[]; totalRequests: number; succeeded: number; failed: number
  inputTokens: number; outputTokens: number; byModel: AdminAiModelUsage[]; byDay: AdminAiDayUsage[]
  byStatus: AdminAiModelUsage[]; activeConfigDailyLimit: number
}

export type AdminDocumentFailure = { id: string; name: string; errorCode: string | null; updatedAt: string; ownerEmail: string }
export type AdminDocuments = {
  total: number; processing: number; completed: number; failed: number; pending: number; uploaded: number
  intelligencePending: number; intelligenceFailed: number; sections: number; chunks: number; embeddedChunks: number
  subjects: number; concepts: number; decks: number; cards: number; assessmentsTaken: number
  recentFailures: AdminDocumentFailure[]
}

export type AdminHealthCheck = { name: string; status: 'ok' | 'warning' | 'error' | string; detail: string }
export type AdminHealth = {
  status: 'healthy' | 'degraded' | 'unhealthy' | string; environment: string; version: string; uptimeSeconds: number
  databaseLatencyMs: number; pendingMigrations: number; appliedMigrations: number; managedMemoryMb: number
  documentBacklog: number; intelligenceBacklog: number; embeddingBacklog: number; generatedAt: string
  checks: AdminHealthCheck[]
}

export type AdminAuditEntry = {
  id: string; at: string; actorId: string | null; actorEmail: string; action: string; targetType: string
  targetId: string | null; details: string | null; ipAddress: string | null; userAgent: string | null
}

export type AdminAnnouncement = {
  id: string; title: string; body: string; audience: AnnouncementAudience; status: AnnouncementStatus
  createdAt: string; updatedAt: string; publishedAt: string | null; createdByEmail: string
}

export type AdminFeedback = {
  id: string; ownerId: string; ownerEmail: string; category: FeedbackCategory; status: FeedbackStatus
  subject: string; message: string; rating: number | null; adminNote: string | null; createdAt: string
  updatedAt: string; handledAt: string | null; handledByEmail: string | null
}

export type AdminSetting = {
  key: string; value: string; label: string; description: string; type: 'text' | 'email' | 'boolean' | string
  editable: boolean; updatedAt: string | null; updatedByEmail: string | null
}

export type PageResult<T> = { items: T[]; total: number; offset: number; limit: number }
