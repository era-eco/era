'use strict';

const assert = require('assert');
const cp = require('child_process');
const fs = require('fs');
const os = require('os');
const path = require('path');
const { resolveEdkTool, buildSpawnSpec, buildToolEnv } = require('../edkDiscovery');

function parseArgs(argv) {
  for (let i = 0; i < argv.length; i++) {
    if (argv[i] === '--edk-dir' && i + 1 < argv.length) {
      return argv[i + 1];
    }
  }
  return process.env.ERA_TEST_EDK_DIR || '';
}

function sendLsp(proc, obj) {
  const body = Buffer.from(JSON.stringify(obj), 'utf8');
  const header = Buffer.from('Content-Length: ' + body.length + '\r\n\r\n', 'ascii');
  proc.stdin.write(Buffer.concat([header, body]));
}

function createLspReader(proc) {
  let buf = Buffer.alloc(0);
  const queue = [];
  const waiters = [];

  proc.stdout.on('data', (chunk) => {
    buf = Buffer.concat([buf, chunk]);
    while (true) {
      const headerEnd = buf.indexOf('\r\n\r\n');
      if (headerEnd === -1) return;
      const header = buf.slice(0, headerEnd).toString('ascii');
      const match = /Content-Length:\s*(\d+)/i.exec(header);
      if (!match) {
        buf = buf.slice(headerEnd + 4);
        continue;
      }
      const len = parseInt(match[1], 10);
      const total = headerEnd + 4 + len;
      if (buf.length < total) return;
      const body = buf.slice(headerEnd + 4, total).toString('utf8');
      buf = buf.slice(total);
      const msg = JSON.parse(body);
      if (waiters.length > 0) {
        waiters.shift().resolve(msg);
      } else {
        queue.push(msg);
      }
    }
  });

  return function nextMessage(timeoutMs) {
    if (queue.length > 0) {
      return Promise.resolve(queue.shift());
    }
    return new Promise((resolve, reject) => {
      const timer = setTimeout(() => {
        const idx = waiters.findIndex((w) => w.resolve === wrappedResolve);
        if (idx >= 0) waiters.splice(idx, 1);
        reject(new Error('Timed out waiting for LSP message'));
      }, timeoutMs || 30000);
      function wrappedResolve(msg) {
        clearTimeout(timer);
        resolve(msg);
      }
      waiters.push({ resolve: wrappedResolve, reject });
    });
  };
}

