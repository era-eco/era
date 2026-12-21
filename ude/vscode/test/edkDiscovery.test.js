'use strict';

const assert = require('assert');
const cp = require('child_process');
const fs = require('fs');
const os = require('os');
const path = require('path');
const {
  EDK_DOWNLOAD_URL,
  resolveEdkTool,
  buildSpawnSpec,
  buildToolEnv
} = require('../edkDiscovery');

function makeFakeFs(files, dirs) {
  const fileSet = new Set(files.map((f) => f.toLowerCase()));
  const dirSet = new Set((dirs || []).map((d) => d.toLowerCase()));
  return {
    statSync(p) {
      const key = p.toLowerCase();
      if (fileSet.has(key)) {
        return { isFile: () => true, isDirectory: () => false };
      }
      if (dirSet.has(key)) {
        return { isFile: () => false, isDirectory: () => true };
      }
      const err = new Error('ENOENT: ' + p);
      err.code = 'ENOENT';
      throw err;
    }
  };
}

function testPrecedenceWindows() {
  const fakeFs = makeFakeFs(
    [
      'C:\\CustomEdk\\bin\\era-lsp.cmd',
      'C:\\CustomEdk\\edk\\edk-release.json',
      'C:\\EnvEdk\\bin\\era-lsp.cmd',
      'C:\\EnvEdk\\edk\\edk-release.json',
      'C:\\PathEdk\\bin\\era-lsp.cmd',
      'C:\\PathEdk\\edk\\edk-release.json'
    ],
    [
      'C:\\CustomEdk\\edk\\modules',
      'C:\\CustomEdk\\stdlib',
      'C:\\EnvEdk\\edk\\modules',
      'C:\\PathEdk\\edk\\modules'
    ]
  );

  // 1. era.edkPath wins over ERA_EDK_DIR and PATH
  const r1 = resolveEdkTool('era-lsp', {
    edkPathSetting: 'C:\\CustomEdk',
    env: { ERA_EDK_DIR: 'C:\\EnvEdk\\edk', PATH: 'C:\\PathEdk\\bin' },
    platform: 'win32',
    fs: fakeFs
  });
  assert.ok(r1);
  assert.strictEqual(r1.source, 'era.edkPath');
  assert.strictEqual(r1.command, 'C:\\CustomEdk\\bin\\era-lsp.cmd');
  assert.strictEqual(r1.edkRoot, 'C:\\CustomEdk');
  assert.strictEqual(r1.edkDir, 'C:\\CustomEdk\\edk');
  assert.strictEqual(r1.stdlibDir, 'C:\\CustomEdk\\stdlib');

  // 2. ERA_EDK_DIR pointing at edk/ subdir resolves sibling bin/era-lsp.cmd
  const r2 = resolveEdkTool('era-lsp', {
    edkPathSetting: '',
    env: { ERA_EDK_DIR: 'C:\\EnvEdk\\edk', PATH: 'C:\\PathEdk\\bin' },
    platform: 'win32',
    fs: fakeFs
  });
  assert.ok(r2);
  assert.strictEqual(r2.source, 'ERA_EDK_DIR');
  assert.strictEqual(r2.command, 'C:\\EnvEdk\\bin\\era-lsp.cmd');
  assert.strictEqual(r2.edkRoot, 'C:\\EnvEdk');

  // 3. PATH fallback works when setting and ERA_EDK_DIR are empty
  const r3 = resolveEdkTool('era-lsp', {
    edkPathSetting: '',
    env: { PATH: 'C:\\Other;C:\\PathEdk\\bin' },
    platform: 'win32',
    fs: fakeFs
  });
  assert.ok(r3);
  assert.strictEqual(r3.source, 'PATH');
  assert.strictEqual(r3.command, 'C:\\PathEdk\\bin\\era-lsp.cmd');

  // 4. Returns null when nothing matches (never falls back to repo ude/era-lsp.ps1)
  const r4 = resolveEdkTool('era-lsp', {
    edkPathSetting: 'C:\\Missing',
    env: { ERA_EDK_DIR: 'C:\\AlsoMissing', PATH: 'C:\\NoToolsHere' },
    platform: 'win32',
    fs: fakeFs
  });
  assert.strictEqual(r4, null);
}

