import { text, optString, optNumber } from './shared.js';
import { formatGpu } from '../format/text.js';

export function createGpuTools({ bridge }) {
  return [
    {
      name: 'vs_gpu',
      description: '采集进程的 GPU 使用率与显存：按引擎（3d / compute / copy / videodecode / videoencode）给出利用率，并给出专用/共享显存。任何进程可用，不要求 VS。定位「谁在吃 GPU」时先用它。',
      parameters: {
        pid: optString('目标进程 PID；与 processName 二选一'),
        processName: optString('进程名（不带 .exe）'),
        intervalMs: optNumber('采样间隔毫秒，默认 500（200-5000）'),
        samples: optNumber('采样次数，默认 4（1-30）')
      },
      output: {
        schema: { type: 'object', additionalProperties: true, properties: {} },
        render(args, value) { return text(formatGpu(value)); }
      },
      async execute(args) {
        const pid = args.pid ? Number(args.pid) : 0;
        if (!pid && !args.processName) throw new Error('INVALID_ARGUMENT: 需要 pid 或 processName');
        return bridge.request('gpu.sample', {
          pid: Number.isFinite(pid) ? pid : 0,
          processName: args.processName,
          intervalMs: args.intervalMs || 500,
          samples: args.samples || 4
        }, { timeoutMs: 120000 });
      }
    }
  ];
}
