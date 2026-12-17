import { GraphicsSystem, attributeColumns, attributeRows } from './system.js';

/**
 * The asset files, as WinASM65.Graphics reads and writes them (Assets/*.cs).
 * Every JSON asset has `version` 1 and the `system` it is drawn for; paths
 * (`chr`, `palettes`) are relative to the asset's own folder.
 */

export const ASSET_VERSION = 1;

export type AssetKind = 'chr' | 'palette' | 'metasprite' | 'screen' | 'map' | 'entities';

export const EXTENSIONS: Record<AssetKind, string> = {
  chr: '.chr',
  palette: '.pal.json',
  metasprite: '.msprite.json',
  screen: '.screen.json',
  map: '.map.json',
  entities: '.entities.json'
};

/** The kind of an asset file from its name, or undefined. */
export function kindOf(fileName: string): AssetKind | undefined {
  const name = fileName.toLowerCase();
  for (const kind of ['palette', 'metasprite', 'screen', 'map', 'entities', 'chr'] as AssetKind[]) {
    if (name.endsWith(EXTENSIONS[kind])) {
      return kind;
    }
  }
  return undefined;
}

export interface PaletteEntry {
  name: string;
  /** Master palette indexes, colour 0 first. */
  colors: number[];
}

/** `*.pal.json`: the background palettes, then the sprite palettes. */
/** Colours first..last of a palette turned round by one every `frames` frames. */
export interface PaletteCycle {
  name: string;
  palette: number;
  first: number;
  last: number;
  frames: number;
}

export interface PaletteAsset {
  version: number;
  system: string;
  name: string;
  prefix: string;
  palettes: PaletteEntry[];
  cycles?: PaletteCycle[];
}

/** A palette's colours after a number of steps of a cycle: each takes the colour of the one before it, the first that of the last. */
export function cycledColours(colours: number[], cycle: PaletteCycle, steps: number): number[] {
  const out = colours.slice();
  const count = cycle.last - cycle.first + 1;
  if (count < 2) return out;
  const shift = ((steps % count) + count) % count;
  for (let i = 0; i < count; i++) {
    out[cycle.first + (i + shift) % count] = colours[cycle.first + i];
  }
  return out;
}

/** `*.screen.json`: a tile per cell and a background palette per attribute block, both row-major. */
export interface ScreenAsset {
  version: number;
  system: string;
  chr?: string;
  palettes?: string;
  prefix: string;
  name: string;
  /** `none` or `rle`. */
  compression: string;
  tiles: number[];
  attributes: number[];
}

/**
 * A value of an entity field or a type id: a number, the name of one of the
 * field's values, or a symbol the game defines (written as is by the export).
 */
export type EntityValueText = number | string;

export interface EntityField {
  name: string;
  /** 1 to 16. */
  bits: number;
  default?: EntityValueText;
  values?: Array<{ name: string; value?: EntityValueText }>;
}

export interface EntityType {
  name: string;
  id?: EntityValueText;
  metasprite?: string;
  defaults?: Record<string, EntityValueText>;
}

export interface EntityInstance {
  type: string;
  x: number;
  y: number;
  values?: Record<string, EntityValueText>;
}

/** How the entities are laid out in ROM (EntityExport.cs). */
export interface EntityExport {
  table?: string;
  layout: string[];
  header?: string[];
  terminator?: number;
  grid: number;
  typeBits: number;
  xBits: number;
  yBits: number;
  order: 'none' | 'x' | 'y';
  position: 'absolute' | 'delta';
  groupBy?: string[];
  groupHeader?: string[];
  templates: boolean;
  split: 'none' | 'screen';
  emitConstants: boolean;
  pointerTable?: string;
  pointerIndex: number;
}

/** `*.entities.json`: entities placed on a level, with the types and fields the file declares. */
export interface EntityAsset {
  version: number;
  system: string;
  prefix: string;
  name: string;
  background?: string;
  sprites?: string;
  fields: EntityField[];
  types: EntityType[];
  entities: EntityInstance[];
  export: EntityExport;
}

