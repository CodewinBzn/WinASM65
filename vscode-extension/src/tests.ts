import * as cp from 'child_process';
import * as path from 'path';
import * as vscode from 'vscode';

/**
 * Routine tests in the Testing view: every `.test "name"` and `.bench "name"`
 * of a *.test.asm file, run by WinASM65.Tooling --test on the built-in 6502.
 * A failure shows on the line of its .expect; the time shown is the time the
 * routine takes on the machine, not on this computer. "Run with Profile" also
 * measures each routine and shows its cost above its label.
 */

type Tooling = { command: string; args: string[] };

interface TestResultJson {
  name: string;
  kind: string;
  file: string;
  line: number;
  passed: boolean;
  message?: string;
  failLine: number;
  runs: number;
  cycles: number;
  minCycles: number;
  maxCycles: number;
  averageCycles: number;
  microseconds: number | null;
  framePercent: number | null;
  summary: string;
  log?: string[];
}

interface ProfileJson {
  name: string;
  address: number;
  calls: number;
  instructions: number;
  inclusiveCycles: number;
  exclusiveCycles: number;
}

interface ReportJson {
  file: string;
  passed: boolean;
  clockHz: number | null;
  cyclesPerFrame: number;
  errors: Array<{ file: string; line: number; message: string }>;
  results: TestResultJson[];
  profile: ProfileJson[];
}

const BLOCK = /^\s*\.(test|bench)\b\s*"([^"]*)"/i;
const TEST_GLOB = '**/*.test.{asm,nas}';

export class RoutineTests implements vscode.Disposable {
  private readonly controller: vscode.TestController;
  private readonly disposables: vscode.Disposable[] = [];
  private readonly costs = new Map<string, { entry: ProfileJson; cyclesPerFrame: number | null; clockHz: number | null }>();
  private readonly lensChanged = new vscode.EventEmitter<void>();
  private readonly output: vscode.OutputChannel;

  constructor(private readonly tooling: () => Tooling | undefined, private readonly log: vscode.LogOutputChannel) {
    this.controller = vscode.tests.createTestController('winasm65Tests', 'WinASM65 routine tests');
    this.output = vscode.window.createOutputChannel('WinASM65 Tests');
    this.controller.resolveHandler = async item => {
      if (!item) {
        await this.discoverWorkspace();
      } else if (item.uri) {
        await this.parseFile(item.uri);
      }
    };
    this.controller.refreshHandler = () => this.discoverWorkspace();
    this.controller.createRunProfile('Run', vscode.TestRunProfileKind.Run, (request, token) => this.run(request, token, false), true);
    this.controller.createRunProfile('Run with Profile', vscode.TestRunProfileKind.Run, (request, token) => this.run(request, token, true), false);

    const watcher = vscode.workspace.createFileSystemWatcher(TEST_GLOB);
    watcher.onDidCreate(uri => void this.parseFile(uri));
    watcher.onDidChange(uri => void this.parseFile(uri));
    watcher.onDidDelete(uri => this.controller.items.delete(uri.toString()));
    this.disposables.push(
      this.controller,
      this.output,
      watcher,
      this.lensChanged,
      vscode.workspace.onDidChangeTextDocument(e => {
        if (isTestFile(e.document.uri)) {
          this.parseText(e.document.uri, e.document.getText());
        }
      }),
      vscode.languages.registerCodeLensProvider({ language: 'winasm65' }, {
        onDidChangeCodeLenses: this.lensChanged.event,
        provideCodeLenses: document => this.lenses(document)
      }),
      vscode.commands.registerCommand('winasm65.showProfile', () => this.output.show(true))
    );
    void this.discoverWorkspace();
  }

  dispose(): void {
    this.disposables.forEach(d => d.dispose());
  }

  // ---------------------------------------------------------------- discovery

  private async discoverWorkspace(): Promise<void> {
    const files = await vscode.workspace.findFiles(TEST_GLOB, '{**/node_modules/**,**/bin/**,**/obj/**}');
    await Promise.all(files.map(f => this.parseFile(f)));
  }

  private async parseFile(uri: vscode.Uri): Promise<void> {
    try {
      const bytes = await vscode.workspace.fs.readFile(uri);
      this.parseText(uri, Buffer.from(bytes).toString('utf8'));
    } catch {
      this.controller.items.delete(uri.toString());
    }
  }

