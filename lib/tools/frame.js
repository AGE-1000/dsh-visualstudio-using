import { text, optString, optNumber } from './shared.js';
import { formatFrame } from '../format/text.js';

export function createFrameTools({ bridge }) {
  return [
    {
      name: 'vs_frame_report',
      description: '帧预算报告：在同一时间窗口里同时采集进程 CPU 与 GPU，判断这一帧是 CPU-bound 还是 GPU-bound，并给出优化方向。用于游戏掉帧排查的第一步。',
      parameters: {
        pid: optString('目标进程 PID；与 processName 二选一'),
        processName: optString('进程名（不带 .exe）'),
        durationSec: optNumber('采样时长秒，默认 8（2-60）'),
        intervalMs: optNumber('采样间隔毫秒，默认 500（>=200）')
      },
      output: {
        schema: { type: 'object', additionalProperties: true, properties: {} },
        render(args, value) { return text(formatFrame(value)); }
      },
      async execute(args) {
        const pid = args.pid ? Number(args.pid) : 0;
        if (!pid && !args.processName) throw new Error('INVALID_ARGUMENT: 需要 pid 或 processName');
        return bridge.request('frame.report', {
          pid: Number.isFinite(pid) ? pid : 0,
          processName: args.processName,
          durationSec: args.durationSec || 8,
          intervalMs: args.intervalMs || 500
        }, { timeoutMs: 180000 });
      }
    }
  ];
}
