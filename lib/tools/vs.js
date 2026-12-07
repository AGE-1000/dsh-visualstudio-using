import { text, optString, optBoolean } from './shared.js';
import { formatCapabilities, formatConnect, formatStatus } from '../format/text.js';

export function createVsTools({ bridge }) {
  return [
    {
      name: 'vs_capabilities',
      description: '探测这台机器能用什么：Visual Studio 是否安装、有哪些实例、EnvDTE 是否可用、性能采集来源（OS / dotnet-trace）、helper 是否就绪、是否提权。任何其他 VS 操作之前先调用它。',
      parameters: {},
      output: {
        schema: { type: 'object', additionalProperties: true, properties: {} },
        render(args, value) { return text(formatCapabilities(value)); }
      },
      async execute() { return bridge.request('vs.capabilities', {}); }
    },
    {
      name: 'vs_status',
      description: '列出当前正在运行的 Visual Studio 实例（含 PID、版本、解决方案、调试模式），并标明 DSH 当前连着哪一个。多实例时用它拿到 instanceId。',
      parameters: {
        refresh: optBoolean('是否重新枚举 ROT，默认 true')
      },
      output: {
        schema: { type: 'object', additionalProperties: true, properties: {} },
        render(args, value) { return text(formatStatus(value)); }
      },
      async execute(args) { return bridge.request('vs.status', { refresh: args.refresh !== false }); }
    },
    {
      name: 'vs_connect',
      description: '连接到指定的 Visual Studio 实例。可用 instanceId（vs_status 里的完整串）、pid 或 solutionPath 指定；只有一个实例时可省略。launch=true 会在没有实例时启动 VS 并等待它进入 ROT。',
      parameters: {
        instanceId: optString('实例标识，例如 !VisualStudio.DTE.17.0:12345'),
        pid: optString('Visual Studio 进程 PID'),
        solutionPath: optString('按已打开的解决方案绝对路径挑选实例'),
        launch: optBoolean('没有实例时是否启动 VS（默认 false）')
      },
      output: {
        schema: { type: 'object', additionalProperties: true, properties: {} },
        render(args, value) { return text(formatConnect(value)); }
      },
      async execute(args) {
        const pid = args.pid ? Number(args.pid) : 0;
        return bridge.request('vs.connect', {
          instanceId: args.instanceId,
          pid: Number.isFinite(pid) ? pid : 0,
          solutionPath: args.solutionPath,
          launch: args.launch === true
        });
      }
    }
  ];
}
