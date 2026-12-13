import * as vscode from 'vscode';
import { GraphicsSystem } from './shared/system';

/**
 * The machine of a tile set. A .chr file is raw tile bytes with no field to
 * name it, so the choice made when it was created (or with "Set Tile Set
 * Machine") is kept in the workspace state; otherwise the
 * winasm65Graphics.defaultSystem setting, the NES by default.
 */
let state: vscode.Memento | undefined;

export function initMachines(workspaceState: vscode.Memento): void {
  state = workspaceState;
}

function key(uri: vscode.Uri): string {
  return 'tileSetSystem:' + uri.toString();
}

export function defaultSystemId(): string {
  return vscode.workspace.getConfiguration('winasm65Graphics').get<string>('defaultSystem', 'nes').trim() || 'nes';
}

export function tileSetSystemId(uri: vscode.Uri): string {
  return state?.get<string>(key(uri)) ?? defaultSystemId();
}

export async function setTileSetSystemId(uri: vscode.Uri, id: string): Promise<void> {
  await state?.update(key(uri), id === defaultSystemId() ? undefined : id);
}

/** Asks for a machine among those the designer knows; the NES alone when it cannot be asked. */
export async function chooseSystem(designer: { allSystems(): Promise<GraphicsSystem[]> }, title: string, current = defaultSystemId()): Promise<string | undefined> {
  let systems: GraphicsSystem[];
  try {
    systems = await designer.allSystems();
  } catch {
    return 'nes';
  }
  if (systems.length <= 1) {
    return systems[0]?.id ?? 'nes';
  }
  const picked = await vscode.window.showQuickPick(
    systems.map(s => ({
      label: s.displayName,
      description: s.id + (s.id === current ? ' · current' : ''),
      detail: s.tileWidth + 'x' + s.tileHeight + ' tiles, ' + (1 << s.bitsPerPixel) + ' colours per tile, ' + s.masterPalette.length + ' colours',
      id: s.id
    })),
    { title, placeHolder: 'Machine' });
  return picked?.id;
}
