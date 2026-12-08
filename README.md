# Codex SSH Password Connect

**Use Codex and local MCP clients on Windows to work on projects over SSH.** The plugin tries private-key authentication first and prompts for a password if needed. SSH/SFTP handles remote commands and file operations while project files stay on the server.

[简体中文说明](README.zh-CN.md) · [Short demo video](docs/demo.mp4) · [Security notes](SECURITY.md)

> The demo uses fictional server details. No real credentials or project contents are included.

![Codex SSH Monitor demo preview](docs/demo-preview.png)

## What it does

- Supports a local SSH password prompt or private-key authentication. Passwords, private-key contents, and key passphrases are not sent as model tool arguments or written to plugin configuration.
- Reuses matching active connections in the same MCP chat and coalesces simultaneous connect calls, avoiding duplicate login prompts.
- Pins the server host-key fingerprint after first-use confirmation and rejects a changed key.
- Opens the Agent SSH monitor when authentication starts. One window displays pending and connected sessions with their client names and available chat titles. Codex titles can be recovered from local history.
- Keeps project files on the server. Codex reads and edits them through SFTP and runs commands on the server.
- Supports large UTF-8 text files through bounded range reads, streamed exact-text patches, and staged chunk uploads.
- Uses Codex approval prompts for native remote commands and file writes. The separate MCP bridge handles approvals for other clients.

## Install

Requirements: Windows, Node.js 22.5 or later, and Codex or the Codex extension for VS Code.

The download below is the latest tagged release. Install from a source checkout to use the unreleased changes in this README.

1. Download [CodexSSHPasswordConnect-1.6.5-win-x64.zip](https://github.com/gengyuang5-lang/codex-ssh-password-connect/releases/download/v1.6.5/CodexSSHPasswordConnect-1.6.5-win-x64.zip) and extract it to a permanent folder.
2. Run `install.cmd`, or run `install.ps1` from PowerShell. It updates the local plugin, backfills old chat titles, enables the plugin, and removes the duplicate legacy MCP registration.
3. Fully restart Codex and VS Code so they load the updated plugin. Already-running MCP processes keep their current code until the app exits.
4. Start `CodexSSHMonitor.exe` manually if needed. It also opens automatically when SSH authentication starts.

The release archive includes the Node dependencies. For a source checkout without `node_modules`, run `npm ci --omit=dev` in the project folder before installing.

## Connect and work

Ask Codex to connect using the server hostname, SSH port, and account, for example:

```text
Connect to gpu-dev.example.net on port 2222 as developer, then inspect /srv/my-project.
```

New connections try the local private key first and open the Windows password dialog if the key is unavailable or authentication is rejected. Use the file picker to select a key the first time, or cancel the picker to use a password. The plugin remembers the selected key path. Ask for key-only or password-only authentication to select a single method. Use `ssh_set_default_private_key` to change the stored key path. An encrypted key may ask for its passphrase in a local dialog. The server must have the matching **public key** in `authorized_keys`. On first contact, verify the displayed host fingerprint. Host verification and transport failures stop the connection. Enter credentials in the Windows dialogs.

Tell Codex which remote project directory to use, then ask it to inspect or edit files and run project commands.

Repeated calls to the same target in one chat reuse the active SSH session. Use `forceNew: true` to open a separate connection. Other MCP clients can pass a concise `chatLabel` for the monitor.

## Other MCP clients

Use a source checkout on Windows with Node.js 22.5+. Run `npm ci --omit=dev` to install dependencies and `.\monitor\build-monitor.ps1` to build the optional monitor. Register the bridge as a local stdio server in your client's MCP settings. Use absolute paths and set the last argument to the client name to show in the monitor.

```json
{
  "mcpServers": {
    "ssh-password-connect": {
      "command": "C:/path/to/node.exe",
      "args": [
        "C:/path/to/codex-ssh-password-connect/bridge/ssh-approval-bridge.cjs",
        "C:/path/to/codex-ssh-password-connect/server/index.js",
        "Claude Code"
      ]
    }
  }
}
```

The bridge forwards `ssh_run` after SSH login without a Windows approval popup. The caller can run any command permitted by the SSH account, including commands that modify files. The separate SFTP write, patch, and upload tools each use a Windows approval dialog. An MCP client may also apply its own tool policy.

## Token-efficient defaults

To keep tool results compact, file previews and ranges default to 8 KiB, command output defaults to 8 KiB per stream, and directory listings default to 50 entries. Request a larger `maxBytes`, `maxOutputBytes`, or directory `limit` only when the task needs it; use `nextOffset` to continue reading.

## Large files

`ssh_read_file` defaults to an 8 KiB preview and can return up to 256 KiB when requested. Larger UTF-8 text files can be read in ranges of up to 16 KiB and patched as a streamed remote file. New large text files are uploaded in chunks of up to 32 KiB, checked for UTF-8 and optional SHA-256, and committed through a server-side temporary file.

Each patch fragment is limited to 16 KiB. Uploading or patching a large existing file requires temporary free space on the server. The special range, patch, and upload tools support UTF-8 text, not binary files.

## Security and data

See [SECURITY.md](SECURITY.md) for the local data inventory, host-key behavior, approval model, and limitations. Status snapshots and title mappings stay under `%APPDATA%\CodexSSH`; they do not contain passwords or project file contents. The plugin sends no telemetry.

## Known limits

- This is remote-first MCP tooling, not a transparent remote IDE. Server-side language servers, indexing, and full VS Code Remote SSH behavior are not provided.
- The dedicated large-file tools currently handle UTF-8 text. They do not implement full binary WinSCP synchronization.
- SSH processes started independently in PowerShell, CMD, or another application are outside the monitor's scope.
- If a network failure interrupts an upload, an uncommitted hidden temporary file may remain on the server. A normal `ssh_disconnect` cleans active uploads.

## Build and release package

From a source checkout with dependencies installed:

```powershell
npm ci --omit=dev
.\tools\package-release.ps1
```

The packaging script validates the manifests, builds the monitor, creates the demo video, and writes a versioned ZIP plus SHA-256 checksum to `outputs\release` by default.

## License

This source package does not include a license yet. Reuse and redistribution terms remain to be selected by the project owner.
