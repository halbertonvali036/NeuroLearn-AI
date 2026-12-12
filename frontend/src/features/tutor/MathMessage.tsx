import Markdown from 'react-markdown'
import rehypeKatex from 'rehype-katex'
import remarkMath from 'remark-math'
import 'katex/dist/katex.min.css'

export default function MathMessage({ text }: { text: string }) {
  return <Markdown skipHtml disallowedElements={['img']} remarkPlugins={[remarkMath]}
    rehypePlugins={[[rehypeKatex, { trust: false, maxExpand: 250, maxSize: 10 }]]}>{text}</Markdown>
}
