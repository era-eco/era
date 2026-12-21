'use strict';

const cp = require('child_process');
const path = require('path');
const vscode = require('vscode');
const {
  EDK_DOWNLOAD_URL,
  resolveEdkTool,
  buildSpawnSpec,
  buildToolEnv
} = require('./edkDiscovery');

let lspProcess = null;
let lspStartPromise = null;
let readBuffer = Buffer.alloc(0);
let nextRequestId = 1;
const pendingRequests = new Map();
let diagnosticCollection = null;
let outputChannel = null;
let missingEdkNotified = false;

function getConfiguredEdkPath() {
  return vscode.workspace.getConfiguration('era').get('edkPath', '');
}

function resolveWorkspaceCwd(targetFile, fallbackDir) {
  if (targetFile) {
    return path.dirname(targetFile);
  }
  if (vscode.workspace.workspaceFolders && vscode.workspace.workspaceFolders.length > 0) {
    return vscode.workspace.workspaceFolders[0].uri.fsPath;
  }
  return fallbackDir || process.cwd();
}

function promptMissingEdk(toolName, forceNotify) {
  const message =
    `Could not find ERA tool "${toolName}". Install the ERA Development Kit (EDK), then configure "era.edkPath", set ERA_EDK_DIR, or add the EDK bin directory to PATH.`;

  if (outputChannel) {
    outputChannel.appendLine('[ERA] ' + message);
    outputChannel.appendLine('[ERA] Download the ERA EDK from: ' + EDK_DOWNLOAD_URL);
  }

  if (missingEdkNotified && !forceNotify) {
    return;
  }
  missingEdkNotified = true;

  vscode.window
    .showErrorMessage(message, 'Download ERA EDK', 'Open Settings')
    .then((selection) => {
      if (selection === 'Download ERA EDK') {
        vscode.env.openExternal(vscode.Uri.parse(EDK_DOWNLOAD_URL));
      } else if (selection === 'Open Settings') {
        vscode.commands.executeCommand('workbench.action.openSettings', 'era.edkPath');
      }
    });
}

function findToolOrNotify(toolName, forceNotify) {
  const resolved = resolveEdkTool(toolName, {
    edkPathSetting: getConfiguredEdkPath(),
    env: process.env,
    platform: process.platform
  });
  if (!resolved) {
    promptMissingEdk(toolName, forceNotify);
    return null;
  }
  missingEdkNotified = false;
  return resolved;
}

function sendLspMessage(obj) {
  if (!lspProcess || lspProcess.killed || !lspProcess.stdin || lspProcess.stdin.destroyed) {
    return;
  }
  const body = Buffer.from(JSON.stringify(obj), 'utf8');
  const header = Buffer.from('Content-Length: ' + body.length + '\r\n\r\n', 'ascii');
  lspProcess.stdin.write(Buffer.concat([header, body]));
}

function sendRequest(method, params) {
  const id = nextRequestId++;
  return new Promise((resolve, reject) => {
    pendingRequests.set(id, { resolve, reject });
    sendLspMessage({ jsonrpc: '2.0', id, method, params });
  });
}

function sendNotification(method, params) {
  sendLspMessage({ jsonrpc: '2.0', method, params });
}

function rejectAllPending(err) {
  for (const waiter of pendingRequests.values()) {
    waiter.reject(err);
  }
  pendingRequests.clear();
}

