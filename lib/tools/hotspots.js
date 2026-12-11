import { text, optNumber } from './shared.js';
import { formatHotspots } from '../format/text.js';

export function createHotspotTools({ bridge }) {
  return [
    {
      name: 'vs_hotspots',
      description: '函数级 CPU 归因：反复中断调试器并抓调用栈，统计每个函数出现在栈顶（self）与栈中（inclusive）的比例，找出吃 CPU 的函数。需要调试器已经在运行。注意：栈采样会让被调试进程反复暂停，帧率明显下降，属于 profiling 手段。',
      parameters: {
        mode: { type: 'string', enum: ['debugger', 'dotnet', 'auto'], description: '采样方式，debugger 用调试器栈采样，dotnet 需要 dotnet-trace（默认 auto：有 dotnet-trace 才用）' },
        samples: optNumber('采样次数，默认 40（5-300）'),
        intervalMs: optNumber('每次采样之间的间隔毫秒，默认 80（>=20）'),
        depth: optNumber('每次最多记录多少层栈帧，默认 6')
      },
      output: {
        schema: { type: 'object', additionalProperties: true, properties: {} },
        render(args, value) { return text(formatHotspots(value)); }
      },
      async execute(args) {
        return bridge.request('hotspots.collect', {
          mode: args.mode || 'auto',
          samples: args.samples || 40,
          intervalMs: args.intervalMs || 80,
          depth: args.depth || 6
        }, { timeoutMs: 300000 });
      }
    }
  ];
}
