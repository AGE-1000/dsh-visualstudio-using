import { text, optString, optNumber } from './shared.js';
import { formatOutput } from '../format/text.js';

export function createOutputTools({ bridge }) {
  return [
    {
      name: 'vs_output',
      description: '增量读取 Visual Studio 输出窗口：Debug（调试输出与异常）、Build（构建）、General、Tests。用 sinceOffset 续读上次返回的 nextOffset，避免重复拉全量。',
      parameters: {
        pane: { type: 'string', enum: ['Debug', 'Build', 'General', 'Tests'], description: '面板名，默认 Debug' },
        sinceOffset: optNumber('从哪个字符偏移开始读，默认 0；用上次返回的 nextOffset 续读'),
        maxBytes: optNumber('最多返回多少字符，默认 60000')
      },
      output: {
        schema: { type: 'object', additionalProperties: true, properties: {} },
        render(args, value) { return text(formatOutput(value)); }
      },
      async execute(args) {
        return bridge.request('output.read', { pane: args.pane || 'Debug', sinceOffset: args.sinceOffset || 0, maxBytes: args.maxBytes || 60000 });
      }
    }
  ];
}