async function main() {
  const edkDir = parseArgs(process.argv.slice(2));
  if (!edkDir) {
    console.error('Usage: node edkLspSmoke.js --edk-dir <packaged-edk-dir>');
    process.exit(2);
  }

  // Verify all 3 discovery mechanisms against the packaged EDK
  const bySetting = resolveEdkTool('era-lsp', { edkPathSetting: edkDir, env: { PATH: '' } });
  assert.ok(bySetting, 'era-lsp must resolve via era.edkPath');
  assert.strictEqual(bySetting.source, 'era.edkPath');

  const byEnv = resolveEdkTool('era-lsp', {
    edkPathSetting: '',
    env: { ERA_EDK_DIR: path.join(edkDir, 'edk'), PATH: '' }
  });
  assert.ok(byEnv, 'era-lsp must resolve via ERA_EDK_DIR pointing at edk/');
  assert.strictEqual(byEnv.source, 'ERA_EDK_DIR');

  const byPath = resolveEdkTool('era-lsp', {
    edkPathSetting: '',
    env: { PATH: path.join(edkDir, 'bin') }
  });
  assert.ok(byPath, 'era-lsp must resolve via PATH pointing at bin/');
  assert.strictEqual(byPath.source, 'PATH');

  // Verify --version from an isolated temp directory outside the repository
  const isolatedWorkDir = fs.mkdtempSync(path.join(os.tmpdir(), 'era_lsp_smoke_'));
  try {
    const cleanBaseEnv = Object.assign({}, process.env);
    delete cleanBaseEnv.ERA_EDK_DIR;
    delete cleanBaseEnv.ERA_STDLIB_DIR;
    delete cleanBaseEnv.ERA_ROOT;

    const env = buildToolEnv(cleanBaseEnv, bySetting);
    const verSpec = buildSpawnSpec(bySetting.command, ['--version'], { env });
    const verRes = cp.spawnSync(
      verSpec.file,
      verSpec.args,
      Object.assign({ cwd: isolatedWorkDir, env, encoding: 'utf8' }, verSpec.options)
    );
    assert.strictEqual(verRes.status, 0, 'era-lsp --version failed: ' + verRes.stderr);
    assert.strictEqual(verRes.stdout.trim(), 'era-lsp 0.3.0');

    // Launch real stdio LSP from the packaged EDK in isolatedWorkDir
    const lspSpec = buildSpawnSpec(bySetting.command, [], { env });
    let proc = null;
    try {
      proc = cp.spawn(
        lspSpec.file,
        lspSpec.args,
        Object.assign({ cwd: isolatedWorkDir, env, stdio: ['pipe', 'pipe', 'pipe'] }, lspSpec.options)
      );

      let stderrText = '';
      proc.stderr.on('data', (d) => {
        stderrText += d.toString('utf8');
      });

      const nextMsg = createLspReader(proc);
      const samplePath = path.join(isolatedWorkDir, 'app.era');
      const sampleUri = 'file:///' + samplePath.replace(/\\/g, '/').replace(/^\/+/, '');
      const validCode = [
        'use era.data.json',
        'function main {',
        '    JsonValue node = Json.parse("{}");',
        '    print node;',
        '}',
        ''
      ].join('\n');

      sendLsp(proc, { jsonrpc: '2.0', id: 1, method: 'initialize', params: { processId: process.pid, rootUri: null, capabilities: {} } });
      const initResp = await nextMsg(45000);
      assert.strictEqual(initResp.id, 1);
      assert.strictEqual(initResp.result.serverInfo.name, 'era-lsp');
      assert.strictEqual(initResp.result.capabilities.definitionProvider, true);

      sendLsp(proc, { jsonrpc: '2.0', method: 'initialized', params: {} });
      sendLsp(proc, {
        jsonrpc: '2.0',
        method: 'textDocument/didOpen',
        params: { textDocument: { uri: sampleUri, languageId: 'era', version: 1, text: validCode } }
      });

      const diag1 = await nextMsg(15000);
      assert.strictEqual(diag1.method, 'textDocument/publishDiagnostics');
      assert.strictEqual(diag1.params.diagnostics.length, 0, 'Expected 0 diagnostics, got: ' + JSON.stringify(diag1.params.diagnostics));

      sendLsp(proc, {
        jsonrpc: '2.0',
        id: 2,
        method: 'textDocument/documentSymbol',
        params: { textDocument: { uri: sampleUri } }
      });
      const symResp = await nextMsg(15000);
      assert.strictEqual(symResp.id, 2);
      assert.ok(symResp.result.length >= 1, 'Expected at least 1 symbol');
      assert.ok(symResp.result.some((s) => s.name.indexOf('main') === 0), 'Expected main symbol in outline');

      sendLsp(proc, {
        jsonrpc: '2.0',
        id: 3,
        method: 'textDocument/definition',
        params: { textDocument: { uri: sampleUri }, position: { line: 2, character: 6 } }
      });
      const defResp = await nextMsg(15000);
      assert.strictEqual(defResp.id, 3);
      assert.ok(defResp.result && defResp.result.uri, 'Expected definition result for JsonValue');
      assert.ok(defResp.result.uri.toLowerCase().endsWith('/edk/modules/era.data/json.era'), 'Definition must point into packaged EDK: ' + defResp.result.uri);

      sendLsp(proc, {
        jsonrpc: '2.0',
        id: 4,
        method: 'textDocument/completion',
        params: { textDocument: { uri: sampleUri } }
      });
      const compResp = await nextMsg(15000);
      assert.strictEqual(compResp.id, 4);
      assert.ok(compResp.result.some((item) => item.label === 'function'));
      assert.ok(compResp.result.some((item) => item.label === 'JsonValue'));

      sendLsp(proc, {
        jsonrpc: '2.0',
        method: 'textDocument/didChange',
        params: {
          textDocument: { uri: sampleUri, version: 2 },
          contentChanges: [{ text: 'function main {\n    print missingVar;\n}\n' }]
        }
      });
      const diag2 = await nextMsg(15000);
      assert.strictEqual(diag2.method, 'textDocument/publishDiagnostics');
      assert.strictEqual(diag2.params.diagnostics.length, 1);

      sendLsp(proc, { jsonrpc: '2.0', id: 5, method: 'shutdown', params: null });
      const shutResp = await nextMsg(15000);
      assert.strictEqual(shutResp.id, 5);
      sendLsp(proc, { jsonrpc: '2.0', method: 'exit', params: null });

      const exitCode = await new Promise((resolve) => proc.on('exit', resolve));
      assert.strictEqual(exitCode, 0, 'LSP exit code should be 0. stderr: ' + stderrText);
      console.log('Packaged EDK LSP smoke test passed (version, init, diagnostics, symbols, EDK definition, completion, shutdown).');
    } finally {
      if (proc && !proc.killed) {
        try { proc.kill(); } catch (_) {}
      }
    }
  } finally {
    try {
      fs.rmSync(isolatedWorkDir, { recursive: true, force: true, maxRetries: 5, retryDelay: 100 });
    } catch (_) {}
  }
}

main().catch((err) => {
  console.error(err);
  process.exit(1);
});
