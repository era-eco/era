'use strict';

const fs = require('fs');
const os = require('os');
const path = require('path');

const EDK_DOWNLOAD_URL = 'https://github.com/era-eco/era/releases/latest';

function getPathModule(platform) {
  return platform === 'win32' ? path.win32 : path.posix;
}

function normalizeCandidatePath(rawPath, homeDir) {
  if (typeof rawPath !== 'string') {
    return null;
  }
  let trimmed = rawPath.trim();
  if (
    (trimmed.startsWith('"') && trimmed.endsWith('"')) ||
    (trimmed.startsWith("'") && trimmed.endsWith("'"))
  ) {
    trimmed = trimmed.slice(1, -1).trim();
  }
  if (!trimmed) {
    return null;
  }
  if (trimmed === '~' || trimmed.startsWith('~/') || trimmed.startsWith('~\\')) {
    const home = homeDir || os.homedir();
    if (home) {
      trimmed = home + trimmed.slice(1);
    }
  }
  return trimmed;
}

function getToolFileNames(toolName, platform) {
  if (platform === 'win32') {
    return [toolName + '.cmd', toolName + '.exe', toolName + '.bat'];
  }
  return [toolName];
}

function isExistingFile(filePath, fsImpl) {
  try {
    return fsImpl.statSync(filePath).isFile();
  } catch (_) {
    return false;
  }
}

function isExistingDir(dirPath, fsImpl) {
  try {
    return fsImpl.statSync(dirPath).isDirectory();
  } catch (_) {
    return false;
  }
}

function inferEdkLayout(toolPath, platform, fsImpl) {
  const pathMod = getPathModule(platform);
  const parentDir = pathMod.dirname(toolPath);
  const grandParentDir = pathMod.dirname(parentDir);
  const candidates = [parentDir, grandParentDir];

  for (const dir of candidates) {
    const edkDir = pathMod.join(dir, 'edk');
    const stdlibDir = pathMod.join(dir, 'stdlib');
    if (
      isExistingFile(pathMod.join(edkDir, 'edk-release.json'), fsImpl) ||
      isExistingDir(pathMod.join(edkDir, 'modules'), fsImpl)
    ) {
      return {
        edkRoot: dir,
        edkDir: edkDir,
        stdlibDir: isExistingDir(stdlibDir, fsImpl) ? stdlibDir : null
      };
    }
  }

  return {
    edkRoot: parentDir,
    edkDir: null,
    stdlibDir: null
  };
}

function matchesToolFileName(filePath, toolName, platform) {
  const pathMod = getPathModule(platform);
  const base = pathMod.basename(filePath);
  const names = getToolFileNames(toolName, platform);
  if (platform === 'win32') {
    const lower = base.toLowerCase();
    return names.some((n) => n.toLowerCase() === lower);
  }
  return names.includes(base);
}

function findToolInBasePath(basePath, toolName, source, options) {
  const platform = options.platform || process.platform;
  const fsImpl = options.fs || fs;
  const pathMod = getPathModule(platform);
  const normalized = normalizeCandidatePath(basePath, options.homeDir);
  if (!normalized) {
    return null;
  }

  let searchBase = normalized;
  if (isExistingFile(normalized, fsImpl)) {
    if (matchesToolFileName(normalized, toolName, platform)) {
      const layout = inferEdkLayout(normalized, platform, fsImpl);
      return Object.assign({ command: normalized, source: source }, layout);
    }
    searchBase = pathMod.dirname(normalized);
  }

  const parentDir = pathMod.dirname(searchBase);
  const candidateDirs = [];
  const pushUnique = (dir) => {
    if (dir && !candidateDirs.includes(dir)) {
      candidateDirs.push(dir);
    }
  };

  pushUnique(pathMod.join(searchBase, 'bin'));
  pushUnique(searchBase);
  if (parentDir && parentDir !== searchBase) {
    pushUnique(pathMod.join(parentDir, 'bin'));
    pushUnique(parentDir);
  }

  const fileNames = getToolFileNames(toolName, platform);
  for (const dir of candidateDirs) {
    for (const fileName of fileNames) {
      const candidate = pathMod.join(dir, fileName);
      if (isExistingFile(candidate, fsImpl)) {
        const layout = inferEdkLayout(candidate, platform, fsImpl);
        return Object.assign({ command: candidate, source: source }, layout);
      }
    }
  }

  return null;
}

