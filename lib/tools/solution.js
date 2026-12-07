import { text, optString, optBoolean } from './shared.js';
import { formatSolution } from '../format/text.js';

export function createSolutionTools({ bridge }) {
  return [
    {
      name: 'vs_solution',
      description: '操作解决方案：open（打开 .sln）、close、build（构建并等结束）、clean、setStartupProject（设置启动项目）、listProjects。构建返回错误数与状态。',
      parameters: {
        action: { type: 'string', enum: ['open', 'close', 'build', 'clean', 'setStartupProject', 'listProjects'], description: '要执行的动作' },
        path: optString('open 时的 .sln 绝对路径'),
        project: optString('setStartupProject 时的项目名或唯一名'),
        configuration: optString('build/clean 用的配置，例如 Debug'),
        wait: optBoolean('是否等待构建结束，默认 true')
      },
      output: {
        schema: { type: 'object', additionalProperties: true, properties: {} },
        render(args, value) { return text(formatSolution(value)); }
      },
      async execute(args) {
        if (!args.action) throw new Error('INVALID_ARGUMENT: 缺少 action（open/close/build/clean/setStartupProject/listProjects）');
        if (args.action === 'open' && !args.path) throw new Error('INVALID_ARGUMENT: open 需要 path（.sln 绝对路径）');
        return bridge.request('solution.exec', {
          action: args.action,
          path: args.path,
          project: args.project,
          configuration: args.configuration,
          wait: args.wait !== false
        });
      }
    }
  ];
}
