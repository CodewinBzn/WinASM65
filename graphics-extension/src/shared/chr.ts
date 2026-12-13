import { GraphicsSystem } from './system.js';

/**
 * Tile data in the machine's own bytes, as a .chr file holds it, in the layout
 * the machine's description names (`tileLayout`, as the designer's TileCodec):
 *
 * - planar-sequential: every row of plane 0, then of plane 1 (NES: 16 bytes);
 * - planar-interleaved: per row, plane 0 then plane 1 (Game Boy, SNES 2bpp);
 * - planar-row: per row, one byte of each plane (Master System);
 * - packed: pixels side by side, `bitsPerPixel` bits each (C64);
 * - apple2-hires: 7 pixels per byte, leftmost in bit 0, bit 7 the colour group.
 * - apple2-lores: two blocks per byte (top half low nybble), one byte per 7 pixels across.
 *
 * Elsewhere the leftmost pixel is the most significant bit. Pixels are colour
 * indexes, row-major, `tileWidth * tileHeight` of them.
 */

/** Whole tiles in the data. */
export function tileCount(system: GraphicsSystem, data: ArrayLike<number>): number {
  return Math.floor(data.length / system.bytesPerTile);
}

function layoutOf(system: GraphicsSystem): string {
  return system.tileLayout ?? 'planar-sequential';
}

/** Offset in a tile of the first byte of a row of a plane, for the planar layouts. */
function planeByte(system: GraphicsSystem, layout: string, plane: number, y: number): number {
  const row = Math.ceil(system.tileWidth / 8);
  const bpp = system.bitsPerPixel;
  const height = system.tileHeight;
  switch (layout) {
    case 'planar-interleaved': {
      const pair = Math.floor(plane / 2);
      const planesInPair = Math.min(2, bpp - pair * 2);
      return (pair * height * 2 + y * planesInPair + (plane % 2)) * row;
    }
    case 'planar-row':
      return (y * bpp + plane) * row;
    default:
      return (plane * height + y) * row;
  }
}

/** The pixels of the tile at an index; a blank tile past the end of the data. */
export function decodeTile(system: GraphicsSystem, data: ArrayLike<number>, index: number): Uint8Array {
  const { tileWidth: width, tileHeight: height, bitsPerPixel: bpp } = system;
  const pixels = new Uint8Array(width * height);
  const offset = index * system.bytesPerTile;
  if (index < 0 || offset + system.bytesPerTile > data.length) {
    return pixels;
  }
  const layout = layoutOf(system);
  const mask = (1 << bpp) - 1;
  for (let y = 0; y < height; y++) {
    for (let x = 0; x < width; x++) {
      let colour = 0;
      if (layout === 'apple2-lores') {
        const value = data[offset + Math.floor(x / 7)];
        colour = (y < height / 2 ? value : value >> 4) & 15;
      } else if (layout === 'apple2-hires') {
        const value = data[offset + y * Math.ceil(width / 7) + Math.floor(x / 7)];
        colour = ((value >> (x % 7)) & 1) | (value & 0x80 ? 2 : 0);
      } else if (layout === 'packed') {
        const bit = x * bpp;
        const value = data[offset + y * Math.ceil(width * bpp / 8) + (bit >> 3)];
        colour = (value >> (8 - bpp - (bit & 7))) & mask;
      } else {
        for (let p = 0; p < bpp; p++) {
          colour |= ((data[offset + planeByte(system, layout, p, y) + (x >> 3)] >> (7 - (x & 7))) & 1) << p;
        }
      }
      pixels[y * width + x] = colour;
    }
  }
  return pixels;
}

/** The bytes of a tile. */
export function encodeTile(system: GraphicsSystem, pixels: ArrayLike<number>): Uint8Array {
  const { tileWidth: width, tileHeight: height, bitsPerPixel: bpp } = system;
  if (pixels.length !== width * height) {
    throw new RangeError('a tile is ' + width * height + ' pixels, not ' + pixels.length);
  }
  const bytes = new Uint8Array(system.bytesPerTile);
  const layout = layoutOf(system);
  const mask = (1 << bpp) - 1;
  for (let y = 0; y < height; y++) {
    for (let x = 0; x < width; x++) {
      const colour = pixels[y * width + x] & mask;
      if (layout === 'apple2-lores') {
        if (x % 7 === 0 && (y === 0 || y === height / 2)) bytes[Math.floor(x / 7)] |= (colour & 15) << (y === 0 ? 0 : 4);
      } else if (layout === 'apple2-hires') {
        const b = y * Math.ceil(width / 7) + Math.floor(x / 7);
        if (colour & 1) bytes[b] |= 1 << (x % 7);
        if (colour & 2) bytes[b] |= 0x80;
      } else if (layout === 'packed') {
        const bit = x * bpp;
        bytes[y * Math.ceil(width * bpp / 8) + (bit >> 3)] |= colour << (8 - bpp - (bit & 7));
      } else {
        for (let p = 0; p < bpp; p++) {
          if ((colour >> p) & 1) {
            bytes[planeByte(system, layout, p, y) + (x >> 3)] |= 0x80 >> (x & 7);
          }
        }
      }
    }
  }
  return bytes;
}