function findToolInPathEnv(pathEnv, toolName, options) {
  if (typeof pathEnv !== 'string' || !pathEnv.trim()) {
    return null;
  }
  const platform = options.platform || process.platform;
  const fsImpl = options.fs || fs;
  const pathMod = getPathModule(platform);
  const delimiter = platform === 'win32' ? ';' : ':';
  const fileNames = getToolFileNames(toolName, platform);

  const entries = pathEnv.split(delimiter);
  for (const rawEntry of entries) {
    const dir = normalizeCandidatePath(rawEntry, options.homeDir);
    if (!dir) {
      continue;
    }
    for (const fileName of fileNames) {
      const candidate = pathMod.join(dir, fileName);
      if (isExistingFile(candidate, fsImpl)) {
        const layout = inferEdkLayout(candidate, platform, fsImpl);
        return Object.assign({ command: candidate, source: 'PATH' }, layout);
      }
    }
  }
  return null;
}

function resolveEdkTool(toolName, options) {
  const opts = options || {};
  const env = opts.env || process.env;
  const platform = opts.platform || process.platform;
  const fsImpl = opts.fs || fs;
  const resolveOpts = { platform: platform, fs: fsImpl, homeDir: opts.homeDir };

  if (opts.edkPathSetting) {
    const fromSetting = findToolInBasePath(opts.edkPathSetting, toolName, 'era.edkPath', resolveOpts);
    if (fromSetting) {
      return fromSetting;
    }
  }

  const envEdkDir = env.ERA_EDK_DIR;
  if (envEdkDir) {
    const fromEnv = findToolInBasePath(envEdkDir, toolName, 'ERA_EDK_DIR', resolveOpts);
    if (fromEnv) {
      return fromEnv;
    }
  }

  const pathEnv = env.PATH || env.Path || env.path || '';
  return findToolInPathEnv(pathEnv, toolName, resolveOpts);
}

function quoteCmdArg(value) {
  const str = String(value);
  return '"' + str.replace(/"/g, '""') + '"';
}

function buildSpawnSpec(toolPath, args, options) {
  const opts = options || {};
  const platform = opts.platform || process.platform;
  const env = opts.env || process.env;
  const safeArgs = Array.isArray(args) ? args : [];

  if (platform === 'win32' && /\.(cmd|bat)$/i.test(toolPath)) {
    const comSpec = env.ComSpec || env.COMSPEC || 'cmd.exe';
    const cmdParts = [quoteCmdArg(toolPath)].concat(safeArgs.map(quoteCmdArg));
    return {
      file: comSpec,
      args: ['/d', '/s', '/c', '"' + cmdParts.join(' ') + '"'],
      options: {
        windowsVerbatimArguments: true,
        windowsHide: true
      }
    };
  }

  return {
    file: toolPath,
    args: safeArgs,
    options: {
      windowsHide: true
    }
  };
}

function buildToolEnv(baseEnv, resolved) {
  const env = Object.assign({}, baseEnv || process.env);
  if (resolved) {
    if (resolved.edkDir && !env.ERA_EDK_DIR) {
      env.ERA_EDK_DIR = resolved.edkDir;
    }
    if (resolved.stdlibDir && !env.ERA_STDLIB_DIR) {
      env.ERA_STDLIB_DIR = resolved.stdlibDir;
    }
  }
  return env;
}

module.exports = {
  EDK_DOWNLOAD_URL,
  normalizeCandidatePath,
  getToolFileNames,
  findToolInBasePath,
  findToolInPathEnv,
  resolveEdkTool,
  buildSpawnSpec,
  buildToolEnv
};
