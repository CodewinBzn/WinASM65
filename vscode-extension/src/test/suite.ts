import * as assert from 'assert';
import * as path from 'path';
import * as vscode from 'vscode';
import type { ListingColumn } from '../listing';

async function waitFor<T>(what: string, probe: () => T | undefined, timeoutMs = 30000): Promise<T> {
  const end = Date.now() + timeoutMs;
  while (Date.now() < end) {
    const value = probe();
    if (value !== undefined) {
      return value;
    }
    await new Promise(resolve => setTimeout(resolve, 200));
  }
  throw new Error('timed out waiting for ' + what);
}

/** Runs inside VS Code: the extension as a user meets it, on example_nes_game. */
export async function run(): Promise<void> {
  const folder = vscode.workspace.workspaceFolders?.[0];
  assert.ok(folder, 'the example is open');
  const source = vscode.Uri.file(path.join(folder.uri.fsPath, 'engine', 'background.asm'));

  const document = await vscode.workspace.openTextDocument(source);
  await vscode.window.showTextDocument(document);
  assert.strictEqual(document.languageId, 'winasm65', 'background.asm is WinASM65 source');

  const extension = vscode.extensions.getExtension<{ listing: ListingColumn }>('codewinbzn.winasm65');
  assert.ok(extension, 'the extension is loaded');
  const api = await extension.activate();

  const commands = await vscode.commands.getCommands(true);
  for (const id of ['winasm65.showListing', 'winasm65.hideListing', 'winasm65.showRam']) {
    assert.ok(commands.includes(id), id + ' is registered');
  }

  await vscode.commands.executeCommand('winasm65.showListing');
  const rows = await waitFor('the listing column', () => api.listing.drawn.get(document.uri.toString()));
  assert.ok(rows > 40, 'background.asm has its listing: ' + rows + ' rows');

  await vscode.commands.executeCommand('winasm65.hideListing');
  console.log('PASS listing: ' + rows + ' rows drawn for background.asm');
  await consoleAndHotReload(folder, document);
}

/**
 * The debug console runs code typed in it (on the simulator), and saving a
 * source during the session asks the adapter for a hot reload.
 */
async function consoleAndHotReload(folder: vscode.WorkspaceFolder, document: vscode.TextDocument): Promise<void> {
  const sent: string[] = [];
  const answered = new Map<string, boolean>();
  const tracker = vscode.debug.registerDebugAdapterTrackerFactory('winasm65', {
    createDebugAdapterTracker: () => ({
      onWillReceiveMessage: (message: { type?: string; command?: string }) => {
        if (message.type === 'request' && message.command) { sent.push(message.command); }
      },
      onDidSendMessage: (message: { type?: string; command?: string; success?: boolean }) => {
        if (message.type === 'response' && message.command) { answered.set(message.command, !!message.success); }
      }
    })
  });
  try {
    const started = await vscode.debug.startDebugging(folder, {
      type: 'winasm65', request: 'launch', name: 'console test',
      config: path.join(folder.uri.fsPath, 'config.json'), emulator: 'simulator', replAddress: '$0300'
    });
    assert.ok(started, 'the simulator session starts');
    const session = await waitFor('the debug session', () => vscode.debug.activeDebugSession);
    await waitFor('configurationDone', () => (answered.has('configurationDone') ? true : undefined));

    const run = await session.customRequest('evaluate', { expression: 'lda #$05\nldx #$22\nsta $07F0', context: 'repl' });
    const result = String(run.result);
    assert.ok(result.startsWith('OK'), 'the snippet ran: ' + result);
    assert.ok(result.includes('A=05') && result.includes('X=22'), 'its registers are shown: ' + result);
    assert.ok(result.includes('$07F0'), 'its store is shown: ' + result);

    // Saving a source asks for a hot reload; the text goes back as it was.
    const editor = await vscode.window.showTextDocument(document);
    const end = document.lineAt(document.lineCount - 1).range.end;
    await editor.edit(edit => edit.insert(end, ' '));
    await document.save();
    await waitFor('the hot reload answer', () => (answered.has('winasm65.hotReload') ? true : undefined));
    assert.ok(sent.includes('winasm65.hotReload'), 'saving asked for a hot reload');
    assert.ok(answered.get('winasm65.hotReload'), 'the hot reload succeeded');
    await editor.edit(edit => edit.delete(new vscode.Range(end, end.translate(0, 1))));
    await document.save();

    await vscode.debug.stopDebugging(session);
    console.log('PASS console: ' + result.split('\n')[0] + '; hot reload on save');
  } finally {
    tracker.dispose();
  }
}
