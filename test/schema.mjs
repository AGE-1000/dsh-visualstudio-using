import { createAllTools } from '../lib/tools/index.js';
import { formatStack, formatLocals, formatMetrics, formatCapabilities, formatBreakpoints } from '../lib/format/text.js';

const ALLOWED_KEYS = new Set(['type', 'oneOf', 'properties', 'required', 'additionalProperties', 'items', 'enum', 'const', 'description', 'title', 'default']);
const FORBIDDEN = ['pattern', 'minItems', 'maxItems', 'minimum', 'maximum', 'minLength', 'maxLength', 'multipleOf', 'format', '$ref', 'allOf', 'anyOf', 'not', 'dependencies', 'propertyNames'];
const ALLOWED_TYPES = new Set(['string', 'number', 'integer', 'boolean', 'object', 'array']);

function walk(schema, path, problems) {
  if (!schema || typeof schema !== 'object') { problems.push(path + ': schema 不是对象'); return; }
  for (const key of Object.keys(schema)) {
    if (FORBIDDEN.indexOf(key) >= 0) problems.push(path + ': 使用了 PTC 不支持的 ' + key);
    if (!ALLOWED_KEYS.has(key)) problems.push(path + ': 未知关键字 ' + key);
  }
  if (schema.type !== undefined) {
    if (typeof schema.type !== 'string') problems.push(path + ': type 必须是单个字符串');
    else if (!ALLOWED_TYPES.has(schema.type)) problems.push(path + ': type 不受支持 ' + schema.type);
  }
  if (schema.properties) for (const [k, v] of Object.entries(schema.properties)) walk(v, path + '.' + k, problems);
  if (schema.items) walk(schema.items, path + '[]', problems);
  if (Array.isArray(schema.oneOf)) schema.oneOf.forEach((s, i) => walk(s, path + '.oneOf[' + i + ']', problems));
}

function stubBridge() {
  return {
    request: async () => ({}),
    on: () => () => {},
    status: () => ({ running: false }),
    dispose: async () => {}
  };
}

export async function run(check) {
  const tools = createAllTools({ bridge: stubBridge(), ctx: {}, config: {} });
  check('工具数量为 14', tools.length === 14, '实际 ' + tools.length);
  const names = new Set();
  for (const tool of tools) {
    check('工具名合法: ' + tool.name, /^vs_[a-z_]+$/.test(tool.name), tool.name);
    check('工具名唯一: ' + tool.name, !names.has(tool.name));
    names.add(tool.name);
    check('描述非空: ' + tool.name, typeof tool.description === 'string' && tool.description.length > 10);
    check('有 execute: ' + tool.name, typeof tool.execute === 'function');

    const problems = [];
    if (!tool.parameters || typeof tool.parameters !== 'object' || Array.isArray(tool.parameters)) problems.push('parameters 必须是「参数名→schema」映射');
    else for (const [k, v] of Object.entries(tool.parameters)) walk(v, 'parameters.' + k, problems);
    walk(tool.output && tool.output.schema, tool.name + '.output.schema', problems);
    check('schema 合规: ' + tool.name, problems.length === 0, problems.slice(0, 4).join(' | '));

    check('output.render 是函数: ' + tool.name, tool.output && typeof tool.output.render === 'function');
    let rendered = null;
    try {
      rendered = tool.output.render({}, {});
    } catch (error) {
      rendered = null;
    }
    const okRender = Array.isArray(rendered) && rendered.length > 0 && rendered[0] && rendered[0].type === 'text' && typeof rendered[0].text === 'string';
    check('render 返回 ContentBlock[]: ' + tool.name, okRender);
  }
}
