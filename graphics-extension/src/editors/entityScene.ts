import * as vscode from 'vscode';
import { Designer } from '../designer';
import { AssetResources, resolveRelative } from '../resources';
import { EntityAsset } from '../shared/assets';
import { parseJson } from '../shared/json';
import { EntityScene } from '../shared/protocol';

/**
 * What an entity editor draws: the map or screen the file names, and the
 * metasprite of each type, rendered by the designer from the saved files. They
 * are rendered again when the names change and when one of those files is saved.
 */
export class EntitySceneLink implements vscode.Disposable {
  private key = '';
  private background: string | undefined;
  private sprites: string | undefined;
  private names: string[] = [];
  private timer: NodeJS.Timeout | undefined;
  private readonly subscriptions: vscode.Disposable[] = [];

  constructor(
    private readonly designer: Designer,
    private readonly resources: AssetResources,
    private readonly asset: vscode.Uri,
    private readonly send: (scene: EntityScene) => void
  ) {
    this.subscriptions.push(vscode.workspace.onDidSaveTextDocument(document => {
      if (this.refers(document.uri)) this.schedule();
    }));
    const watcher = vscode.workspace.createFileSystemWatcher(new vscode.RelativePattern(vscode.Uri.joinPath(asset, '..'), '**/*.{json,chr}'));
    const changed = (uri: vscode.Uri) => {
      // A tile set or palette change shows through the background and the sprites.
      if (this.refers(uri) || uri.fsPath.endsWith('.chr') || uri.fsPath.endsWith('.pal.json')) this.schedule();
    };
    watcher.onDidChange(changed);
    watcher.onDidCreate(changed);
    this.subscriptions.push(watcher);
  }

  /** Follows the files and metasprites the asset now names; renders when they differ (or when forced). */
  update(asset: EntityAsset, force = false): void {
    const names = Array.from(new Set((asset.types ?? []).map(t => t?.metasprite).filter((n): n is string => !!n))).sort();
    const key = JSON.stringify([asset.background ?? '', asset.sprites ?? '', names]);
    if (!force && key === this.key) return;
    this.key = key;
    this.background = asset.background || undefined;
    this.sprites = asset.sprites || undefined;
    this.names = names;
    this.schedule();
  }

  private refers(uri: vscode.Uri): boolean {
    const target = uri.toString();
    return [this.background, this.sprites].some(r => !!r && resolveRelative(this.asset, r).toString() === target);
  }

  private schedule(): void {
    if (this.timer) clearTimeout(this.timer);
    this.timer = setTimeout(() => void this.render(), 80);
  }

  private async render(): Promise<void> {
    const scene: EntityScene = { sprites: {}, metasprites: [], errors: [] };
    if (this.asset.scheme !== 'file') {
      this.send(scene);
      return;
    }
    if (this.background) {
      try {
        scene.background = await this.designer.render(resolveRelative(this.asset, this.background).fsPath);
      } catch (error) {
        scene.errors.push('background ' + this.background + ': ' + text(error));
      }
    }
    if (this.sprites) {
      const file = resolveRelative(this.asset, this.sprites);
      try {
        const sprites = parseJson(await this.resources.readText(file)) as { metasprites?: Array<{ name?: string }> };
        scene.metasprites = (sprites?.metasprites ?? []).map(m => m?.name).filter((n): n is string => !!n);
      } catch (error) {
        scene.errors.push('sprites ' + this.sprites + ': ' + text(error));
      }
      for (const name of this.names) {
        try {
          scene.sprites[name] = await this.designer.render(file.fsPath, name);
        } catch (error) {
          scene.errors.push('metasprite ' + name + ': ' + text(error));
        }
      }
    }
    this.send(scene);
  }

  dispose(): void {
    if (this.timer) clearTimeout(this.timer);
    this.subscriptions.forEach(s => s.dispose());
  }
}

function text(error: unknown): string {
  return error instanceof Error ? error.message : String(error);
}
