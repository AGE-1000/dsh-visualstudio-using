import { text, optString, optNumber } from './shared.js';
import { formatProfiler } from '../format/text.js';

export function createProfilerTools({ bridge }) {
  return [
    {
      name: 'vs_profiler',
      description: '驱动 Visual Studio 性能探查器（Diagnostics Hub）：open 打开探查器页面（CPU 使用率 / GPU 使用情况 / 内存使用率 / 事件查看器 / 文件 IO），start 启动一次采集，stop 停止并给出会话文件，status/list 查看状态与历史会话。采集结果是 .diagsession，可在 VS 里打开看火焰图与时间线。',
      parameters: {
        action: { type: 'string', enum: ['open', 'start', 'stop', 'status', 'list'], description: '动作，默认 status' },
        limit: optNumber('list 最多返回多少个会话，默认 10（1-50）'),
        note: optString('可选备注，仅回显，便于在会话里做标记')
      },
      output: {
        schema: { type: 'object', additionalProperties: true, properties: {} },
        render(args, value) { return text(formatProfiler(args.action || 'status', value)); }
      },
      async execute(args) {
        const action = args.action || 'status';
        if (action === 'open') return bridge.request('profiler.open', {}, { timeoutMs: 60000 });
        if (action === 'start') return bridge.request('profiler.start', {}, { timeoutMs: 90000 });
        if (action === 'stop') return bridge.request('profiler.stop', {}, { timeoutMs: 90000 });
        if (action === 'list') return bridge.request('profiler.list', { limit: args.limit || 10 }, { timeoutMs: 30000 });
        return bridge.request('profiler.status', {}, { timeoutMs: 30000 });
      }
    }
  ];
}
