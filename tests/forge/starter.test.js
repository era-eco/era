'use strict';

const assert = require('node:assert/strict');
const { execFileSync } = require('node:child_process');
const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');
const test = require('node:test');
const { defaultState, validateState, generateFiles, buildZip } = require('../../website/forge.js');

const root = path.resolve(__dirname, '../..');
const vm = path.join(root, 'vm/bin/Release/net10.0/Era.Vm.dll');
const compiler = path.join(root, 'compiler/m1/bin/Release/net10.0/Era.Compiler.dll');

test('Forge rejects invalid emitted names, reserved words and normalized duplicates', () => {
  const state = structuredClone(defaultState);
  const entity = state.entities[0];
  for (const raw of ['123abc', '_123abc', '123', '---', '', 'return', 'customerId']) {
    entity.fields[0].name = raw;
    assert.ok(validateState(state).some(issue => issue.includes('Order:') && issue.includes('field')), raw);
  }
  entity.fields[0].name = 'order2Id';
  assert.deepEqual(validateState(state), []);
  entity.actions.push({ ...entity.actions[0] });
  assert.match(validateState(state).join(' '), /Duplicate hook/);
  state.entities.push(structuredClone(entity));
  assert.match(validateState(state).join(' '), /Duplicate entity/);
});

for (const router of [true, false]) {
  test('Forge ZIP compiles and runs with Router ' + (router ? 'enabled' : 'disabled'), async t => {
    const state = structuredClone(defaultState);
    state.modules['web.router'] = router;
    state.modules['ica.cancel_latest_order'] = !router;
    state.entities[0].fields[0].name = 'order2Id';
    assert.deepEqual(validateState(state), []);
    const temp = fs.mkdtempSync(path.join(os.tmpdir(), 'era-forge-test-'));
    t.after(() => fs.rmSync(temp, { recursive: true, force: true }));
    const zip = buildZip(generateFiles(state));
    fs.writeFileSync(path.join(temp, 'starter.zip'), Buffer.from(await zip.arrayBuffer()));
    execFileSync('pwsh', ['-NoProfile', '-NonInteractive', '-Command',
      'Expand-Archive -LiteralPath starter.zip -DestinationPath extracted -ErrorAction Stop'], { cwd: temp });

    const cwd = path.join(temp, 'extracted', 'orders');
    const env = { ...process.env, ERA_ROOT: root, ERA_EDK_DIR: path.join(root, 'edk'),
      ERA_STDLIB_DIR: path.join(root, 'stdlib'), ERA_COMPILER: compiler,
      ERA_M1_BIN_DIR: path.dirname(compiler), ERA_COSMOS_HOME: path.join(temp, 'home') };
    const run = (...args) => execFileSync('dotnet', args, { cwd, env, encoding: 'utf8' });
    const read = file => fs.readFileSync(path.join(cwd, file), 'utf8');
    const main = 'src/services/main.era';
    assert.equal(JSON.parse(read('forge.json')).modules.includes('web.router'), router);
    assert.equal(read(main).includes('use Router'), router);
    assert.match(read(main), /order2_id/);
    assert.equal(fs.existsSync(path.join(cwd, 'generated/contracts/ica.cancel_latest_order.json')), !router);
    const deps = read('scripts/run-local.txt').match(/^era load (.+)$/m)[1].trim().split(/\s+/);
    assert.equal(deps.includes('router'), router);
    run(vm, 'load', ...deps, '--offline');
    run(compiler, '--check', '--strict', 'src/hooks/canCancel.era');
    run(compiler, '--check', '--strict', main);
    const output = run(vm, 'run', main).trim().split(/\r?\n/);
    assert.equal(output.includes('200'), router);
    assert.ok(output.includes('ERA Forge starter loaded: orders'));
  });
}