/** What the export of an entity file takes, as the designer measures it. */
export interface EntitySize {
  entities: number;
  bytes: number;
  unpacked: number;
  layout: string;
}

export function blankEntities(system: GraphicsSystem, name: string, background?: string, sprites?: string): EntityAsset {
  return {
    version: ASSET_VERSION, system: system.id, prefix: '', name, background, sprites,
    fields: [],
    types: [{ name: 'thing' }],
    entities: [],
    export: {
      layout: ['type', 'x', 'y'], grid: 1, typeBits: 8, xBits: 8, yBits: 8, order: 'none', position: 'absolute',
      templates: false, split: 'none', emitConstants: true, pointerIndex: 0
    }
  };
}

/** Four tiles (top left, top right, bottom left, bottom right) and the background palette they share. */
export interface Metatile {
  name?: string;
  /** size x size tiles, row by row. */
  tiles: number[];
  palette: number;
  /** 4x4 metatiles only: a palette per 2x2 quarter (top left, top right, bottom left, bottom right). */
  palettes?: number[];
}

/** Tiles across and down a metatile. */
export type MetatileSize = 1 | 2 | 4;

/** `*.map.json`: metatile indexes on a grid of `width` x `height`, row-major. */
export interface MapAsset {
  version: number;
  system: string;
  chr?: string;
  palettes?: string;
  prefix: string;
  name: string;
  metatiles: Metatile[];
  /** 1, 2 or 4; absent means 2. */
  metatileSize?: MetatileSize;
  width: number;
  height: number;
  cells: number[];
}

export interface MetaspriteTile {
  x: number;
  y: number;
  tile: number;
  palette: number;
  flipH: boolean;
  flipV: boolean;
  behind: boolean;
}

/** A rectangle from a metasprite's origin: the box the game tests for collisions. */
export interface Hitbox {
  x: number;
  y: number;
  width: number;
  height: number;
}

export interface Metasprite {
  name: string;
  originX: number;
  originY: number;
  tiles: MetaspriteTile[];
  hitbox?: Hitbox;
}

/**
 * A metasprite shown for a number of frames. The optional fields change how it
 * is shown without changing it: moved from the origin (dx, dy), mirrored about
 * the origin (flipH, flipV), every tile in one sprite palette (palette).
 */
export interface AnimationFrame {
  metasprite: string;
  duration: number;
  dx?: number;
  dy?: number;
  flipH?: boolean;
  flipV?: boolean;
  palette?: number;
}

export interface MetaspriteAnimation {
  name: string;
  loop: boolean;
  frames: AnimationFrame[];
}

/** `*.msprite.json`: metasprites around their origins, and animations of them. */
export interface MetaspriteAsset {
  version: number;
  system: string;
  chr?: string;
  palettes?: string;
  prefix: string;
  metasprites: Metasprite[];
  animations: MetaspriteAnimation[];
}

/** One diagnostic of the designer: `{ severity, message, path ($.json.path), file }`. */
export interface AssetDiagnostic {
  severity: 'error' | 'warning';
  message: string;
  path: string;
  file?: string | null;
}

/** Every palette of the system set to one colour (as PaletteAsset.Blank). */
export function blankPalette(system: GraphicsSystem, name: string, color = 0x0f): PaletteAsset {
  const palettes: PaletteEntry[] = [];
  if ((system.colorModel ?? 'palettes') !== 'palettes' && system.paletteGroups) {
    // Colour registers (C64): one entry each, named after its group (as PaletteAsset.Blank).
    for (const group of system.paletteGroups) {
      for (let k = 0; k < group.count; k++) {
        palettes.push({
          name: (group.name || group.kind).toLowerCase().replace(/ /g, '_') + (group.count > 1 ? String(k) : ''),
          colors: new Array(system.colorsPerPalette).fill(color & (system.masterPalette.length - 1))
        });
      }
    }
    return { version: ASSET_VERSION, system: system.id, name, prefix: '', palettes };
  }
  for (let p = 0; p < system.backgroundPaletteCount + system.spritePaletteCount; p++) {
    const sprite = p >= system.backgroundPaletteCount;
    palettes.push({
      name: sprite ? 'sprite' + (p - system.backgroundPaletteCount) : 'bg' + p,
      colors: new Array(system.colorsPerPalette).fill(color)
    });
  }
  return { version: ASSET_VERSION, system: system.id, name, prefix: '', palettes };
}