/**
 * Writes a tile into the data, in place. The data must already hold it: grow
 * it first with {@link withTileCount}.
 */
export function writeTile(system: GraphicsSystem, data: Uint8Array, index: number, pixels: ArrayLike<number>): void {
  const offset = index * system.bytesPerTile;
  if (index < 0 || offset + system.bytesPerTile > data.length) {
    throw new RangeError('tile ' + index + ' is beyond the ' + tileCount(system, data) + ' tiles of the data');
  }
  data.set(encodeTile(system, pixels), offset);
}

/** The data grown with blank tiles to hold at least a number of tiles (never shrunk); the same array when it already does. */
export function withTileCount(system: GraphicsSystem, data: Uint8Array, count: number): Uint8Array {
  const needed = count * system.bytesPerTile;
  if (data.length >= needed) {
    return data;
  }
  const grown = new Uint8Array(needed);
  grown.set(data);
  return grown;
}

/** The colour of one pixel of a tile. */
export function getPixel(system: GraphicsSystem, data: ArrayLike<number>, index: number, x: number, y: number): number {
  return decodeTile(system, data, index)[y * system.tileWidth + x];
}

/** Sets one pixel of a tile, in place. */
export function setPixel(system: GraphicsSystem, data: Uint8Array, index: number, x: number, y: number, colour: number): void {
  const pixels = decodeTile(system, data, index);
  pixels[y * system.tileWidth + x] = colour;
  writeTile(system, data, index, pixels);
}

// Operations on the pixels of one tile (or of any width x height block).

export function flipH(pixels: ArrayLike<number>, width: number, height: number): Uint8Array {
  const out = new Uint8Array(width * height);
  for (let y = 0; y < height; y++) {
    for (let x = 0; x < width; x++) {
      out[y * width + x] = pixels[y * width + (width - 1 - x)];
    }
  }
  return out;
}

export function flipV(pixels: ArrayLike<number>, width: number, height: number): Uint8Array {
  const out = new Uint8Array(width * height);
  for (let y = 0; y < height; y++) {
    for (let x = 0; x < width; x++) {
      out[y * width + x] = pixels[(height - 1 - y) * width + x];
    }
  }
  return out;
}

/** A quarter turn clockwise; the block must be square. */
export function rotateClockwise(pixels: ArrayLike<number>, size: number): Uint8Array {
  const out = new Uint8Array(size * size);
  for (let y = 0; y < size; y++) {
    for (let x = 0; x < size; x++) {
      // The pixel at (x, y) goes to (size - 1 - y, x).
      out[x * size + (size - 1 - y)] = pixels[y * size + x];
    }
  }
  return out;
}

/** Flood fill (4-connected) from a pixel, in place; whether anything changed. */
export function floodFill(pixels: Uint8Array, width: number, height: number, x: number, y: number, colour: number): boolean {
  const target = pixels[y * width + x];
  if (target === colour) {
    return false;
  }
  const stack: number[] = [y * width + x];
  while (stack.length > 0) {
    const at = stack.pop()!;
    if (pixels[at] !== target) {
      continue;
    }
    pixels[at] = colour;
    const px = at % width;
    const py = (at - px) / width;
    if (px > 0) stack.push(at - 1);
    if (px < width - 1) stack.push(at + 1);
    if (py > 0) stack.push(at - width);
    if (py < height - 1) stack.push(at + width);
  }
  return true;
}

/** The points of a line, ends included (Bresenham). */
export function linePoints(x0: number, y0: number, x1: number, y1: number): Array<[number, number]> {
  const points: Array<[number, number]> = [];
  const dx = Math.abs(x1 - x0);
  const dy = -Math.abs(y1 - y0);
  const sx = x0 < x1 ? 1 : -1;
  const sy = y0 < y1 ? 1 : -1;
  let error = dx + dy;
  let x = x0;
  let y = y0;
  for (;;) {
    points.push([x, y]);
    if (x === x1 && y === y1) {
      break;
    }
    const e2 = 2 * error;
    if (e2 >= dy) {
      error += dy;
      x += sx;
    }
    if (e2 <= dx) {
      error += dx;
      y += sy;
    }
  }
  return points;
}

/** The points of a rectangle's outline, or of the whole rectangle when filled. */
export function rectanglePoints(x0: number, y0: number, x1: number, y1: number, filled: boolean): Array<[number, number]> {
  const points: Array<[number, number]> = [];
  const left = Math.min(x0, x1);
  const right = Math.max(x0, x1);
  const top = Math.min(y0, y1);
  const bottom = Math.max(y0, y1);
  for (let y = top; y <= bottom; y++) {
    for (let x = left; x <= right; x++) {
      if (filled || y === top || y === bottom || x === left || x === right) {
        points.push([x, y]);
      }
    }
  }
  return points;
}