function handleLspChunk(chunk) {
  readBuffer = Buffer.concat([readBuffer, chunk]);
  while (true) {
    const headerEnd = readBuffer.indexOf('\r\n\r\n');
    if (headerEnd === -1) {
      return;
    }
    const headerText = readBuffer.slice(0, headerEnd).toString('ascii');
    const match = /Content-Length:\s*(\d+)/i.exec(headerText);
    if (!match) {
      readBuffer = readBuffer.slice(headerEnd + 4);
      continue;
    }
    const contentLen = parseInt(match[1], 10);
    const totalLen = headerEnd + 4 + contentLen;
    if (readBuffer.length < totalLen) {
      return;
    }

    const payload = readBuffer.slice(headerEnd + 4, totalLen).toString('utf8');
    readBuffer = readBuffer.slice(totalLen);

    let msg;
    try {
      msg = JSON.parse(payload);
    } catch (_) {
      continue;
    }

    if (typeof msg.id !== 'undefined' && pendingRequests.has(msg.id)) {
      const waiter = pendingRequests.get(msg.id);
      pendingRequests.delete(msg.id);
      if (msg.error) {
        waiter.reject(new Error(msg.error.message || 'LSP error'));
      } else {
        waiter.resolve(msg.result);
      }
    } else if (msg.method === 'textDocument/publishDiagnostics' && msg.params && diagnosticCollection) {
      const uri = vscode.Uri.parse(msg.params.uri);
      const diags = (msg.params.diagnostics || []).map((d) => {
        const start = new vscode.Position(d.range.start.line, d.range.start.character);
        const end = new vscode.Position(d.range.end.line, d.range.end.character);
        const item = new vscode.Diagnostic(new vscode.Range(start, end), d.message, vscode.DiagnosticSeverity.Error);
        item.source = d.source || 'erac';
        return item;
      });
      diagnosticCollection.set(uri, diags);
    }
  }
}

function stopLsp() {
  lspStartPromise = null;
  readBuffer = Buffer.alloc(0);
  if (lspProcess && !lspProcess.killed) {
    try {
      sendNotification('exit', {});
    } catch (_) {
      // Ignore write errors during shutdown.
    }
    try {
      lspProcess.kill();
    } catch (_) {
      // Ignore kill errors if process already exited.
    }
  }
  lspProcess = null;
  rejectAllPending(new Error('ERA language server stopped'));
}

async function ensureLspStarted(docPath) {
  if (lspProcess && !lspProcess.killed) {
    return true;
  }
  if (lspStartPromise) {
    return lspStartPromise;
  }

  const resolved = findToolOrNotify('era-lsp', false);
  if (!resolved) {
    return false;
  }

  lspStartPromise = (async () => {
    readBuffer = Buffer.alloc(0);
    const cwd = resolveWorkspaceCwd(docPath, resolved.edkRoot);
    const env = buildToolEnv(process.env, resolved);
    const spec = buildSpawnSpec(resolved.command, [], { platform: process.platform, env: env });

    if (outputChannel) {
      outputChannel.appendLine(`[ERA] Starting language server (${resolved.source}): ${resolved.command}`);
    }

    const proc = cp.spawn(
      spec.file,
      spec.args,
      Object.assign({ cwd: cwd, env: env, stdio: ['pipe', 'pipe', 'pipe'] }, spec.options)
    );
    lspProcess = proc;

    proc.stdout.on('data', handleLspChunk);
    proc.stderr.on('data', (d) => {
      if (outputChannel) outputChannel.append(d.toString('utf8'));
    });
    proc.on('error', (err) => {
      if (outputChannel) {
        outputChannel.appendLine('[ERA] Failed to launch language server: ' + err.message);
      }
      if (lspProcess === proc) {
        lspProcess = null;
      }
      rejectAllPending(err);
    });
    proc.on('exit', (code) => {
      if (lspProcess === proc) {
        lspProcess = null;
      }
      if (outputChannel && code !== 0 && code !== null) {
        outputChannel.appendLine('[ERA] Language server exited with code ' + code);
      }
      rejectAllPending(new Error('ERA language server exited'));
    });

    const rootUri =
      vscode.workspace.workspaceFolders && vscode.workspace.workspaceFolders.length > 0
        ? vscode.workspace.workspaceFolders[0].uri.toString()
        : null;

    await sendRequest('initialize', { processId: process.pid, rootUri: rootUri, capabilities: {} });
    sendNotification('initialized', {});
    return true;
  })()
    .catch((err) => {
      stopLsp();
      throw err;
    })
    .finally(() => {
      lspStartPromise = null;
    });

  return lspStartPromise;
}