function testPosixDiscovery() {
  const fakeFs = makeFakeFs(
    [
      '/opt/era/bin/era-lsp',
      '/opt/era/edk/edk-release.json'
    ],
    ['/opt/era/edk/modules', '/opt/era/stdlib']
  );

  const fromEdkSubdir = resolveEdkTool('era-lsp', {
    edkPathSetting: '',
    env: { ERA_EDK_DIR: '/opt/era/edk', PATH: '/usr/bin' },
    platform: 'linux',
    fs: fakeFs
  });
  assert.ok(fromEdkSubdir);
  assert.strictEqual(fromEdkSubdir.source, 'ERA_EDK_DIR');
  assert.strictEqual(fromEdkSubdir.command, '/opt/era/bin/era-lsp');
  assert.strictEqual(fromEdkSubdir.edkDir, '/opt/era/edk');

  const fromHome = resolveEdkTool('era-lsp', {
    edkPathSetting: '~/era',
    env: { PATH: '' },
    platform: 'darwin',
    homeDir: '/opt',
    fs: fakeFs
  });
  assert.ok(fromHome);
  assert.strictEqual(fromHome.source, 'era.edkPath');
  assert.strictEqual(fromHome.command, '/opt/era/bin/era-lsp');
}

function testSpawnSpecAndEnv() {
  const winCmd = buildSpawnSpec('C:\\Program Files\\Era Edk\\bin\\era-lsp.cmd', ['--version'], {
    platform: 'win32',
    env: { ComSpec: 'C:\\Windows\\System32\\cmd.exe' }
  });
  assert.strictEqual(winCmd.file, 'C:\\Windows\\System32\\cmd.exe');
  assert.strictEqual(winCmd.options.windowsVerbatimArguments, true);
  assert.deepStrictEqual(winCmd.args, ['/d', '/s', '/c', '""C:\\Program Files\\Era Edk\\bin\\era-lsp.cmd" "--version""']);

  const posixSpec = buildSpawnSpec('/opt/era/bin/era-lsp', ['--stdio'], { platform: 'linux' });
  assert.strictEqual(posixSpec.file, '/opt/era/bin/era-lsp');
  assert.deepStrictEqual(posixSpec.args, ['--stdio']);

  const env = buildToolEnv({ PATH: '/usr/bin' }, { edkDir: '/opt/era/edk', stdlibDir: '/opt/era/stdlib' });
  assert.strictEqual(env.ERA_EDK_DIR, '/opt/era/edk');
  assert.strictEqual(env.ERA_STDLIB_DIR, '/opt/era/stdlib');

  assert.strictEqual(EDK_DOWNLOAD_URL, 'https://github.com/era-eco/era/releases/latest');
}

function testWindowsCmdWithSpaces() {
  if (process.platform !== 'win32') {
    return;
  }
  const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), 'era space test '));
  try {
    const cmdFile = path.join(tmpDir, 'echo tool.cmd');
    fs.writeFileSync(cmdFile, '@echo off\r\necho ARG=%~1\r\n', 'utf8');
    const spec = buildSpawnSpec(cmdFile, ['hello world'], { platform: 'win32', env: process.env });
    const res = cp.spawnSync(spec.file, spec.args, Object.assign({ encoding: 'utf8' }, spec.options));
    assert.strictEqual(res.status, 0, 'cmd exit code: ' + res.stderr);
    assert.strictEqual(res.stdout.trim(), 'ARG=hello world');
  } finally {
    fs.rmSync(tmpDir, { recursive: true, force: true });
  }
}

testPrecedenceWindows();
testPosixDiscovery();
testSpawnSpecAndEnv();
testWindowsCmdWithSpaces();
console.log('edkDiscovery tests passed (4/4).');
