import * as vscode from 'vscode';
import { Designer } from '../designer';
import { LivePreview } from '../live';
import { AssetResources } from '../resources';
import { EditorKind } from '../shared/protocol';

/** What every editor provider is given. */
export interface EditorContext {
  extensionUri: vscode.Uri;
  designer: Designer;
  resources: AssetResources;
  log: vscode.OutputChannel;
  registry: EditorRegistry;
  live: LivePreview;
}

/**
 * The editors that are open: which file the active one shows (the Export
 * command acts on it), and which webviews loaded and answered (the tests
 * check it).
 */
export class EditorRegistry {
  /** uri → kind, for every editor resolved since activation. */
  readonly resolved = new Map<string, EditorKind>();
  /** uri → kind, for every editor whose webview script ran and said it was ready. */
  readonly ready = new Map<string, EditorKind>();
  private activeUri: vscode.Uri | undefined;
  /** Tile set editors that can be told to show a tile, by file. */
  private readonly tileShowers = new Map<string, (tile: number) => void>();
  /** A tile to show when the tile set's editor opens, by file. */
  private readonly pendingTiles = new Map<string, number>();

  /** A tile set editor ready to show tiles; disposing it stops listening. */
  onShowTile(uri: vscode.Uri, show: (tile: number) => void): vscode.Disposable {
    this.tileShowers.set(uri.toString(), show);
    return new vscode.Disposable(() => this.tileShowers.delete(uri.toString()));
  }

  /** Shows a tile in the tile set's editor, now if it is open, else when it opens. */
  showTile(uri: vscode.Uri, tile: number): void {
    const show = this.tileShowers.get(uri.toString());
    if (show) show(tile);
    else this.pendingTiles.set(uri.toString(), tile);
  }

  /** The tile asked for before the editor opened, if any (once). */
  takePendingTile(uri: vscode.Uri): number | undefined {
    const tile = this.pendingTiles.get(uri.toString());
    this.pendingTiles.delete(uri.toString());
    return tile;
  }

  track(panel: vscode.WebviewPanel, uri: vscode.Uri, kind: EditorKind): vscode.Disposable {
    this.resolved.set(uri.toString(), kind);
    if (panel.active) {
      this.activeUri = uri;
    }
    return vscode.Disposable.from(
      panel.onDidChangeViewState(event => {
        if (event.webviewPanel.active) {
          this.activeUri = uri;
        } else if (this.activeUri?.toString() === uri.toString()) {
          this.activeUri = undefined;
        }
      }),
      panel.onDidDispose(() => {
        if (this.activeUri?.toString() === uri.toString()) {
          this.activeUri = undefined;
        }
      })
    );
  }

  markReady(uri: vscode.Uri, kind: EditorKind): void {
    this.ready.set(uri.toString(), kind);
  }

  /** The file of the graphics editor that has the focus, if one has. */
  get active(): vscode.Uri | undefined {
    return this.activeUri;
  }
}