  private parseText(uri: vscode.Uri, text: string): void {
    let file = this.controller.items.get(uri.toString());
    if (!file) {
      file = this.controller.createTestItem(uri.toString(), path.basename(uri.fsPath), uri);
      file.canResolveChildren = true;
      this.controller.items.add(file);
    }
    const children: vscode.TestItem[] = [];
    const lines = text.split(/\r?\n/);
    const seen = new Set<string>();
    lines.forEach((line, index) => {
      const m = BLOCK.exec(line);
      if (!m) {
        return;
      }
      let id = uri.toString() + '#' + m[2];
      if (seen.has(id)) {
        id += '@' + (index + 1);
      }
      seen.add(id);
      const item = this.controller.createTestItem(id, (m[1].toLowerCase() === 'bench' ? '⏱ ' : '') + m[2], uri);
      item.range = new vscode.Range(index, 0, index, line.length);
      children.push(item);
    });
    file.children.replace(children);
    if (children.length === 0 && !/\.test\.(asm|nas)$/i.test(uri.fsPath)) {
      this.controller.items.delete(uri.toString());
    }
  }

  // ---------------------------------------------------------------- running

  private async run(request: vscode.TestRunRequest, token: vscode.CancellationToken, profile: boolean): Promise<void> {
    const run = this.controller.createTestRun(request);
    const byFile = new Map<string, { uri: vscode.Uri; items: vscode.TestItem[] }>();
    const add = (item: vscode.TestItem) => {
      if (request.exclude?.includes(item)) {
        return;
      }
      if (!item.uri) {
        return;
      }
      if (item.children.size > 0) {
        item.children.forEach(add);
        return;
      }
      if (item.id === item.uri.toString()) {
        return; // a file with no test in it
      }
      const key = item.uri.toString();
      const entry = byFile.get(key) ?? { uri: item.uri, items: [] };
      entry.items.push(item);
      byFile.set(key, entry);
    };
    if (request.include) {
      request.include.forEach(add);
    } else {
      this.controller.items.forEach(add);
    }

    const tooling = this.tooling();
    if (!tooling) {
      for (const { items } of byFile.values()) {
        items.forEach(i => run.errored(i, new vscode.TestMessage('WinASM65.Tooling was not found. Set "winasm65.toolingPath".')));
      }
      run.end();
      return;
    }

    if (profile) {
      this.output.clear();
    }
    for (const { uri, items } of byFile.values()) {
      if (token.isCancellationRequested) {
        break;
      }
      items.forEach(i => run.started(i));
      // Saved text is what runs: an unsaved test would run its old version.
      const open = vscode.workspace.textDocuments.find(d => d.uri.toString() === uri.toString());
      if (open?.isDirty) {
        await open.save();
      }
      let report: ReportJson;
      try {
        report = await this.invoke(tooling, uri.fsPath, profile, token);
      } catch (error) {
        const message = error instanceof Error ? error.message : String(error);
        items.forEach(i => run.errored(i, new vscode.TestMessage(message)));
        continue;
      }
      if (report.errors.length > 0) {
        const messages = report.errors.map(e => {
          const m = new vscode.TestMessage(e.message);
          m.location = new vscode.Location(vscode.Uri.file(e.file), new vscode.Position(Math.max(0, e.line - 1), 0));
          return m;
        });
        items.forEach(i => run.errored(i, messages));
        continue;
      }
      for (const item of items) {
        const result = report.results.find(r => sameItem(item, r));
        if (!result) {
          run.skipped(item);
          continue;
        }
        // The machine's time in ms when a clock is known; otherwise no duration.
        const duration = result.microseconds != null ? result.microseconds / 1000 : undefined;
        run.appendOutput(result.summary.replace(/\n/g, '\r\n') + '\r\n', undefined, item);
        for (const line of result.log ?? []) {
          const at = /^line (\d+): /.exec(line);
          run.appendOutput('  ' + line + '\r\n', at ? new vscode.Location(uri, new vscode.Position(Number(at[1]) - 1, 0)) : undefined, item);
        }
        if (result.passed) {
          run.passed(item, duration);
        } else {
          const message = new vscode.TestMessage(result.message ?? 'failed');
          message.location = new vscode.Location(uri, new vscode.Position(Math.max(0, result.failLine - 1), 0));
          run.failed(item, message, duration);
        }
      }
      if (profile) {
        this.showProfile(uri, report);
      }
    }
    run.end();
  }

