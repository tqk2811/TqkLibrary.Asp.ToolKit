using System.Buffers.Binary;

using TqkLibrary.Asp.ToolKit.Captcha.Fonts.Models;

namespace TqkLibrary.Asp.ToolKit.Captcha.Fonts;

/// <summary>Reads the OpenType <c>COLR</c> (version 0) and <c>CPAL</c> tables: the layers of every color glyph, with the alpha of palette 0.</summary>
internal static class ColorTableParser
{
    private const int ForegroundColor = 0xFFFF;

    /// <exception cref="InvalidDataException">A table is truncated, inconsistent or of another version.</exception>
    public static IReadOnlyDictionary<ushort, IReadOnlyList<ColorLayer>> Parse(ReadOnlySpan<byte> colr, ReadOnlySpan<byte> cpal)
    {
        var alphas = ReadAlphas(cpal);

        if (U16(colr, 0) != 0)
            throw new InvalidDataException("Only COLR version 0 is supported.");
        int baseCount = U16(colr, 2), layerCount = U16(colr, 12);
        var baseRecords = Slice(colr, U32(colr, 4), baseCount * 6L);
        var layerRecords = Slice(colr, U32(colr, 8), layerCount * 4L);

        var glyphs = new Dictionary<ushort, IReadOnlyList<ColorLayer>>(baseCount);
        for (var i = 0; i < baseCount; i++)
        {
            var record = baseRecords.Slice(i * 6, 6);
            int first = U16(record, 2), count = U16(record, 4);
            if (first + count > layerCount)
                throw new InvalidDataException("A COLR glyph points outside the layer list.");

            var layers = new ColorLayer[count];
            for (var l = 0; l < count; l++)
            {
                var layer = layerRecords.Slice((first + l) * 4, 4);
                var color = U16(layer, 2);
                if (color != ForegroundColor && color >= alphas.Length)
                    throw new InvalidDataException("A COLR layer points outside the palette.");
                layers[l] = new ColorLayer(U16(layer, 0), color == ForegroundColor ? byte.MaxValue : alphas[color]);
            }
            glyphs[U16(record, 0)] = layers;
        }
        return glyphs;
    }

    /// <summary>Alpha of every entry of the first palette.</summary>
    private static byte[] ReadAlphas(ReadOnlySpan<byte> cpal)
    {
        int entryCount = U16(cpal, 2), paletteCount = U16(cpal, 4), recordCount = U16(cpal, 6);
        if (paletteCount == 0)
            throw new InvalidDataException("CPAL has no palette.");
        var records = Slice(cpal, U32(cpal, 8), recordCount * 4L);
        int first = U16(cpal, 12);
        if (first + entryCount > recordCount)
            throw new InvalidDataException("The CPAL palette points outside the color records.");

        var alphas = new byte[entryCount];
        for (var i = 0; i < entryCount; i++)
            alphas[i] = records[(first + i) * 4 + 3]; // a color record is blue, green, red, alpha
        return alphas;
    }

    private static ReadOnlySpan<byte> Slice(ReadOnlySpan<byte> table, long offset, long length)
    {
        if (offset + length > table.Length)
            throw new InvalidDataException("A font color table is truncated.");
        return table.Slice((int)offset, (int)length);
    }

    private static ushort U16(ReadOnlySpan<byte> table, int offset) => BinaryPrimitives.ReadUInt16BigEndian(Slice(table, offset, 2));

    private static uint U32(ReadOnlySpan<byte> table, int offset) => BinaryPrimitives.ReadUInt32BigEndian(Slice(table, offset, 4));
}