/** A screen of tile 0 and palette 0 (as ScreenAsset.Blank). */
export function blankScreen(system: GraphicsSystem, name: string, chr?: string, palettes?: string): ScreenAsset {
  return {
    version: ASSET_VERSION,
    system: system.id,
    chr,
    palettes,
    prefix: '',
    name,
    compression: 'none',
    tiles: new Array(system.screenWidthTiles * system.screenHeightTiles).fill(0),
    attributes: new Array(attributeColumns(system) * attributeRows(system)).fill(0)
  };
}

/** The metatile size of a map: 2 when the file does not say. */
export function metatileSizeOf(map: MapAsset): MetatileSize {
  return map.metatileSize === 1 || map.metatileSize === 4 ? map.metatileSize : 2;
}

/** The palette of the tile at (column, row) inside a metatile. */
export function metatilePalette(m: Metatile | undefined, size: MetatileSize, column: number, row: number): number {
  if (!m) return 0;
  if (size === 4 && Array.isArray(m.palettes) && m.palettes.length === 4) return m.palettes[Math.floor(row / 2) * 2 + Math.floor(column / 2)];
  return m.palette;
}

/** Metatiles across and down one screen: 16 x 15 on the NES with 2x2 metatiles, 8 x 8 with 4x4. */
export function metatilesPerScreen(system: GraphicsSystem, size: MetatileSize = 2): { columns: number; rows: number } {
  return { columns: Math.ceil(system.screenWidthTiles / size), rows: Math.ceil(system.screenHeightTiles / size) };
}

/** A blank metatile of a size. */
export function blankMetatile(size: MetatileSize): Metatile {
  const m: Metatile = { tiles: new Array(size * size).fill(0), palette: 0 };
  if (size === 4) m.palettes = [0, 0, 0, 0];
  return m;
}

/** A map one screen big, of one blank metatile. */
export function blankMap(system: GraphicsSystem, name: string, chr?: string, palettes?: string, size: MetatileSize = 2): MapAsset {
  const screen = metatilesPerScreen(system, size);
  return {
    version: ASSET_VERSION,
    system: system.id,
    chr,
    palettes,
    prefix: '',
    name,
    metatiles: [{ name: 'blank', ...blankMetatile(size) }],
    ...(size === 2 ? {} : { metatileSize: size }),
    width: screen.columns,
    height: screen.rows,
    cells: new Array(screen.columns * screen.rows).fill(0)
  };
}

/** An empty metasprite file. */
export function blankMetasprites(system: GraphicsSystem, chr?: string, palettes?: string): MetaspriteAsset {
  return { version: ASSET_VERSION, system: system.id, chr, palettes, prefix: '', metasprites: [], animations: [] };
}

/**
 * A map resized to a new width and height, cells kept where they were (top
 * left anchored), new cells metatile 0.
 */
export function resizeMap(map: MapAsset, width: number, height: number): MapAsset {
  const cells: number[] = [];
  for (let row = 0; row < height; row++) {
    for (let column = 0; column < width; column++) {
      cells.push(column < map.width && row < map.height ? map.cells[row * map.width + column] ?? 0 : 0);
    }
  }
  return { ...map, width, height, cells };
}