  private invoke(tooling: Tooling, file: string, profile: boolean, token: vscode.CancellationToken): Promise<ReportJson> {
    const settings = vscode.workspace.getConfiguration('winasm65');
    const clockHz = settings.get<number | null>('tests.clockHz', null);
    const cyclesPerFrame = settings.get<number | null>('tests.cyclesPerFrame', null);
    const args = [...tooling.args, '--test', file, '--json'];
    if (clockHz && clockHz > 0) {
      args.push('--clock', String(clockHz));
    }
    if (cyclesPerFrame && cyclesPerFrame > 0) {
      args.push('--frame', String(cyclesPerFrame));
    }
    if (profile) {
      args.push('--profile');
    }
    this.log.info('tests: ' + tooling.command + ' ' + args.join(' '));
    return new Promise((resolve, reject) => {
      const child = cp.execFile(tooling.command, args, { cwd: path.dirname(file), maxBuffer: 32 * 1024 * 1024 }, (error, stdout, stderr) => {
        const text = stdout.trim();
        if (text.startsWith('{')) {
          try {
            resolve(JSON.parse(text) as ReportJson);
            return;
          } catch (parseError) {
            reject(parseError);
            return;
          }
        }
        reject(new Error((stderr || (error ? error.message : '') || 'no answer from WinASM65.Tooling --test').trim()));
      });
      token.onCancellationRequested(() => child.kill());
    });
  }

  // ---------------------------------------------------------------- profile

  private showProfile(uri: vscode.Uri, report: ReportJson): void {
    for (const entry of report.profile) {
      this.costs.set(entry.name.toLowerCase(), { entry, cyclesPerFrame: report.cyclesPerFrame, clockHz: report.clockHz });
    }
    this.lensChanged.fire();
    const out = this.output;
    out.appendLine(path.basename(uri.fsPath));
    const clock = report.clockHz;
    const frame = report.cyclesPerFrame;
    out.appendLine(pad('routine', 30) + lpad('calls', 8) + lpad('inclusive', 12) + lpad('exclusive', 12) + lpad('per call', 10)
      + (clock ? lpad('µs/call', 10) : '') + (frame ? lpad('% frame', 9) : ''));
    for (const p of report.profile) {
      const perCall = p.calls > 0 ? p.inclusiveCycles / p.calls : p.inclusiveCycles;
      out.appendLine(pad(p.name, 30) + lpad(String(p.calls), 8) + lpad(String(p.inclusiveCycles), 12) + lpad(String(p.exclusiveCycles), 12)
        + lpad(perCall.toFixed(1), 10)
        + (clock ? lpad((perCall / clock * 1e6).toFixed(1), 10) : '')
        + (frame ? lpad((p.inclusiveCycles / frame * 100).toFixed(2), 9) : ''));
    }
    out.appendLine('');
    out.show(true);
  }

  private lenses(document: vscode.TextDocument): vscode.CodeLens[] {
    if (this.costs.size === 0) {
      return [];
    }
    const lenses: vscode.CodeLens[] = [];
    for (let i = 0; i < document.lineCount; i++) {
      const m = /^([A-Za-z_][A-Za-z0-9_]*):/.exec(document.lineAt(i).text);
      if (!m) {
        continue;
      }
      const cost = this.costs.get(m[1].toLowerCase());
      if (!cost) {
        continue;
      }
      const p = cost.entry;
      const perCall = p.calls > 0 ? p.inclusiveCycles / p.calls : p.inclusiveCycles;
      const title = '≈ ' + perCall.toFixed(perCall % 1 === 0 ? 0 : 1) + ' cycles/appel · '
        + (cost.clockHz ? (perCall / cost.clockHz * 1e6).toFixed(1) + ' µs · ' : '')
        + p.calls + ' appel' + (p.calls > 1 ? 's' : '')
        + (cost.cyclesPerFrame ? ' · ' + (perCall / cost.cyclesPerFrame * 100).toFixed(2) + ' % frame' : '');
      lenses.push(new vscode.CodeLens(new vscode.Range(i, 0, i, 0), { title, command: 'winasm65.showProfile' }));
    }
    return lenses;
  }
}

function isTestFile(uri: vscode.Uri): boolean {
  return uri.scheme === 'file' && /\.test\.(asm|nas)$/i.test(uri.fsPath);
}

function sameItem(item: vscode.TestItem, result: TestResultJson): boolean {
  return item.range !== undefined && item.range.start.line === result.line - 1;
}

function pad(text: string, width: number): string {
  return text.length >= width ? text.slice(0, width - 1) + ' ' : text + ' '.repeat(width - text.length);
}

function lpad(text: string, width: number): string {
  return text.length >= width ? ' ' + text : ' '.repeat(width - text.length) + text;
}
