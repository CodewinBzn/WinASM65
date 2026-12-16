import * as fs from 'fs';
import * as path from 'path';
import * as vscode from 'vscode';
import { LanguageClient, LanguageClientOptions, ServerOptions } from 'vscode-languageclient/node';
import { ListingColumn } from './listing';
import { MemoryPanel } from './memoryPanel';
import { registerMcpServer } from './mcp';
import { RoutineTests } from './tests';

const DEBUG_TYPE = 'winasm65';

let client: LanguageClient | undefined;
let clientReady: Promise<LanguageClient | undefined> = Promise.resolve(undefined);

/**
 * How to start WinASM65.Tooling: an explicit setting, the copy shipped in the
 * extension, or, when the extension runs from the repository, the debug build
 * next to it.
 */
export function resolveTooling(context: vscode.ExtensionContext): { command: string; args: string[] } | undefined {
  const configured = vscode.workspace.getConfiguration('winasm65').get<string>('toolingPath')?.trim();
  const candidates: string[] = [];
  if (configured) {
    candidates.push(configured);
  }
  candidates.push(path.join(context.extensionPath, 'bin', 'WinASM65.Tooling.exe'));
  candidates.push(path.join(context.extensionPath, 'bin', 'WinASM65.Tooling'));
  candidates.push(path.join(context.extensionPath, '..', 'WinASM65.Tooling', 'bin', 'Debug', 'net8.0', 'WinASM65.Tooling.dll'));

  for (const candidate of candidates) {
    if (fs.existsSync(candidate)) {
      return candidate.toLowerCase().endsWith('.dll')
        ? { command: 'dotnet', args: [candidate] }
        : { command: candidate, args: [] };
    }
  }
  return undefined;
}

class AdapterFactory implements vscode.DebugAdapterDescriptorFactory {
  constructor(private readonly context: vscode.ExtensionContext) {}

  createDebugAdapterDescriptor(): vscode.ProviderResult<vscode.DebugAdapterDescriptor> {
    const tooling = resolveTooling(this.context);
    if (!tooling) {
      throw new Error('WinASM65.Tooling was not found. Set "winasm65.toolingPath".');
    }
    return new vscode.DebugAdapterExecutable(tooling.command, [...tooling.args, '--dap']);
  }
}

class ConfigurationProvider implements vscode.DebugConfigurationProvider {
  /**
   * F5 with no launch.json: debug the project whose config.json is in the
   * workspace, the way the terminal monitor's F5 builds it.
   */
  async resolveDebugConfiguration(
    folder: vscode.WorkspaceFolder | undefined,
    config: vscode.DebugConfiguration
  ): Promise<vscode.DebugConfiguration | undefined> {
    if (!config.type && !config.request && !config.name) {
      const project = await findProject(folder);
      if (!project) {
        await vscode.window.showErrorMessage('No project configuration found: a config.json, or another .json with an Input section, is needed to debug.');
        return undefined;
      }
      config.type = DEBUG_TYPE;
      config.request = 'launch';
      config.name = 'Debug';
      config.config = project;
    }

    if (config.request === 'launch' && !config.emulatorPath) {
      const emulator = vscode.workspace.getConfiguration('winasm65').get<string>('emulatorPath')?.trim();
      if (emulator) {
        config.emulatorPath = emulator;
      }
    }
    return config;
  }
}

/**
 * Whether a .json file is a WinASM65 project configuration: config.json by
 * name, or any file with an Input section. A project is not obliged to call
 * its configuration config.json (Iron_Shot calls it game.json), and the
 * language server applies the same rule.
 */
function isProjectConfig(file: string): boolean {
  if (path.basename(file).toLowerCase() === 'config.json') {
    return true;
  }
  try {
    const parsed = JSON.parse(fs.readFileSync(file, 'utf8'));
    return Array.isArray(parsed?.Input) && parsed.Input.length > 0;
  } catch {
    return false;
  }
}

/** The configurations in one directory, config.json first. */
function configsIn(dir: string): string[] {
  let names: string[];
  try {
    names = fs.readdirSync(dir).filter(n => n.toLowerCase().endsWith('.json')).sort();
  } catch {
    return [];
  }
  const files = names.map(n => path.join(dir, n));
  const named = files.filter(f => path.basename(f).toLowerCase() === 'config.json');
  const others = files.filter(f => path.basename(f).toLowerCase() !== 'config.json' && isProjectConfig(f));
  return named.concat(others);
}

async function findProjects(folder: vscode.WorkspaceFolder | undefined, limit: number): Promise<string[]> {
  const pattern = folder ? new vscode.RelativePattern(folder, '**/*.json') : '**/*.json';
  const found = await vscode.workspace.findFiles(pattern, '{**/node_modules/**,**/.vscode/**,**/build/**,**/obj/**,**/bin/**}', 200);
  return found.map(f => f.fsPath).filter(isProjectConfig).sort().slice(0, limit);
}

