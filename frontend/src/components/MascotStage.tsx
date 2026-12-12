import Mascot from './Mascot'
import type { ComponentProps } from 'react'

const stars = [[38, 100], [68, 187], [102, 61], [200, 46], [314, 67], [391, 97], [428, 157], [408, 238], [366, 278], [57, 251], [112, 297], [325, 31], [462, 187], [142, 44], [437, 62], [28, 209], [53, 48], [407, 38], [364, 112]]

export function MascotStage(props: ComponentProps<typeof Mascot>) {
  return <div className="mascot-stage" aria-hidden="true">
    <svg viewBox="0 0 480 380" className="mascot-orbits" fill="none">
      <ellipse cx="240" cy="188" rx="144" ry="140" stroke="#8bbaff" strokeOpacity=".32"/>
      <ellipse cx="240" cy="188" rx="170" ry="162" stroke="#a08bef" strokeOpacity=".24" strokeDasharray="2 6"/>
      <ellipse cx="240" cy="188" rx="193" ry="178" stroke="#84b7f9" strokeOpacity=".16"/>
      <path d="M48 270C81 313 205 319 326 279S474 181 432 159M38 121C75 81 190 80 306 115S458 198 443 230" stroke="#7bbaff" strokeOpacity=".25"/>
      <ellipse cx="240" cy="312" rx="140" ry="27" stroke="#ffc281" strokeOpacity=".33"/>
      <ellipse cx="240" cy="312" rx="174" ry="39" stroke="#91bcff" strokeOpacity=".22"/>
      <path d="M68 90h26m-13-13v26m321 104h16m-8-8v16M87 254h23m-11.5-11.5v23M369 78h22m-11-11v22" stroke="#bbd9ff" strokeOpacity=".48"/>
      {stars.map(([x, y], index) => <circle key={index} className={index % 4 === 0 ? 'ambient-spark' : undefined}
        cx={x} cy={y} r={index % 4 === 0 ? 2.4 : 1.25} fill={index % 3 === 0 ? '#ffcf85' : '#b4d6ff'} opacity={index % 4 === 0 ? .91 : .58}/>)}
      <path d="m66 208 13-7 14 7-14 8Zm0 6 13 8 14-8m306-75 12-7 12 7-12 7Zm12 7v13l12-7v-13m-12 20-12-7v-13" stroke="#9ebcff" strokeOpacity=".72" strokeLinejoin="round"/>
    </svg>
    <Mascot {...props} />
  </div>
}
