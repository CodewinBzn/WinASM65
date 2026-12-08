import { EntitySize, PaletteAsset } from './assets.js';
import { GraphicsSystem } from './system.js';

/**
 * The messages between the extension host and an editor's webview.
 *
 * The host owns the file: a JSON asset is the text of its TextDocument, a tile
 * set the bytes of its CustomDocument. A webview shows what the host sends and
 * answers an edit with the whole new asset (or the whole new tile data): the
 * host turns it into one undoable change. Strokes are drawn locally while the
 * mouse is down and sent once, when it is released, so one stroke is one undo
 * step. The host does not echo an edit back to the webview it came from.
 */

export type EditorKind = 'palette' | 'tiles' | 'screen' | 'map' | 'metasprite' | 'entities';

/** A picture the designer rendered (a map, a screen, a metasprite), with the origin of a metasprite. */
export interface SceneImage {
  /** PNG, base64. */
  png: string;
  width: number;
  height: number;
  originX: number;
  originY: number;
}

/** What the entity editor draws under and as the entities, rendered from the files the asset names. */
export interface EntityScene {
  background?: SceneImage;
  /** By metasprite name. */
  sprites: Record<string, SceneImage>;
  /** Metasprite names of the sprite file, for the types' choice. */
  metasprites: string[];
  errors: string[];
}

/** A tile set a JSON asset names, resolved and read by the host. */
export interface ChrResource {
  /** As the asset names it. */
  path: string;
  /** The tile data, or undefined when it cannot be read. */
  data?: number[];
  error?: string;
}

/** A palette file an asset names (or the tile editor shows its tiles in). */
export interface PaletteResource {
  path: string;
  asset?: PaletteAsset;
  error?: string;
}

/** Host → webview. */
export type HostMessage =
  /** First message, answering `ready`: the machine and the file. */
  | { type: 'init'; kind: EditorKind; system: GraphicsSystem; fileName: string; systemNote?: string }
  /** The JSON asset as the document now holds it; `error` when the text is not a usable asset. */
  | { type: 'asset'; asset?: unknown; error?: string }
  /** The tile set's bytes (tile editor). */
  | { type: 'chr'; data: number[] }
  /** The files the asset refers to, read again whenever they change on disk or in an editor. */
  | { type: 'resources'; chr?: ChrResource; palettes?: PaletteResource }
  /** The palette files of the workspace (tile editor's display palette). */
  | { type: 'paletteFiles'; files: Array<{ path: string; label: string }> }
  /** The palette to show tiles in (tile editor), undefined for greys. */
  | { type: 'displayPalette'; palettes?: PaletteResource }
  /** A one-line message for the status area. */
  | { type: 'notice'; text: string; level: 'info' | 'error' }
  /** The Live toggle: whether it can be used (a WinASM65 debug session runs), whether it is on, and its tooltip. */
  | { type: 'live'; state: LiveState }
  | { type: 'selectTile'; tile: number }
  /** Entity editor: the background and the metasprites, rendered by the designer. */
  | { type: 'scene'; scene: EntityScene }
  /** Entity editor: the size of the export, or why it cannot be measured. */
  | { type: 'size'; size?: EntitySize; error?: string };

/** What the Live toggle of an editor shows. */
export interface LiveState {
  /** A debug session can take this editor's data. */
  available: boolean;
  /** Edits are being written into the running machine. */
  on: boolean;
  /** The tooltip: what Live does here, or why it cannot. */
  title: string;
}

/** Webview → host. */
export type WebviewMessage =
  | { type: 'ready' }
  /** A JSON asset edited: the whole new asset. */
  | { type: 'edit'; label: string; asset: unknown }
  /** A tile set edited: the whole new data (it may have grown). */
  | { type: 'chrEdit'; label: string; data: number[] }
  /** Tile editor: show the tiles in this palette file (workspace-relative path), or greys. */
  | { type: 'choosePalette'; path?: string }
  /** Ask the host to let the user choose a file for a field of the asset (`chr`, `palettes`). */
  | { type: 'chooseFile'; field: ChooseField }
  /** Open a file the asset names, in its own editor. */
  | { type: 'openFile'; path: string; tile?: number }
  /** Open the asset as text. */
  | { type: 'openAsText' }
  /** Turn the Live preview on or off. */
  | { type: 'live'; on: boolean }
  /** Run "Import PNG…" with this editor's folder and tile set preselected. */
  | { type: 'importPng' };

/** A file an asset names that the host lets the user choose. */
export type ChooseField = 'chr' | 'palettes' | 'background' | 'sprites';