async function findProject(folder: vscode.WorkspaceFolder | undefined): Promise<string | undefined> {
  const active = vscode.window.activeTextEditor?.document.uri.fsPath;
  if (active) {
    // The configuration closest to the open source governs it.
    let dir = path.dirname(active);
    for (let i = 0; i < 8; i++) {
      const candidates = configsIn(dir);
      if (candidates.length > 0) {
        return candidates[0];
      }
      const parent = path.dirname(dir);
      if (parent === dir) {
        break;
      }
      dir = parent;
    }
  }
  const found = await findProjects(folder, 1);
  return found.length > 0 ? found[0] : undefined;
}

interface BuildTaskDefinition extends vscode.TaskDefinition {
  config: string;
}

/**
 * "WinASM65: build" for every project in the workspace. The build runs
 * WinASM65.Tooling --build, which prints file:line: severity: message lines the
 * $winasm65 problem matcher turns into the Problems panel.
 */
class BuildTaskProvider implements vscode.TaskProvider {
  constructor(private readonly context: vscode.ExtensionContext) {}

  async provideTasks(): Promise<vscode.Task[]> {
    const projects = await findProjects(undefined, 20);
    const tasks: vscode.Task[] = [];
    for (const file of projects) {
      const project = vscode.Uri.file(file);
      const folder = vscode.workspace.getWorkspaceFolder(project);
      const task = this.build({ type: DEBUG_TYPE, config: project.fsPath }, folder ?? vscode.TaskScope.Workspace,
        'build ' + vscode.workspace.asRelativePath(project));
      if (task) {
        tasks.push(task);
      }
    }
    return tasks;
  }

  resolveTask(task: vscode.Task): vscode.Task | undefined {
    const definition = task.definition as BuildTaskDefinition;
    if (!definition.config) {
      return undefined;
    }
    return this.build(definition, task.scope ?? vscode.TaskScope.Workspace, task.name);
  }

  private build(definition: BuildTaskDefinition, scope: vscode.WorkspaceFolder | vscode.TaskScope, name: string): vscode.Task | undefined {
    const tooling = resolveTooling(this.context);
    if (!tooling) {
      return undefined;
    }
    let config = definition.config;
    if (typeof scope === 'object' && !path.isAbsolute(config)) {
      config = path.join(scope.uri.fsPath, config.replace('${workspaceFolder}', ''));
    }
    config = config.replace('${workspaceFolder}', typeof scope === 'object' ? scope.uri.fsPath : '');

    const task = new vscode.Task(definition, scope, name, 'winasm65',
      new vscode.ProcessExecution(tooling.command, [...tooling.args, '--build', config], { cwd: path.dirname(config) }),
      '$winasm65');
    task.group = vscode.TaskGroup.Build;
    return task;
  }
}

export function activate(context: vscode.ExtensionContext): { listing: ListingColumn } {
  const log = vscode.window.createOutputChannel('WinASM65', { log: true });
  context.subscriptions.push(log);
  log.info('WinASM65 ' + String(context.extension.packageJSON.version) + ' activated');
  context.subscriptions.push(
    vscode.debug.registerDebugAdapterDescriptorFactory(DEBUG_TYPE, new AdapterFactory(context)),
    vscode.debug.registerDebugConfigurationProvider(DEBUG_TYPE, new ConfigurationProvider()),
    vscode.tasks.registerTaskProvider(DEBUG_TYPE, new BuildTaskProvider(context))
  );
  startLanguageServer(context);
  const listing = new ListingColumn(context, () => clientReady, log);
  context.subscriptions.push(listing, new MemoryPanel(context));
  registerMcpServer(context, () => resolveTooling(context), log);
  context.subscriptions.push(new RoutineTests(() => resolveTooling(context), log));
  // Hot reload: saving a source while a session runs writes the changed code into the machine.
  context.subscriptions.push(vscode.workspace.onDidSaveTextDocument(document => {
    const session = vscode.debug.activeDebugSession;
    if (!session || session.type !== DEBUG_TYPE || session.configuration.hotReload === false) {
      return;
    }
    if (!/\.(asm|s|inc|a65)$/i.test(document.fileName)) {
      return;
    }
    session.customRequest('winasm65.hotReload').then(
      undefined,
      (error: unknown) => log.warn('hot reload: ' + (error instanceof Error ? error.message : String(error))));
  }));
  return { listing };
}

/** Diagnostics as you type and hover, from WinASM65.Tooling --lsp. */
function startLanguageServer(context: vscode.ExtensionContext): void {
  if (!vscode.workspace.getConfiguration('winasm65').get<boolean>('languageServer.enabled', true)) {
    return;
  }
  const tooling = resolveTooling(context);
  if (!tooling) {
    void vscode.window.showWarningMessage('WinASM65.Tooling was not found: no diagnostics. Set "winasm65.toolingPath".');
    return;
  }
  const server: ServerOptions = { command: tooling.command, args: [...tooling.args, '--lsp'] };
  const options: LanguageClientOptions = {
    documentSelector: [{ scheme: 'file', language: 'winasm65' }],
    synchronize: { fileEvents: vscode.workspace.createFileSystemWatcher('**/*.json') }
  };
  const started = new LanguageClient('winasm65', 'WinASM65', server, options);
  client = started;
  clientReady = started.start().then(() => started, () => undefined);
}

export function deactivate(): Thenable<void> | undefined {
  return client?.stop();
}
