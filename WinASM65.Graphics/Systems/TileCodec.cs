using System;

namespace WinASM65.Graphics.Systems
{
    /// <summary>
    /// Tiles to bytes and back for the layouts a description can name. Pixels are
    /// colour indexes, row-major; within a byte the leftmost pixel is the most
    /// significant bit, except for <see cref="Apple2Hires"/>.
    /// </summary>
    public static class TileCodec
    {
        /// <summary>Pixels side by side in a row's bytes (C64, 1bpp fonts).</summary>
        public const string Packed = "packed";

        /// <summary>Every row of plane 0, then every row of plane 1... (NES).</summary>
        public const string PlanarSequential = "planar-sequential";

        /// <summary>Per row, plane 0 then plane 1 (Game Boy, SNES 2bpp).</summary>
        public const string PlanarInterleaved = "planar-interleaved";

        /// <summary>Per row, one byte of each of the planes (Master System, 4bpp).</summary>
        public const string PlanarRow = "planar-row";

        /// <summary>Apple II hi-res: 7 pixels per byte, leftmost in bit 0; bit 7 chooses the colour group.</summary>
        public const string Apple2Hires = "apple2-hires";

        /// <summary>
        /// Apple II lo-res: a text cell of two blocks, one byte per 7 pixels across;
        /// the top half of the tile is the low nybble, the bottom half the high one.
        /// A block takes the colour of its top left pixel.
        /// </summary>
        public const string Apple2Lores = "apple2-lores";

        public static bool IsKnown(string layout)
        {
            return layout == Packed || layout == PlanarSequential || layout == PlanarInterleaved
                || layout == PlanarRow || layout == Apple2Hires || layout == Apple2Lores;
        }

        /// <summary>Bytes one row of a tile takes in one plane.</summary>
        private static int RowBytes(int width) { return (width + 7) / 8; }

        public static int BytesPerTile(string layout, int width, int height, int bpp)
        {
            if (layout == Apple2Hires)
                return height * ((width + 6) / 7);
            if (layout == Apple2Lores)
                return (width + 6) / 7;
            if (layout == Packed)
                return height * ((width * bpp + 7) / 8);
            return height * RowBytes(width) * bpp;
        }

        public static byte[] Encode(string layout, int width, int height, int bpp, byte[] pixels)
        {
            if (pixels == null || pixels.Length != width * height)
                throw new ArgumentException("a tile is " + (width * height) + " pixels", nameof(pixels));
            byte[] data = new byte[BytesPerTile(layout, width, height, bpp)];
            int mask = (1 << bpp) - 1;
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    int colour = pixels[y * width + x] & mask;
                    if (layout == Apple2Lores)
                    {
                        if (x % 7 == 0 && (y == 0 || y == height / 2))
                            data[x / 7] |= (byte)((colour & 15) << (y == 0 ? 0 : 4));
                        continue;
                    }
                    if (layout == Apple2Hires)
                    {
                        // Bit 0 is the pixel; bit 1 is the colour group, which the
                        // whole byte shares (bit 7).
                        int b = y * ((width + 6) / 7) + x / 7;
                        if ((colour & 1) != 0)
                            data[b] |= (byte)(1 << (x % 7));
                        if ((colour & 2) != 0)
                            data[b] |= 0x80;
                        continue;
                    }
                    if (layout == Packed)
                    {
                        int bit = x * bpp;
                        int b = y * ((width * bpp + 7) / 8) + bit / 8;
                        int shift = 8 - bpp - bit % 8;
                        data[b] |= (byte)(colour << shift);
                        continue;
                    }
                    for (int plane = 0; plane < bpp; plane++)
                    {
                        if (((colour >> plane) & 1) == 0)
                            continue;
                        int b = PlaneByte(layout, width, height, bpp, plane, y) + x / 8;
                        data[b] |= (byte)(0x80 >> (x % 8));
                    }
                }
            }
            return data;
        }

        public static byte[] Decode(string layout, int width, int height, int bpp, byte[] data, int offset)
        {
            int length = BytesPerTile(layout, width, height, bpp);
            if (data == null || offset < 0 || offset + length > data.Length)
                throw new ArgumentOutOfRangeException(nameof(offset), "a tile is " + length + " bytes");
            byte[] pixels = new byte[width * height];
            int mask = (1 << bpp) - 1;
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    int colour = 0;
                    if (layout == Apple2Lores)
                    {
                        int value = data[offset + x / 7];
                        colour = (y < height / 2 ? value : value >> 4) & 15;
                    }
                    else if (layout == Apple2Hires)
                    {
                        int value = data[offset + y * ((width + 6) / 7) + x / 7];
                        colour = ((value >> (x % 7)) & 1) | ((value & 0x80) != 0 ? 2 : 0);
                    }
                    else if (layout == Packed)
                    {
                        int bit = x * bpp;
                        int value = data[offset + y * ((width * bpp + 7) / 8) + bit / 8];
                        colour = (value >> (8 - bpp - bit % 8)) & mask;
                    }
                    else
                    {
                        for (int plane = 0; plane < bpp; plane++)
                        {
                            int value = data[offset + PlaneByte(layout, width, height, bpp, plane, y) + x / 8];
                            colour |= ((value >> (7 - x % 8)) & 1) << plane;
                        }
                    }
                    pixels[y * width + x] = (byte)colour;
                }
            }
            return pixels;
        }

        /// <summary>Offset of the first byte of a row of a plane.</summary>
        private static int PlaneByte(string layout, int width, int height, int bpp, int plane, int y)
        {
            int row = RowBytes(width);
            switch (layout)
            {
                case PlanarSequential:
                    return (plane * height + y) * row;
                case PlanarInterleaved:
                    // Planes go by pairs: rows of planes 0-1 interleaved, then of 2-3.
                {
                    int pair = plane / 2;
                    int planesInPair = Math.Min(2, bpp - pair * 2);
                    return (pair * height * 2 + y * planesInPair + plane % 2) * row;
                }
                case PlanarRow:
                    return (y * bpp + plane) * row;
                default:
                    throw new ArgumentException("unknown tile layout " + layout);
            }
        }
    }
}
