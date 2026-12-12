import { UploadCloud } from 'lucide-react'
import { useId, useRef, useState } from 'react'
import { useTranslation } from 'react-i18next'
import Mascot from './Mascot'

export function DocumentDrop({ paused }: { paused: boolean }) {
  const { t } = useTranslation()
  const ref = useRef<HTMLInputElement>(null)
  const id = useId()
  const [dragging, setDragging] = useState(false)
  const [error, setError] = useState('')

  return <div className="document-drop" data-dragging={dragging}
    onDragOver={(event) => { event.preventDefault(); event.dataTransfer.dropEffect = 'copy'; setDragging(true) }}
    onDragLeave={(event) => { if (!(event.relatedTarget instanceof Node) || !event.currentTarget.contains(event.relatedTarget)) setDragging(false) }}
    onDrop={(event) => {
      event.preventDefault()
      setDragging(false)
      const files = event.dataTransfer.files
      if (!ref.current || !files.length) return
      const valid = files.length === 1 && /\.(pdf|txt)$/i.test(files[0].name)
      if (!valid) {
        ref.current.value = ''
        setError(t('Choose one PDF or TXT file.'))
        return
      }
      ref.current.files = files
      setError('')
    }}>
    <div className="between"><span className="row-label"><UploadCloud size={20}/><strong>{t('Drop a study document here')}</strong></span><Mascot state="reading" paused={paused}/></div>
    <label htmlFor={id}>{t('File')}</label>
    <input id={id} ref={ref} name="file" type="file" accept=".pdf,.txt" required onChange={() => setError('')} aria-invalid={!!error}
      aria-describedby={error ? `${id}-error` : undefined}/>
    {error && <small id={`${id}-error`} className="field-error" role="alert">{error}</small>}
  </div>
}
