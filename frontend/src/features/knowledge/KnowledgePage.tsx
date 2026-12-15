import { Background, Controls, Handle, MarkerType, Position, ReactFlow, type Edge, type Node, type NodeProps } from '@xyflow/react'
import '@xyflow/react/dist/style.css'
import { useQuery } from '@tanstack/react-query'
import { ArrowRight, GitBranch, List, MessageSquare, Network, Sparkles } from 'lucide-react'
import { useMemo, useState } from 'react'
import { Link, useSearchParams } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { notifyApiError, useWorkspace } from '../../app/store'
import { Button, Empty, ErrorState, PageHeading, Panel, Pill, Progress, Skeleton } from '../../components/ui'
import { learningPath, prerequisiteOrder } from '../../domain/conceptGraph'
import { masteryState } from '../../domain/learning'
import { backendMode, http, toConcept } from '../../services/http'
import type { Concept } from '../../domain/models'

const stateNames: Record<string, string> = { notAssessed: 'Not assessed', needsPractice: 'Needs practice', developing: 'Developing', proficient: 'Proficient', mastered: 'Mastered' }
const labelFor = (concept: Concept) => stateNames[concept.masteryState ?? ''] ?? masteryState(concept.mastery)
type ConceptNode = Node<{ concept: Concept; selected: boolean; select: (id: string) => void }, 'concept'>
function GraphNode({ id, data }: NodeProps<ConceptNode>) {
  const { t } = useTranslation()
  const state = labelFor(data.concept)
  return <div className="concept-node-wrap">
    <Handle type="target" position={Position.Top} isConnectable={false} />
    <button type="button" className={`concept-node nodrag ${data.selected ? 'selected' : ''}`} aria-pressed={data.selected} onClick={() => data.select(id)}><span className="node-label">{data.concept.name}</span>
    <Pill tone={state === 'Needs practice' ? 'weak' : state.toLowerCase()}>{t(state)}{data.concept.evidenceCount !== 0 && ` · ${data.concept.mastery}%`}</Pill></button><Handle type="source" position={Position.Bottom} isConnectable={false} />
  </div>
}
const nodeTypes = { concept: GraphNode }

