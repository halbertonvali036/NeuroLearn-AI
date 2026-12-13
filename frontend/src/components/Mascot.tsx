import { useEffect, useId, useRef } from 'react'
import './mascot.css'

export type MascotState = 'idle' | 'reading' | 'attention' | 'privacy' | 'thinking' | 'loading' | 'greeting' | 'celebrating' | 'error' | 'sleeping' | 'focus' | 'declining'

export default function Mascot({ state = 'idle', tracking = false, paused = false, idleRoam = false, pageTurns = false }: {
  state?: MascotState; tracking?: boolean; paused?: boolean
  /** Opt-in only (default false, every existing call site is unaffected): occasional small glances
   * while idle and not actively being pointer-tracked, reusing the same aim/interpolation the real
   * pointer-tracking already drives - never a separate fake animation path. */
  idleRoam?: boolean
  /** Opt-in only (default false): every 25-45s while idle, plays a one-shot look-down/hand-to-page/turn/
   * hand-back sequence across the mascot's already-independent head, hand and page parts (see mascot.css
   * mascot-turn-* keyframes) - layered on top of, and distinct from, the existing continuous page flutter. */
  pageTurns?: boolean
}) {
  const id = useId()
  const root = useRef<SVGSVGElement>(null)
  const fill = (name: string) => `url(#${id}-${name})`

  useEffect(() => {
    const svg = root.current
    if (!svg || typeof IntersectionObserver === 'undefined') return
    const reduced = window.matchMedia('(prefers-reduced-motion: reduce)')
    const pointer = window.matchMedia('(any-hover: hover) and (any-pointer: fine)')
    let visible = false
    let frame = 0
    let x = 0, y = 0, aimX = 0, aimY = 0
    const moving = () => visible && !document.hidden && !paused && !reduced.matches
    const paint = () => {
      svg.style.setProperty('--look-x', `${x.toFixed(2)}px`)
      svg.style.setProperty('--look-y', `${y.toFixed(2)}px`)
      svg.style.setProperty('--look-tilt', `${(x * .43).toFixed(2)}deg`)
    }
    const tick = () => {
      frame = 0
      if (!moving()) return
      x += (aimX - x) * .15
      y += (aimY - y) * .15
      if (Math.abs(aimX - x) + Math.abs(aimY - y) < .07) {
        x = aimX
        y = aimY
      } else frame = requestAnimationFrame(tick)
      paint()
    }
    const aim = (nextX: number, nextY: number) => {
      aimX = nextX
      aimY = nextY
      if (!frame && moving()) frame = requestAnimationFrame(tick)
    }
    const reset = () => aim(0, 0)
    let lastRealPointerAt = 0
    const onPointer = (event: PointerEvent) => {
      if (!moving() || !pointer.matches || event.pointerType === 'touch') return
      lastRealPointerAt = performance.now()
      const box = svg.getBoundingClientRect()
      const clamp = (value: number) => Math.max(-1, Math.min(1, value))
      aim(clamp((event.clientX - box.left - box.width * .5) / (box.width * .75)) * 8,
        clamp((event.clientY - box.top - box.height * .35) / (box.height * .65)) * 5)
    }
    let roamTimer = 0
    const roam = () => {
      roamTimer = window.setTimeout(() => {
        roam()
        if (!moving() || performance.now() - lastRealPointerAt < 3000) return
        aim((Math.random() - .5) * 4.5, (Math.random() - .5) * 2.4)
      }, 4200 + Math.random() * 2600)
    }
    let turnTimer = 0
    const turnDuration = 3400
    const turnPages = () => {
      turnTimer = window.setTimeout(() => {
        if (moving()) {
          svg.dataset.turning = 'true'
          window.setTimeout(() => { delete svg.dataset.turning }, turnDuration)
        }
        turnPages()
      }, 25_000 + Math.random() * 20_000)
    }
    const sync = () => {
      svg.dataset.active = String(moving())
      if (moving()) return
      cancelAnimationFrame(frame)
      frame = 0
      x = y = aimX = aimY = 0
      paint()
    }
    const observer = new IntersectionObserver(([entry]) => {
      visible = entry.isIntersecting
      sync()
    })
    observer.observe(svg)
    const follows = tracking && (state === 'idle' || state === 'greeting' || state === 'declining')
    if (follows) {
      window.addEventListener('pointermove', onPointer, { passive: true })
      document.documentElement.addEventListener('pointerleave', reset)
      window.addEventListener('blur', reset)
      if (idleRoam) roam()
    }
    if (pageTurns && state === 'idle') turnPages()
    document.addEventListener('visibilitychange', sync)
    reduced.addEventListener('change', sync)
    sync()
    return () => {
      observer.disconnect()
      cancelAnimationFrame(frame)
      window.clearTimeout(roamTimer)
      window.clearTimeout(turnTimer)
      delete svg.dataset.turning
      x = y = 0
      paint()
      window.removeEventListener('pointermove', onPointer)
      document.documentElement.removeEventListener('pointerleave', reset)
      window.removeEventListener('blur', reset)
      document.removeEventListener('visibilitychange', sync)
      reduced.removeEventListener('change', sync)
    }
  }, [idleRoam, pageTurns, paused, state, tracking])

  return <svg ref={root} viewBox="0 0 400 380" className="mascot" data-state={state} aria-hidden="true" focusable="false">
    <defs>
      <radialGradient id={`${id}-face`} cx=".48" cy=".78" r=".81" gradientTransform="matrix(1 0 0 .89 0 .086)">
        <stop stopColor="#fff6ce"/><stop offset=".27" stopColor="#f4e3bd"/><stop offset=".53" stopColor="#d8dfec"/><stop offset=".76" stopColor="#a0bdd8"/><stop offset=".89" stopColor="#607f9e"/><stop offset="1" stopColor="#243852"/>
      </radialGradient>
      <linearGradient id={`${id}-shell`} x2=".75" y2="1">
        <stop stopColor="#9dd6f0"/><stop offset=".27" stopColor="#eff7ff"/><stop offset=".53" stopColor="#8dabc2"/><stop offset=".82" stopColor="#49536a"/><stop offset="1" stopColor="#22293c"/>
      </linearGradient>
      <linearGradient id={`${id}-edge`} x2=".85" y2="1">
        <stop stopColor="#daefff"/><stop offset=".45" stopColor="#566b83"/><stop offset=".82" stopColor="#d4b188"/><stop offset="1" stopColor="#4f4352"/>
      </linearGradient>
      <linearGradient id={`${id}-metal`} x2=".85" y2="1">
        <stop stopColor="#435872"/><stop offset=".27" stopColor="#becde0"/><stop offset=".52" stopColor="#53667d"/><stop offset=".78" stopColor="#263246"/><stop offset="1" stopColor="#111c2a"/>
      </linearGradient>
      <radialGradient id={`${id}-toe`} cx=".34" cy=".23" r=".8">
        <stop stopColor="#8ca5bd"/><stop offset=".49" stopColor="#4b5c71"/><stop offset="1" stopColor="#263043"/>
      </radialGradient>
      <radialGradient id={`${id}-eye`} cx=".46" cy=".58" r=".65">
        <stop stopColor="#273546"/><stop offset=".58" stopColor="#101724"/><stop offset="1" stopColor="#060a16"/>
      </radialGradient>
      <linearGradient id={`${id}-gold`} x2=".18" y2="1">
        <stop stopColor="#fff5c0"/><stop offset=".34" stopColor="#ffe08b"/><stop offset=".8" stopColor="#e8a04f"/><stop offset="1" stopColor="#895327"/>
      </linearGradient>
      <linearGradient id={`${id}-cover`} x2=".35" y2="1">
        <stop stopColor="#745449"/><stop offset=".38" stopColor="#392c37"/><stop offset="1" stopColor="#141a2d"/>
      </linearGradient>
      <linearGradient id={`${id}-page`} x2="0" y2="1">
        <stop stopColor="#fff7bd"/><stop offset=".58" stopColor="#ffe4a0"/><stop offset="1" stopColor="#e99f44"/>
      </linearGradient>
      <radialGradient id={`${id}-booklight`}>
        <stop stopColor="#ffca69" stopOpacity=".76"/><stop offset=".42" stopColor="#ffb550" stopOpacity=".25"/><stop offset="1" stopColor="#ffac45" stopOpacity="0"/>
      </radialGradient>
      <radialGradient id={`${id}-shine`}>
        <stop stopColor="#fff5b3" stopOpacity=".9"/><stop offset="1" stopColor="#ffd883" stopOpacity="0"/>
      </radialGradient>
      <radialGradient id={`${id}-shadow`}>
        <stop stopColor="#090b1c" stopOpacity=".75"/><stop offset="1" stopColor="#090b1c" stopOpacity="0"/>
      </radialGradient>
      <clipPath id={`${id}-lens`}><ellipse rx="25" ry="30"/></clipPath>
    </defs>
    <ellipse cx="200" cy="349" rx="145" ry="21" fill={fill('shadow')}/>
    <g className="mascot-body">
      <path d="M154 205 Q199 181 246 207 L272 281 Q276 320 246 341 Q199 359 153 338 Q125 317 133 279Z" fill={fill('shell')} stroke={fill('edge')} strokeWidth="2"/>
      <ellipse cx="201" cy="210" rx="43" ry="13" fill="#252534" stroke={fill('gold')} strokeWidth="1.6"/>
      <path d="M169 304 Q201 319 234 304 L230 331 Q201 345 171 331Z" fill={fill('metal')} opacity=".9"/>
      {[0, 1].map((side) => <g key={side} transform={side ? 'translate(400 0) scale(-1 1)' : undefined}>
        <path d="M114 232 Q128 211 148 219 Q165 236 151 253 L124 284 Q106 294 93 278 Q84 266 96 252Z" fill={fill('metal')} stroke="#34465c" strokeWidth="2"/>
        <path d="M115 234 Q126 223 140 233 L133 250 L111 266 Q103 268 96 260Z" fill={fill('shell')}/>
        <path d="M111 300 Q138 283 161 306 Q178 328 160 346 Q131 362 104 340 Q88 321 111 300Z" fill={fill('metal')} stroke="#2d384d" strokeWidth="2"/>
        <ellipse cx="128" cy="324" rx="34" ry="28" transform="rotate(29 128 324)" fill={fill('shell')} stroke={fill('edge')} strokeWidth="2"/>
        <ellipse cx="124" cy="326" rx="27" ry="22" transform="rotate(29 124 326)" fill={fill('toe')} stroke="#252e40" strokeWidth="1.7"/>
        <path d="m109 324 21-10m-16 20 22-10m-16 17 20-9" fill="none" stroke="#1e293e" strokeWidth="2.4" strokeLinecap="round"/>
        <path d="M104 311q8-9 18-8" fill="none" stroke="#b8def1" strokeOpacity=".72" strokeWidth="1.8" strokeLinecap="round"/>
      </g>)}
      <ellipse className="mascot-booklight" cx="200" cy="231" rx="137" ry="76" fill={fill('booklight')}/>
      <g className="mascot-book">
        <path d="M97 225 Q151 228 194 248 Q200 252 207 247 Q254 226 303 225 L285 301 Q249 307 213 327 Q200 334 185 326 L113 300Z" fill={fill('cover')} stroke="#9b694b" strokeWidth="2"/>
        <path d="M101 224 L111 211 Q158 213 199 245 Q239 213 289 211 L300 224 Q248 228 211 251 Q199 258 188 251 Q148 230 101 224Z" fill={fill('page')} stroke="#ffc871" strokeWidth="1.1"/>
        <path d="M108 216 Q158 220 197 249 M105 220 Q153 225 192 249 M292 216 Q240 221 203 249 M296 221 Q247 226 208 249" fill="none" stroke="#bd742f" strokeOpacity=".72" strokeWidth="1"/>
        <path className="mascot-page" d="M199 247 Q218 219 257 208 Q272 206 289 211 Q232 221 207 250Z" fill="#fff2bc"/>
        <path d="M190 253 Q200 259 212 253 L209 323 Q200 330 190 323Z" fill="#211d2d" stroke="#805244" strokeWidth="1.2"/>
        <path d="M193 274q7 4 14 0m-14 6q7 4 14 0m-14 6q7 4 14 0m-14 23q7 4 14 0" stroke="#b48552" strokeOpacity=".7" fill="none"/>
        <path d="M117 244 Q156 248 182 263 L181 309 Q151 296 128 291Z M283 244 Q247 249 220 264 L220 309 Q248 297 272 292Z" fill="none" stroke="#bd8659" strokeOpacity=".43"/>
        <path d="m145 258 7 11-5 8-7-10Zm102 5 8-8 5 9-8 8Z" fill="none" stroke="#ecc284" strokeOpacity=".65"/>
        <path d="m137 282 24 8m78-2 24-8" stroke="#c09764" strokeOpacity=".63" strokeLinecap="round"/>
      </g>
      {[0, 1].map((side) => <g key={side} transform={side ? 'translate(400 0) scale(-1 1)' : undefined}>
        <g className={side ? 'mascot-hand right-hand' : 'mascot-hand left-hand'}>
          <path d="M96 270q5-12 20-11l13 5-3 25q-16 8-28-3-6-5-2-16Z" fill={fill('metal')} stroke="#293043" strokeWidth="1.5"/>
          <path d="M114 264q4-7 13-5l11 5q5 5-2 9l-15-4Zm4 12q3-4 8-3l12 3q4 5-2 8l-14-2Zm-1 9q3-3 7-2l11 3q3 4-3 7l-11-1Z" fill={fill('shell')} stroke="#252333" strokeWidth="1.5"/>
          <path d="M101 271q3-7 11-7" fill="none" stroke="#def4ff" strokeOpacity=".75" strokeWidth="1.4" strokeLinecap="round"/>
        </g>
      </g>)}
    </g>
    <g className="mascot-head">
      <g className="mascot-head-float">
        {[0, 1].map((side) => <g key={side} transform={side ? 'translate(400 0) scale(-1 1)' : undefined}>
          <ellipse cx="82" cy="125" rx="23" ry="44" transform="rotate(-8 82 125)" fill={fill('metal')} stroke="#29374b" strokeWidth="2"/>
          <ellipse cx="78" cy="125" rx="15" ry="39" transform="rotate(-8 78 125)" fill="#644534" stroke={fill('gold')} strokeWidth="3"/>
          <path d="M73 93q-13 24 1 62" fill="none" stroke="#ffdc83" strokeWidth="2" strokeLinecap="round"/>
        </g>)}
        <path d="M80 122C77 64 114 31 167 24C211 16 267 28 295 56C319 79 325 117 317 151C307 195 264 224 201 224C138 224 90 198 82 155Z" fill={fill('face')} stroke={fill('edge')} strokeWidth="2.5"/>
        <path d="M127 36C167 17 228 18 270 37L267 58Q264 78 240 82Q192 90 159 80Q142 77 135 61Z" fill={fill('shell')} stroke="#658098" strokeWidth="1.5"/>
        <path d="M149 43q25-12 54-10m12 0q22 1 39 7" fill="none" stroke="#c5f1ff" strokeWidth="4" strokeOpacity=".85" strokeLinecap="round"/>
        <path d="M151 71q34 22 98 7" fill="none" stroke="#ffe2a1" strokeOpacity=".75" strokeWidth="1.2"/>
        <path d="M108 76q-13 14-16 33m195-41q10 11 14 23" fill="none" stroke="#eff9ff" strokeOpacity=".7" strokeWidth="2" strokeLinecap="round"/>
        <ellipse cx="200" cy="192" rx="99" ry="30" fill={fill('shine')} opacity=".47"/>
        {[149, 250].map((eye, index) => <g key={eye} transform={`translate(${eye} 143) rotate(${index ? 7 : -7})`}>
          <g className={`mascot-eye ${index ? 'eye-right' : 'eye-left'}`} data-layer={index ? 'right-eye' : 'left-eye'}>
            <ellipse rx="29" ry="34" fill="#4c4550" stroke={fill('gold')} strokeWidth="2.4"/>
            <ellipse rx="25" ry="30" fill={fill('eye')} stroke="#0b101b" strokeWidth="1.5"/>
            <g clipPath={`url(#${id}-lens)`}><g className="mascot-pupil" data-layer="gaze">
              <ellipse cy="-1" rx="14" ry="18" fill="#0c1422" stroke="#435267" strokeOpacity=".54"/>
              <ellipse cx="-8" cy="-12" rx="5" ry="6" transform="rotate(22 -8 -12)" fill="#f4faff"/>
              <circle cx="8" cy="-16" r="2.1" fill="#a8d8f6"/><circle cx="-14" cy="2" r="1.25" fill="#f5e6c6"/>
              <path d="M-11 20q16 9 27-9-1 17-17 16Z" fill={fill('gold')} opacity=".85"/>
              <circle cx="7" cy="21" r="2.4" fill="#fff2ba"/>
            </g></g>
            <path d="M-24-7q-1-11 7-17" fill="none" stroke="#adc5d8" strokeOpacity=".44" strokeWidth="1.4" strokeLinecap="round"/>
          </g>
          <path className="mascot-eyelid" data-layer="eyelid" d="M-24-1Q0 14 24-1" fill="none" stroke="#594044" strokeWidth="3.6" strokeLinecap="round"/>
        </g>)}
        <ellipse cx="117" cy="177" rx="14" ry="7" fill="#ffb888" opacity=".39"/><ellipse cx="282" cy="177" rx="14" ry="7" fill="#ffb888" opacity=".39"/>
        <g className="mascot-expression" data-layer="expression">
          <path className="mascot-smile" d="M185 188q15 16 31 0" stroke="#6c4637" strokeWidth="3.5" strokeLinecap="round" fill="none"/>
          <path className="mascot-delight" d="M181 185q19 11 38 0-3 19-19 19t-19-19Z" fill="#684044" stroke="#85574a" strokeWidth="1.4"/>
          <path className="mascot-delight" d="M188 198q11-6 23 0-10 8-23 0Z" fill="#edb1a2"/>
          <ellipse className="mascot-thought" cx="199" cy="192" rx="6" ry="4.8" fill="#6c4637"/>
          <path className="mascot-concern" d="M190 194q10-7 21-2" fill="none" stroke="#6c4637" strokeWidth="3" strokeLinecap="round"/>
        </g>
      </g>
    </g>
    <g className="mascot-sparks" fill={fill('gold')}>
      <path d="M56 93l3 10 10 3-10 3-3 10-3-10-10-3 10-3Z M343 70l4 11 10 4-10 3-4 11-3-11-11-3 11-4Z"/>
      <circle cx="69" cy="152" r="3"/><circle cx="350" cy="135" r="2.6"/>
    </g>
    <g className="mascot-status-lights" fill="#ffe39d"><circle cx="335" cy="106" r="3"/><circle cx="348" cy="96" r="4"/><circle cx="364" cy="84" r="5"/></g>
  </svg>
}
