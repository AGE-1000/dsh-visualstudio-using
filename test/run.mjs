import { run as schemaRun } from './schema.mjs';
import { run as formatRun } from './format.mjs';
import { run as protocolRun } from './protocol.mjs';
import { run as pluginLoadRun } from './plugin-load.mjs';

const results = [];
let failures = 0;

function check(name, condition, detail) {
  const ok = !!condition;
  if (!ok) failures += 1;
  results.push({ name, ok, detail: detail || '' });
  const mark = ok ? 'PASS' : 'FAIL';
  console.log(mark + '  ' + name + (ok || !detail ? '' : '  ← ' + detail));
}

const suites = [
  ['schema', schemaRun],
  ['format', formatRun],
  ['protocol', protocolRun],
  ['plugin-load', pluginLoadRun]
];

for (const [name, runner] of suites) {
  console.log('\n== ' + name + ' ==');
  try {
    await runner(check);
  } catch (error) {
    failures += 1;
    console.log('FAIL  ' + name + ' 抛异常: ' + (error && error.stack ? error.stack.split('\n')[0] : error));
  }
}

const total = results.length;
const passed = total - failures;
console.log('\n结果: ' + passed + '/' + total + ' 通过');
if (failures > 0) {
  console.log('失败项:');
  for (const r of results) if (!r.ok) console.log('  - ' + r.name + ' : ' + r.detail);
}
process.exit(failures > 0 ? 1 : 0);