export default function KnowledgePage() {
  const { t } = useTranslation()
  const { subjects, concepts, preferences, assessments } = useWorkspace()
  const [params, setParams] = useSearchParams()
  const subjectId = subjects.find((subject) => subject.id === params.get('subject'))?.id ?? subjects[0]?.id ?? ''
  const [list, setList] = useState(false)
  const [explanation, setExplanation] = useState<string>()
  const [explaining, setExplaining] = useState(false)
  const map = useQuery({ queryKey: ['knowledge-map', subjectId, assessments[0]?.id, concepts], enabled: backendMode && !!subjectId, queryFn: () => http.knowledgeMap(subjectId) })
  async function explain() {
    if (!subjectId || explaining) return
    setExplaining(true)
    try { setExplanation((await http.explainRecommendations(subjectId)).explanation) }
    catch (error) { notifyApiError(error) }
    finally { setExplaining(false) }
  }
  const subjectConcepts = useMemo(() => backendMode ? map.data?.nodes.map(toConcept) ?? [] : concepts.filter((concept) => concept.subjectId === subjectId), [concepts, subjectId, map.data])
  const selected = subjectConcepts.find((concept) => concept.id === params.get('concept')) ?? subjectConcepts[0]
  const select = useMemo(() => (id: string) => setParams({ subject: subjectId, concept: id }, { replace: true }), [setParams, subjectId])
  const graph = useMemo(() => {
    const positions = new Map<string, number>()
    const edges: Edge[] = []
    const nodes: ConceptNode[] = prerequisiteOrder(subjectConcepts).map((concept) => {
      const parents = concept.prerequisites.filter((id) => subjectConcepts.some((item) => item.id === id))
      const depth = Math.max(0, ...parents.map((id) => (positions.get(id) ?? 0) + 1))
      const column = [...positions.values()].filter((value) => value === depth).length
      positions.set(concept.id, depth)
      parents.forEach((source) => edges.push({ id: `${source}-${concept.id}`, source, target: concept.id, type: 'smoothstep',
        markerEnd: { type: MarkerType.ArrowClosed, color: 'var(--muted)' } }))
      return { id: concept.id, type: 'concept', position: { x: column * 225, y: depth * 115 }, data: { concept, selected: selected?.id === concept.id, select }, draggable: false, connectable: false }
    })
    return { nodes, edges }
  }, [subjectConcepts, selected?.id, select])
  const recommendations = backendMode ? (map.data?.recommendations ?? []).flatMap(({ conceptId }) => subjectConcepts.find((concept) => concept.id === conceptId) ?? []) : learningPath(subjectConcepts)
  return <>
    <PageHeading title={t('Knowledge Map')} description={t('See how concepts connect, where you’re strong and what to practice next.')} />
    <div className="feature-toolbar"><label className="inline-label">{t('Subject')} <select value={subjectId} onChange={(event) => { setParams({ subject: event.target.value }); setExplanation(undefined) }}>{subjects.map((subject) => <option key={subject.id} value={subject.id}>{subject.name}</option>)}</select></label>
      <div className="actions"><Button aria-pressed={!list} variant={!list ? 'primary' : 'secondary'} onClick={() => setList(false)}><Network size={16} /> {t('Graph')}</Button><Button aria-pressed={list} variant={list ? 'primary' : 'secondary'} onClick={() => setList(true)}><List size={17} /> {t('List view')}</Button></div>
    </div>
    <div className="split-layout graph-layout">
      <Panel title={list ? t('Concept list') : t('Concept graph')} subtitle={list ? t('Browse concepts and their prerequisites.') : t('Select a node to explore a concept.')}>
         {map.isError ? <ErrorState message={t('Could not load this knowledge map.')} retry={() => void map.refetch()} /> : backendMode && !!subjectId && map.isPending ? <Skeleton label={t('Loading knowledge map')} /> : !selected ? <Empty title={t('No concepts yet')} action={<Button asChild><Link to="/app/subjects">{t('Manage subjects')}</Link></Button>} /> : list ? <ul className="concept-list">{subjectConcepts.map((concept) => <li key={concept.id}><button type="button" aria-pressed={selected.id === concept.id} onClick={() => select(concept.id)}><strong>{concept.name}</strong><span>{concept.evidenceCount !== 0 && `${concept.mastery}% · `}{t(labelFor(concept))}</span></button>{concept.prerequisites.length > 0 && <small>{t('Requires {{concepts}}', { concepts: concept.prerequisites.map((id) => concepts.find((item) => item.id === id)?.name).filter(Boolean).join(', ') })}</small>}</li>)}</ul> :
          <div className="graph-canvas"><ReactFlow key={subjectId} nodes={graph.nodes} edges={graph.edges} nodeTypes={nodeTypes} fitView fitViewOptions={{ padding: 0.25 }} minZoom={0.25} maxZoom={2} colorMode={preferences.theme}
            nodesDraggable={false} nodesConnectable={false} nodesFocusable={false} elementsSelectable={false} proOptions={{ hideAttribution: true }}
          ><Background gap={20} color="var(--border)"/><Controls showInteractive={false}/></ReactFlow></div>}
         {selected && <div className="actions legend"><Pill tone="weak">{backendMode ? t('Needs practice < 50%') : t('Weak < 50%')}</Pill><Pill tone="developing">{backendMode ? t('Developing 50–69%') : t('Developing 50–74%')}</Pill><Pill tone="mastered">{backendMode ? t('Mastered ≥ 85%') : t('Mastered ≥ 75%')}</Pill></div>}
      </Panel>
      {selected && <div className="stack"><Panel title={selected.name} subtitle={selected.topic}>
         <div className="between"><Pill tone={labelFor(selected).toLowerCase()}>{t(labelFor(selected))}</Pill>{selected.evidenceCount !== 0 && <strong>{t('{{value}}% mastery', { value: selected.mastery })}</strong>}</div>
         {selected.evidenceCount !== 0 && <Progress value={selected.mastery} label={`${selected.name} · ${t('Subject mastery')}`} />}
        {backendMode && <p className="muted">{selected.evidenceCount ?? 0} {t('scored answers')}</p>}<p className="muted">{selected.summary}</p>
        <h3><GitBranch size={15} /> {t('Prerequisites')}</h3><div className="actions">{selected.prerequisites.length ? selected.prerequisites.map((id) => <Button key={id} size="small" onClick={() => select(id)}>{concepts.find((item) => item.id === id)?.name}</Button>) : <span className="muted">{t('No prerequisites.')}</span>}</div>
        <div className="stack compact"><Button variant="primary" asChild><Link to={`/app/tutor?subject=${subjectId}&concept=${selected.id}`}><MessageSquare size={16} /> {t('Ask AI Tutor')}</Link></Button>
          <Button asChild><Link to={`/app/exams?subject=${subjectId}&concept=${selected.id}&mode=practice`}>{t('Start focused practice')} <ArrowRight size={16} /></Link></Button></div>
      </Panel>
      <Panel title={t('Recommended learning path')}>{recommendations.length ? <ol className="path-list">{recommendations.map((concept) => <li key={concept.id}><button type="button" onClick={() => select(concept.id)}>{concept.name}</button><small>{concept.evidenceCount === 0 ? t('Diagnose') : `${concept.mastery}%`}</small></li>)}</ol> : <p className="muted">{backendMode ? t('No immediate practice recommendations.') : t('All mapped concepts are mastered.')}</p>}
        {backendMode && <div className="stack compact"><Button size="small" disabled={explaining} onClick={() => void explain()}><Sparkles size={15} /> {explaining ? t('Explaining…') : t('Explain my recommendations')}</Button>
          {explanation && <p className="muted">{explanation}</p>}</div>}
      </Panel></div>}
    </div>
  </>
}