function spawnEdkTool(toolName, args, cwd, forceNotify) {
  const resolved = findToolOrNotify(toolName, forceNotify);
  if (!resolved) {
    return null;
  }
  const env = buildToolEnv(process.env, resolved);
  const spec = buildSpawnSpec(resolved.command, args, { platform: process.platform, env: env });
  const proc = cp.spawn(
    spec.file,
    spec.args,
    Object.assign({ cwd: cwd || resolved.edkRoot, env: env }, spec.options)
  );
  return { proc, resolved };
}

function runEraCommand(toolName, args, targetFile) {
  const cwd = resolveWorkspaceCwd(targetFile);
  const launched = spawnEdkTool(toolName, args, cwd, true);
  if (!launched) {
    return;
  }

  outputChannel.show(true);
  outputChannel.appendLine('> ' + launched.resolved.command + ' ' + args.join(' '));

  launched.proc.stdout.on('data', (d) => outputChannel.append(d.toString('utf8')));
  launched.proc.stderr.on('data', (d) => outputChannel.append(d.toString('utf8')));
  launched.proc.on('error', (err) => {
    outputChannel.appendLine('[error: ' + err.message + ']');
  });
  launched.proc.on('close', (code) => {
    outputChannel.appendLine('[exit ' + code + ']');
  });
}

async function syncDocument(doc) {
  if (!doc || doc.languageId !== 'era') {
    return;
  }
  const started = await ensureLspStarted(doc.uri.fsPath);
  if (!started) {
    return;
  }
  sendNotification('textDocument/didOpen', {
    textDocument: {
      uri: doc.uri.toString(),
      languageId: 'era',
      version: doc.version,
      text: doc.getText()
    }
  });
}

function mapCompletionKind(lspKind) {
  switch (lspKind) {
    case 7:
      return vscode.CompletionItemKind.Class;
    case 14:
      return vscode.CompletionItemKind.Keyword;
    default:
      return vscode.CompletionItemKind.Text;
  }
}

