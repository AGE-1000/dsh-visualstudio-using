import { text, optString, optNumber } from './shared.js';
import { formatMetrics, formatProfile } from '../format/text.js';

export function createMetricsTools({ bridge }) {
  return [
    {
      name: 'vs_metrics',
      description: '采集进程 CPU / 内存 / 句柄 / 线程（OS 级，任何进程都可用，不要求 VS）。按 intervalMs 采样 samples 次，返回序列与峰值；cpuPercent 已按逻辑核归一。',
      parameters: {
        pid: optString('目标进程 PID；与 processName 二选一'),
        processName: optString('进程名（不带 .exe）'),
        intervalMs: optNumber('采样间隔毫秒，默认 500（200-5000）'),
        samples: optNumber('采样次数，默认 6（1-60）')
      },
      output: {
        schema: { type: 'object', additionalProperties: true, properties: {} },
        render(args, value) { return text(formatMetrics(value)); }
      },
      async execute(args) {
        const pid = args.pid ? Number(args.pid) : 0;
        if (!pid && !args.processName) throw new Error('INVALID_ARGUMENT: 需要 pid 或 processName');
        return bridge.request('metrics.sample', { pid: Number.isFinite(pid) ? pid : 0, processName: args.processName, intervalMs: args.intervalMs || 500, samples: args.samples || 6 }, { timeoutMs: 180000 });
      }
    },
    {
      name: 'vs_profile',
      description: '性能探测：有 dotnet-trace 时采集 CPU 采样轨迹（nettrace）；没有则明确降级为 OS 采样摘要并说明原因，绝不伪装成剖析结果。',
      parameters: {
        pid: optString('被调试进程 PID'),
        mode: { type: 'string', enum: ['auto', 'trace', 'sample'], description: 'auto 优先 dotnet-trace，sample 只用 OS 采样' },
        durationSec: optNumber('采集时长秒，默认 10（2-120）')
      },
      output: {
        schema: { type: 'object', additionalProperties: true, properties: {} },
        render(args, value) { return text(formatProfile(value)); }
      },
      async execute(args) {
        const pid = args.pid ? Number(args.pid) : 0;
        if (!pid) throw new Error('INVALID_ARGUMENT: 需要 pid（被调试进程）');
        return bridge.request('profile.start', { pid: Number(pid), mode: args.mode || 'auto', durationSec: args.durationSec || 10 }, { timeoutMs: 240000 });
      }
    }
  ];
}
