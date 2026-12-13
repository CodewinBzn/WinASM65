import * as vscode from 'vscode';
import { AssetDiagnostic, AssetKind, EntitySize } from './shared/assets';
import { formatAsset } from './shared/json';
import * as fs from 'fs';
import * as path from 'path';
import { GraphicsSystem, NES_FALLBACK, masterPaletteFromPal } from './shared/system';
import { DesignerClient } from './server';

export interface ExportResult {
  written: string[];
  diagnostics: AssetDiagnostic[];
}

/**
 * The designer's requests as the editors use them, with what to do when the
 * designer cannot be reached: the built-in NES description and the TypeScript
 * copy of the file layout, so drawing never depends on the server.
 */
export class Designer {
  private readonly systems = new Map<string, Promise<{ system: GraphicsSystem; note?: string }>>();

  constructor(readonly client: DesignerClient, private readonly log: vscode.OutputChannel) {}

  /**
   * The machine an asset is drawn for, asked once per id; its colours replaced
   * by the palette file of the setting winasm65Graphics.masterPaletteFile, when
   * one is set (read each time, so a new file shows in editors opened after).
   */
  async system(id = 'nes'): Promise<{ system: GraphicsSystem; note?: string }> {
    const described = await this.describedSystem(id);
    const setting = vscode.workspace.getConfiguration('winasm65Graphics').get<string>('masterPaletteFile', '').trim();
    if (!setting) return described;
    const folder = vscode.workspace.workspaceFolders?.[0]?.uri.fsPath;
    const file = path.isAbsolute(setting) || !folder ? setting : path.join(folder, setting);
    try {
      const colours = masterPaletteFromPal(fs.readFileSync(file), described.system.masterPalette.length);
      if (!colours) {
        return { ...described, note: 'winasm65Graphics.masterPaletteFile: ' + file + ' holds fewer than ' + described.system.masterPalette.length + ' colours' };
      }
      return { system: { ...described.system, masterPalette: colours }, note: described.note };
    } catch (error) {
      return { ...described, note: 'winasm65Graphics.masterPaletteFile: ' + (error instanceof Error ? error.message : String(error)) };
    }
  }

  /** Every machine the designer knows, the built-in ones first. */
  async allSystems(): Promise<GraphicsSystem[]> {
    const answer = await this.client.request<{ systems: GraphicsSystem[] }>('describe', {});
    return answer.systems ?? [];
  }

  private describedSystem(id: string): Promise<{ system: GraphicsSystem; note?: string }> {
    const key = id.toLowerCase();
    let found = this.systems.get(key);
    if (!found) {
      found = this.client.request<GraphicsSystem>('describe', { system: key }).then(
        system => ({ system }),
        error => {
          this.systems.delete(key);
          const message = error instanceof Error ? error.message : String(error);
          this.log.appendLine('describe ' + key + ': ' + message);
          if (key === 'nes' || key === 'famicom') {
            return { system: NES_FALLBACK, note: 'designer unavailable (' + message + '): built-in NES description' };
          }
          throw error;
        });
      this.systems.set(key, found);
    }
    return found;
  }

  /** A picture of an asset file as saved (a map, a screen, one metasprite by name). */
  render(filePath: string, item?: string, scale = 1): Promise<{ png: string; width: number; height: number; originX: number; originY: number }> {
    return this.client.request('render', { path: filePath, item, scale });
  }

  /** The text the designer writes for a JSON asset; for an entity file, also the size of its export. */
  async format(kind: AssetKind, asset: unknown, filePath?: string): Promise<{ text: string; diagnostics: AssetDiagnostic[]; size?: EntitySize }> {
    try {
      return await this.client.request<{ text: string; diagnostics: AssetDiagnostic[]; size?: EntitySize }>('format', { kind, asset, path: filePath });
    } catch (error) {
      if (error instanceof Error && 'code' in error) {
        throw error; // the designer answered: the asset is not of the right shape
      }
      this.log.appendLine('format: ' + (error instanceof Error ? error.message : String(error)) + ' (formatted by the extension)');
      const system = (await this.system((asset as { system?: string }).system ?? 'nes')).system;
      return { text: formatAsset(kind, asset, system), diagnostics: [] };
    }
  }

  /** Writes the .asm and binary files of an asset, or of every asset in a folder. */
  export(filePath: string): Promise<ExportResult> {
    return this.client.request<ExportResult>('export', { path: filePath });
  }
}
