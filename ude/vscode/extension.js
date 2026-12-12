'use strict';

const cp = require('child_process');
const fs = require('fs');
const path = require('path');
const vscode = require('vscode');

let lspProcess = null;
let readBuffer = Buffer.alloc(0);
let nextRequestId = 1;
const pendingRequests = new Map();
let diagnosticCollection = null;
let outputChannel = null;

function findRepoRoot(filePath) {
  const candidates = [];
  if (filePath) {
    let cur = path.dirname(filePath);
    while (cur && cur !== path.dirname(cur)) {
      candidates.push(cur);
      cur = path.dirname(cur);
    }
  }
  if (vscode.workspace.workspaceFolders && vscode.workspace.workspaceFolders.length > 0) {
    candidates.push(vscode.workspace.workspaceFolders[0].uri.fsPath);
  }
  candidates.push(path.resolve(__dirname, '..', '..'));

  for (const dir of candidates) {
    if (fs.existsSync(path.join(dir, 'ude', 'era-lsp.ps1'))) {
      return dir;
    }
  }
  return path.resolve(__dirname, '..', '..');
}

function sendLspMessage(obj) {
  if (!lspProcess || lspProcess.killed) {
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

async function ensureLspStarted(repoRoot) {
  if (lspProcess && !lspProcess.killed) {
    return;
  }
  const scriptPath = path.join(repoRoot, 'ude', 'era-lsp.ps1');
  lspProcess = cp.spawn('powershell.exe', ['-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', scriptPath], {
    cwd: repoRoot
  });
  lspProcess.stdout.on('data', handleLspChunk);
  lspProcess.stderr.on('data', (d) => {
    if (outputChannel) outputChannel.append(d.toString('utf8'));
  });
  lspProcess.on('exit', () => {
    lspProcess = null;
    for (const waiter of pendingRequests.values()) {
      waiter.reject(new Error('ERA language server exited'));
    }
    pendingRequests.clear();
  });

  await sendRequest('initialize', { processId: process.pid, rootUri: null, capabilities: {} });
  sendNotification('initialized', {});
}

function runEraCommand(scriptRel, targetFile) {
  const repoRoot = findRepoRoot(targetFile);
  const fullScript = path.join(repoRoot, scriptRel);
  outputChannel.show(true);
  outputChannel.appendLine('> ' + scriptRel + ' ' + targetFile);

  const proc = cp.spawn('powershell.exe', ['-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', fullScript, targetFile], {
    cwd: repoRoot
  });
  proc.stdout.on('data', (d) => outputChannel.append(d.toString('utf8')));
  proc.stderr.on('data', (d) => outputChannel.append(d.toString('utf8')));
  proc.on('close', (code) => {
    outputChannel.appendLine('[exit ' + code + ']');
  });
}

async function syncDocument(doc) {
  if (!doc || doc.languageId !== 'era') {
    return;
  }
  const repoRoot = findRepoRoot(doc.uri.fsPath);
  await ensureLspStarted(repoRoot);
  sendNotification('textDocument/didOpen', {
    textDocument: {
      uri: doc.uri.toString(),
      languageId: 'era',
      version: doc.version,
      text: doc.getText()
    }
  });
}

function activate(context) {
  outputChannel = vscode.window.createOutputChannel('ERA Toolchain');
  diagnosticCollection = vscode.languages.createDiagnosticCollection('era');
  context.subscriptions.push(outputChannel, diagnosticCollection);

  context.subscriptions.push(
    vscode.workspace.onDidOpenTextDocument((doc) => {
      syncDocument(doc).catch(() => {});
    }),
    vscode.workspace.onDidChangeTextDocument((ev) => {
      const doc = ev.document;
      if (!doc || doc.languageId !== 'era') return;
      ensureLspStarted(findRepoRoot(doc.uri.fsPath))
        .then(() => {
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
      }
    }),
    vscode.languages.registerDocumentSymbolProvider('era', {
      async provideDocumentSymbols(doc) {
        await ensureLspStarted(findRepoRoot(doc.uri.fsPath));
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
    vscode.commands.registerCommand('era.compile', async () => {
      const editor = vscode.window.activeTextEditor;
      if (!editor) return;
      if (editor.document.isDirty) await editor.document.save();
      runEraCommand(path.join('compiler', 'm1', 'erac.ps1'), editor.document.uri.fsPath);
    }),
    vscode.commands.registerCommand('era.run', async () => {
      const editor = vscode.window.activeTextEditor;
      if (!editor) return;
      if (editor.document.isDirty) await editor.document.save();
      const erabPath = editor.document.uri.fsPath.replace(/\.era$/i, '.erab');
      const repoRoot = findRepoRoot(editor.document.uri.fsPath);
      const eracScript = path.join(repoRoot, 'compiler', 'm1', 'erac.ps1');
      outputChannel.show(true);
      const compile = cp.spawn('powershell.exe', ['-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', eracScript, editor.document.uri.fsPath, '-o', erabPath], { cwd: repoRoot });
      compile.stderr.on('data', (d) => outputChannel.append(d.toString('utf8')));
      compile.on('close', (code) => {
        if (code === 0) {
          runEraCommand(path.join('compiler', 'm1', 'era.ps1'), erabPath);
        } else {
          outputChannel.appendLine('[erac failed with exit ' + code + ']');
        }
      });
    }),
    vscode.commands.registerCommand('era.openUde', () => {
      const repoRoot = findRepoRoot('');
      const udeScript = path.join(repoRoot, 'ude', 'ude.ps1');
      cp.spawn('powershell.exe', ['-Sta', '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', udeScript, repoRoot], {
        cwd: repoRoot,
        detached: true,
        stdio: 'ignore'
      }).unref();
    })
  );

  for (const doc of vscode.workspace.textDocuments) {
    syncDocument(doc).catch(() => {});
  }
}

function deactivate() {
  if (lspProcess && !lspProcess.killed) {
    sendNotification('exit', {});
    lspProcess.kill();
    lspProcess = null;
  }
}

module.exports = { activate, deactivate };
