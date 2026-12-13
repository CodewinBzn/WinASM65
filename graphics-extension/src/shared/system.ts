/**
 * A machine's video hardware as the designer's `describe` request reports it
 * (WinASM65.Graphics GraphicsJson.Describe). The editors size and colour
 * everything from it rather than from NES constants.
 */
export interface GraphicsSystem {
  id: string;
  displayName: string;
  tileWidth: number;
  tileHeight: number;
  bitsPerPixel: number;
  bytesPerTile: number;
  maxTiles: number;
  colorsPerPalette: number;
  backgroundPaletteCount: number;
  spritePaletteCount: number;
  screenWidthTiles: number;
  screenHeightTiles: number;
  attributeBlockWidth: number;
  attributeBlockHeight: number;
  spritesPerScanline: number;
  /** "#RRGGBB" per master palette index. */
  masterPalette: string[];
  /** The master indexes worth choosing (the others repeat black or upset televisions). */
  selectableColors: number[];
  /** Where a pixel's colour comes from: 'palettes' (NES), 'cells' (C64) or 'artifact' (Apple II). Absent from older designers. */
  colorModel?: string;
  /** 'tiles' (NES), 'bitmap' (C64) or 'software' (Apple II). */
  spriteModel?: string;
  /** Width of a tile pixel in screen pixels (2: wide multicolour pixels). */
  pixelAspect?: number;
  /** Values a screen attribute takes: background palettes (NES) or cell colours (C64: 16). */
  attributeValueCount?: number;
  /** How a tile is stored (see chr.ts); planar-sequential when absent. */
  tileLayout?: string;
  /** The palettes in memory order, as the palette editor groups them. */
  paletteGroups?: PaletteGroup[];
  /** The tile mode this system draws in (c64:multicolor → 'multicolor'), and every mode of the machine. */
  tileMode?: string;
  tileModes?: TileMode[];
  /** 'tiles', or 'bitmap' when the video hardware reads pixels (Apple II). */
  screenModel?: string;
  /** For the artifact colour model (Apple II): per colour group the colour of a lone lit pixel in an even then odd column; lit pairs are white. */
  artifact?: { colors: [number, number][]; white: number; black: number };
}

/** One way a machine stores tiles (WinASM65.Graphics TileMode); width is the pixels stored. */
export interface TileMode {
  name: string;
  bpp: number;
  layout: string;
  width: number;
  height: number;
  bytes: number;
  pixelAspect: number;
  /** Per colour index: 'transparent', 'cell' or 'register:N'. Absent: the palette's colours (NES). */
  colorSources?: string[];
  cellMask?: number;
  /** A cell colour bit that switches this mode on per cell; cells without it use `otherwise`. */
  cellModeBit?: number;
  otherwise?: string;
}

/** The system's own tile mode, when the designer describes modes. */
export function currentMode(system: GraphicsSystem): TileMode | undefined {
  return system.tileModes?.find(m => m.name === system.tileMode);
}

/** The system reading its tile bytes in another mode (a C64 hires cell on a multicolour screen). */
export function inMode(system: GraphicsSystem, mode: TileMode): GraphicsSystem {
  return {
    ...system, tileWidth: mode.width, tileHeight: mode.height, bitsPerPixel: mode.bpp, tileLayout: mode.layout,
    bytesPerTile: mode.bytes, pixelAspect: mode.pixelAspect, tileMode: mode.name
  };
}

/** Width of a tile on screen: its pixels times their width (8 for a C64 multicolour tile of 4). */
export function cellWidth(system: GraphicsSystem): number {
  return system.tileWidth * (system.pixelAspect ?? 1);
}

/** Palettes of one kind, one after the other in palette memory. */
export interface PaletteGroup {
  name: string;
  /** 'background', 'sprite' or 'shared' (a colour register). */
  kind: string;
  count: number;
  address?: string;
}

/** Whether a pixel's colour comes from its cell (C64) rather than from a palette per block. */
export function cellColours(system: GraphicsSystem): boolean {
  return system.colorModel === 'cells';
}

/** Values a screen attribute can take: a background palette, or a cell colour. */
export function attributeCount(system: GraphicsSystem): number {
  return system.attributeValueCount ?? system.backgroundPaletteCount;
}

/** The palette groups, background then sprites when the designer does not say. */
export function paletteGroups(system: GraphicsSystem): PaletteGroup[] {
  return system.paletteGroups ?? [
    { name: 'Background', kind: 'background', count: system.backgroundPaletteCount },
    { name: 'Sprites', kind: 'sprite', count: system.spritePaletteCount }
  ];
}

/**
 * The NES as the designer described it when this extension was written: what
 * the editors use when the designer cannot be started, so that a tile set can
 * still be drawn.
 */