function activate(context) {
  outputChannel = vscode.window.createOutputChannel('ERA Toolchain');
  diagnosticCollection = vscode.languages.createDiagnosticCollection('era');
  context.subscriptions.push(outputChannel, diagnosticCollection);

  context.subscriptions.push(
    vscode.workspace.onDidChangeConfiguration((ev) => {
      if (ev.affectsConfiguration('era.edkPath')) {
        missingEdkNotified = false;
        stopLsp();
        for (const doc of vscode.workspace.textDocuments) {
          syncDocument(doc).catch(() => {});
        }
      }
    }),
    vscode.workspace.onDidOpenTextDocument((doc) => {
      syncDocument(doc).catch(() => {});
    }),
    vscode.workspace.onDidChangeTextDocument((ev) => {
      const doc = ev.document;
      if (!doc || doc.languageId !== 'era') return;
      ensureLspStarted(doc.uri.fsPath)
        .then((started) => {
          if (!started) return;
          sendNotification('textDocument/didChange', {
            textDocument: { uri: doc.uri.toString(), version: doc.version },
            contentChanges: [{ text: doc.getText() }]
          });
        })
        .catch(() => {});
    }),
    vscode.workspace.onDidCloseTextDocument((doc) => {
      if (doc && doc.languageId === 'era') {
        diagnosticCollection.delete(doc.uri);
        if (lspProcess && !lspProcess.killed) {
          sendNotification('textDocument/didClose', {
            textDocument: { uri: doc.uri.toString() }
          });
        }
      }
    }),
    vscode.languages.registerDocumentSymbolProvider('era', {
      async provideDocumentSymbols(doc) {
        const started = await ensureLspStarted(doc.uri.fsPath);
        if (!started) return [];
        const res = await sendRequest('textDocument/documentSymbol', {
          textDocument: { uri: doc.uri.toString() }
        });
        return (res || []).map((sym) => {
          const r = sym.location.range;
          const range = new vscode.Range(
            new vscode.Position(r.start.line, r.start.character),
            new vscode.Position(r.end.line, r.end.character)
          );
          return new vscode.SymbolInformation(sym.name, vscode.SymbolKind.Function, '', new vscode.Location(doc.uri, range));
        });
      }
    }),
    vscode.languages.registerDefinitionProvider('era', {
      async provideDefinition(doc, position) {
        const started = await ensureLspStarted(doc.uri.fsPath);
        if (!started) return null;
        const res = await sendRequest('textDocument/definition', {
          textDocument: { uri: doc.uri.toString() },
          position: { line: position.line, character: position.character }
        });
        if (!res || !res.uri || !res.range) {
          return null;
        }
        const range = new vscode.Range(
          new vscode.Position(res.range.start.line, res.range.start.character),
          new vscode.Position(res.range.end.line, res.range.end.character)
        );
        return new vscode.Location(vscode.Uri.parse(res.uri), range);
      }
    }),
    vscode.languages.registerCompletionItemProvider('era', {
      async provideCompletionItems(doc) {
        const started = await ensureLspStarted(doc.uri.fsPath);
        if (!started) return [];
        const res = await sendRequest('textDocument/completion', {
          textDocument: { uri: doc.uri.toString() }
        });
        return (res || []).map((entry) => new vscode.CompletionItem(entry.label, mapCompletionKind(entry.kind)));
      }
    }),
    vscode.commands.registerCommand('era.compile', async () => {
      const editor = vscode.window.activeTextEditor;
      if (!editor) return;
      if (editor.document.isDirty) await editor.document.save();
      runEraCommand('erac', [editor.document.uri.fsPath], editor.document.uri.fsPath);
    }),
    vscode.commands.registerCommand('era.run', async () => {
      const editor = vscode.window.activeTextEditor;
      if (!editor) return;
      if (editor.document.isDirty) await editor.document.save();
      const sourcePath = editor.document.uri.fsPath;
      const erabPath = /\.era$/i.test(sourcePath) ? sourcePath.replace(/\.era$/i, '.erab') : sourcePath + '.erab';
      const cwd = resolveWorkspaceCwd(sourcePath);
      const compileLaunch = spawnEdkTool('erac', [sourcePath, '-o', erabPath], cwd, true);
      if (!compileLaunch) {
        return;
      }
      outputChannel.show(true);
      outputChannel.appendLine('> ' + compileLaunch.resolved.command + ' ' + sourcePath + ' -o ' + erabPath);
      compileLaunch.proc.stdout.on('data', (d) => outputChannel.append(d.toString('utf8')));
      compileLaunch.proc.stderr.on('data', (d) => outputChannel.append(d.toString('utf8')));
      compileLaunch.proc.on('error', (err) => {
        outputChannel.appendLine('[erac error: ' + err.message + ']');
      });
      compileLaunch.proc.on('close', (code) => {
        if (code === 0) {
          runEraCommand('era', [erabPath], sourcePath);
        } else {
          outputChannel.appendLine('[erac failed with exit ' + code + ']');
        }
      });
    }),
    vscode.commands.registerCommand('era.openUde', () => {
      if (process.platform !== 'win32') {
        vscode.window.showInformationMessage('ERA Local Desktop UDE (WPF) is currently available on Windows.');
        return;
      }
      const workspaceRoot = resolveWorkspaceCwd('');
      const resolved = findToolOrNotify('ude', true);
      if (!resolved) {
        return;
      }
      const env = buildToolEnv(process.env, resolved);
      const spec = buildSpawnSpec(resolved.command, [workspaceRoot], { platform: process.platform, env: env });
      cp.spawn(
        spec.file,
        spec.args,
        Object.assign({ cwd: workspaceRoot, env: env, detached: true, stdio: 'ignore' }, spec.options)
      ).unref();
    })
  );

  for (const doc of vscode.workspace.textDocuments) {
    syncDocument(doc).catch(() => {});
  }
}

function deactivate() {
  stopLsp();
}

module.exports = { activate, deactivate };
