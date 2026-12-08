'use strict';

const { spawn } = require('node:child_process');
const { createInterface } = require('node:readline');
const path = require('node:path');

const [entryPoint, clientLabel = 'Local MCP client'] = process.argv.slice(2);
if (!path.isAbsolute(entryPoint || '')) throw new Error('An absolute SSH server path is required.');
const approvalSeconds = ['Claude Code', 'Claude Desktop'].includes(clientLabel) ? 90 : 50;

const upstream = spawn(process.execPath, [entryPoint], {
  cwd: path.dirname(entryPoint),
  env: { ...process.env, SSH_MCP_CLIENT_NAME: clientLabel },
  stdio: ['pipe', 'pipe', 'inherit'],
  windowsHide: true,
});
const requests = createInterface({ input: process.stdin });
const replies = createInterface({ input: upstream.stdout });
const connecting = new Set();
const connections = new Map();
const disconnecting = new Map();
const ordinaryTools = new Set([
  'ssh_connect', 'ssh_list_directory', 'ssh_read_file', 'ssh_read_file_range',
  'ssh_get_file_info', 'ssh_upload_status', 'ssh_disconnect', 'ssh_set_default_private_key',
]);
let approval;
let closing = false;

function send(message) {
  process.stdout.write(`${JSON.stringify(message)}\n`);
}

function decline(id, text) {
  send({ jsonrpc: '2.0', id, result: { isError: true, content: [{ type: 'text', text }] } });
}

function forward(message) {
  if (!closing) upstream.stdin.write(`${JSON.stringify(message)}\n`);
}

function showApproval(message, target) {
  const args = message.params.arguments || {};
  const detail = { client: clientLabel, tool: message.params.name, target };
  for (const key of ['command', 'path', 'uploadId', 'offset', 'totalBytes']) {
    if (typeof args[key] === 'string' || typeof args[key] === 'number') detail[key] = args[key];
  }
  for (const key of ['content', 'oldText', 'newText']) {
    if (typeof args[key] === 'string') detail[`${key}Bytes`] = Buffer.byteLength(args[key]);
  }

  const systemRoot = process.env.SystemRoot || 'C:\\Windows';
  const powershell = path.join(systemRoot, 'System32', 'WindowsPowerShell', 'v1.0', 'powershell.exe');
  const prompt = spawn(powershell, [
    '-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'Bypass', '-STA',
    '-File', path.join(__dirname, 'confirm-ssh-operation.ps1'), '-TimeoutSeconds', String(approvalSeconds),
  ], { stdio: ['pipe', 'ignore', 'inherit'], windowsHide: true });
  const current = { id: message.id, prompt };
  approval = current;

  const timeout = setTimeout(() => {
    prompt.kill();
    finish(3);
  }, (approvalSeconds + 5) * 1000);
  function finish(code) {
    clearTimeout(timeout);
    if (approval !== current) return;
    approval = undefined;
    if (closing) return;
    if (code === 0) {
      forward(message);
    } else if (code === 1) {
      decline(message.id, 'The Windows approval was cancelled. This SSH operation did not run.');
    } else if (code === 3) {
      decline(message.id, 'The Windows approval timed out. This SSH operation did not run. To try again, look for Agent SSH approval on the Windows taskbar and click Allow once while its countdown is active.');
    } else {
      decline(message.id, 'The Windows approval window could not open on the local desktop. This SSH operation did not run.');
    }
  }
  prompt.once('error', () => finish(2));
  prompt.once('exit', finish);
  prompt.stdin.on('error', () => {});
  prompt.stdin.end(Buffer.from(JSON.stringify(detail), 'utf8').toString('base64'));
}

requests.on('line', (line) => {
  let message;
  try { message = JSON.parse(line); } catch { return; }
  if (!message || Array.isArray(message)) return;
  if (message.method === 'notifications/cancelled' && approval && approval.id === message.params?.requestId) {
    const { prompt } = approval;
    approval = undefined;
    prompt.kill();
    return;
  }
  if (message.method !== 'tools/call') {
    forward(message);
    return;
  }
  if (typeof message.id !== 'number' && typeof message.id !== 'string') return;

  const name = message.params?.name;
  const args = message.params?.arguments || {};
  if (name === 'ssh_connect') connecting.add(message.id);
  if (name === 'ssh_disconnect') disconnecting.set(message.id, args.connectionId);
  if (ordinaryTools.has(name)) {
    forward(message);
    return;
  }

  const target = connections.get(args.connectionId);
  if (!target) {
    decline(message.id, 'Connect to the SSH server in this MCP session and use its active connection ID.');
    return;
  }
  if (name === 'ssh_run') {
    const command = args.command;
    if (typeof command !== 'string' || !command.trim() || command.length > 2500) {
      decline(message.id, 'Provide a nonempty remote command of at most 2500 characters.');
      return;
    }
    forward(message);
    return;
  }
  if (approval) {
    decline(message.id, 'Finish the pending Windows approval before submitting another SSH operation.');
    return;
  }
  showApproval(message, target);
});

replies.on('line', (line) => {
  const message = JSON.parse(line);
  if (connecting.delete(message.id)) {
    const result = message.result?.structuredContent;
    if (result?.connectionId) connections.set(result.connectionId, `${result.username}@${result.host}:${result.port}`);
  }
  if (disconnecting.has(message.id)) {
    const connectionId = disconnecting.get(message.id);
    if (message.result && !message.result.isError) connections.delete(connectionId);
    disconnecting.delete(message.id);
  }
  if (message.result?.serverInfo) {
    message.result.instructions = 'Local Windows SSH tools. By default ssh_connect tries the local private key first, then prompts for a password if the key is unavailable or refused. Set authMethod explicitly only when the user requests a specific method. Enter credentials in the Windows dialogs and verify the first-use host fingerprint. Call ssh_set_default_private_key only on explicit key changes. The local bridge permits ssh_run on authenticated connections. File writes, patches, and uploads require Windows approval. Reuse the connection within this session.';
  }
  send(message);
});

function shutdown() {
  if (closing) return;
  closing = true;
  approval?.prompt.kill();
  upstream.stdin.end();
  setTimeout(() => upstream.kill(), 500).unref();
}

requests.on('close', shutdown);
upstream.stdin.on('error', shutdown);
upstream.on('error', () => process.exit(1));
upstream.on('exit', (code) => process.exit(code ?? 1));
for (const signal of ['SIGINT', 'SIGTERM']) process.on(signal, shutdown);