export const NES_FALLBACK: GraphicsSystem = {
  id: 'nes',
  displayName: 'Nintendo Entertainment System',
  tileWidth: 8,
  tileHeight: 8,
  bitsPerPixel: 2,
  bytesPerTile: 16,
  maxTiles: 256,
  colorsPerPalette: 4,
  backgroundPaletteCount: 4,
  spritePaletteCount: 4,
  screenWidthTiles: 32,
  screenHeightTiles: 30,
  attributeBlockWidth: 2,
  attributeBlockHeight: 2,
  spritesPerScanline: 8,
  colorModel: 'palettes',
  spriteModel: 'tiles',
  pixelAspect: 1,
  masterPalette: [
    '#7C7C7C', '#0000FC', '#0000BC', '#4428BC', '#940084', '#A80020', '#A81000', '#881400',
    '#503000', '#007800', '#006800', '#005800', '#004058', '#000000', '#000000', '#000000',
    '#BCBCBC', '#0078F8', '#0058F8', '#6844FC', '#D800CC', '#E40058', '#F83800', '#E45C10',
    '#AC7C00', '#00B800', '#00A800', '#00A844', '#008888', '#000000', '#000000', '#000000',
    '#F8F8F8', '#3CBCFC', '#6888FC', '#9878F8', '#F878F8', '#F85898', '#F87858', '#FCA044',
    '#F8B800', '#B8F818', '#58D854', '#58F898', '#00E8D8', '#787878', '#000000', '#000000',
    '#FCFCFC', '#A4E4FC', '#B8B8F8', '#D8B8F8', '#F8B8F8', '#F8A4C0', '#F0D0B0', '#FCE0A8',
    '#F8D878', '#D8F878', '#B8F8B8', '#B8F8D8', '#00FCFC', '#F8D8F8', '#000000', '#000000'
  ],
  selectableColors: [
    0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27, 28,
    32, 33, 34, 35, 36, 37, 38, 39, 40, 41, 42, 43, 44, 45, 48, 49, 50, 51, 52, 53, 54, 55, 56, 57, 58, 59, 60, 61
  ]
};

/** Colours a pixel of a tile can take: 4 on the NES. */
export function colorsPerTile(system: GraphicsSystem): number {
  return 1 << system.bitsPerPixel;
}

/** Attribute blocks across a screen (16 on the NES). */
export function attributeColumns(system: GraphicsSystem): number {
  return Math.ceil(system.screenWidthTiles / system.attributeBlockWidth);
}

/** Attribute blocks down a screen (15 on the NES). */
export function attributeRows(system: GraphicsSystem): number {
  return Math.ceil(system.screenHeightTiles / system.attributeBlockHeight);
}

/** Pixel width of a screen. */
export function screenWidth(system: GraphicsSystem): number {
  return system.screenWidthTiles * cellWidth(system);
}

/** Pixel height of a screen. */
export function screenHeight(system: GraphicsSystem): number {
  return system.screenHeightTiles * system.tileHeight;
}

/** [r, g, b] of a "#RRGGBB" colour. */
export function rgbOf(hex: string): [number, number, number] {
  const value = parseInt(hex.replace('#', ''), 16) || 0;
  return [(value >> 16) & 0xff, (value >> 8) & 0xff, value & 0xff];
}

/** "$0F": a master palette index or a tile index as 6502 people write them. */
export function hex2(value: number): string {
  return '$' + (value & 0xff).toString(16).toUpperCase().padStart(2, '0');
}

/** The four greys a tile set is drawn in without a palette file (as the designer's renderer). */
export const GREYS = ['#000000', '#555555', '#AAAAAA', '#FFFFFF'];

/** Greys for any number of colours per tile, spread as the designer's renderer does. */
export function greys(count: number): string[] {
  const result: string[] = [];
  for (let c = 0; c < count; c++) {
    result.push(GREYS[Math.min(Math.floor(c * (GREYS.length - 1) / Math.max(1, count - 1)), GREYS.length - 1)]);
  }
  return result;
}

/**
 * The 64 colours of an emulator's palette file (.pal: 64 RGB triplets, 192
 * bytes; files of 512 or 1536 bytes, with the emphasis variants or 8 copies,
 * give their first 64), as the "#RRGGBB" strings of a system's master palette.
 * Undefined when the file is too short.
 */
export function masterPaletteFromPal(bytes: ArrayLike<number>, count = 64): string[] | undefined {
  if (bytes.length < count * 3) return undefined;
  const colours: string[] = [];
  for (let i = 0; i < count; i++) {
    let hex = '#';
    for (let c = 0; c < 3; c++) hex += (bytes[i * 3 + c] & 0xFF).toString(16).toUpperCase().padStart(2, '0');
    colours.push(hex);
  }
  return colours;
}