/**
 * The same map with smaller metatiles (4 to 2, 4 to 1, 2 to 1): every
 * metatile is cut into pieces, equal pieces become one metatile, and the grid
 * grows by the ratio. Nothing is lost: the map looks the same.
 */
export function splitMetatiles(map: MapAsset, to: MetatileSize): MapAsset {
  const from = metatileSizeOf(map);
  if (to >= from) return map;
  const ratio = from / to;
  const metatiles: Metatile[] = [];
  const known = new Map<string, number>();
  const pieces: number[][] = map.metatiles.map(m => {
    const out: number[] = [];
    for (let py = 0; py < ratio; py++) {
      for (let px = 0; px < ratio; px++) {
        const tiles: number[] = [];
        for (let y = 0; y < to; y++) for (let x = 0; x < to; x++) tiles.push(m.tiles[(py * to + y) * from + px * to + x] ?? 0);
        const piece: Metatile = { tiles, palette: 0 };
        if (to === 2) piece.palette = metatilePalette(m, from, px * 2, py * 2);
        else piece.palette = metatilePalette(m, from, px, py);
        const key = tiles.join(',') + '/' + piece.palette;
        let index = known.get(key);
        if (index === undefined) {
          index = metatiles.length;
          known.set(key, index);
          metatiles.push(piece);
        }
        out.push(index);
      }
    }
    return out;
  });
  const width = map.width * ratio;
  const height = map.height * ratio;
  const cells: number[] = new Array(width * height).fill(0);
  for (let y = 0; y < map.height; y++) {
    for (let x = 0; x < map.width; x++) {
      const set = pieces[map.cells[y * map.width + x] ?? 0] ?? pieces[0];
      for (let py = 0; py < ratio; py++) for (let px = 0; px < ratio; px++) cells[(y * ratio + py) * width + x * ratio + px] = set[py * ratio + px];
    }
  }
  const next: MapAsset = { ...map, metatiles, width, height, cells };
  if (to === 2) delete next.metatileSize;
  else next.metatileSize = to;
  return next;
}

/**
 * A map without one of its metatiles: cells that used it take metatile 0 (or
 * the one that took its place), and the indexes after it move down by one.
 */
export function removeMetatile(map: MapAsset, index: number): MapAsset {
  const metatiles = map.metatiles.filter((_, i) => i !== index);
  const cells = map.cells.map(cell => (cell === index ? 0 : cell > index ? cell - 1 : cell));
  return { ...map, metatiles, cells };
}

/** Whether a frame shows its metasprite otherwise than as drawn. */
export function frameChangesSprite(frame: AnimationFrame): boolean {
  return (frame.dx ?? 0) !== 0 || (frame.dy ?? 0) !== 0 || frame.flipH === true || frame.flipV === true || frame.palette !== undefined;
}

/**
 * The metasprite as a frame shows it: moved, mirrored about the origin, in the
 * frame's palette (its origin then at 0, 0). The sprite itself when the frame
 * changes nothing. The same rule as the designer's MetaspriteAsset.Framed.
 */
export function framedMetasprite(sprite: Metasprite, frame: AnimationFrame, tileWidth: number, tileHeight: number): Metasprite {
  if (!frameChangesSprite(frame)) return sprite;
  const flipH = frame.flipH === true;
  const flipV = frame.flipV === true;
  return {
    name: sprite.name,
    originX: 0,
    originY: 0,
    hitbox: sprite.hitbox,
    tiles: sprite.tiles.map(tile => {
      let dx = tile.x - sprite.originX;
      let dy = tile.y - sprite.originY;
      if (flipH) dx = -dx - tileWidth;
      if (flipV) dy = -dy - tileHeight;
      return {
        ...tile,
        x: dx + (frame.dx ?? 0),
        y: dy + (frame.dy ?? 0),
        palette: frame.palette ?? tile.palette,
        flipH: tile.flipH !== flipH,
        flipV: tile.flipV !== flipV
      };
    })
  };
}
