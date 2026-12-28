// Sovereign Engine
// Copyright (c) 2026 opticfluorine
//
// This program is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.
//
// This program is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of
// MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
// GNU General Public License for more details.
//
// You should have received a copy of the GNU General Public License
// along with this program.  If not, see <https://www.gnu.org/licenses/>.

using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace Sovereign.WorldGen.Output;

/// <summary>
///     A decoded RGBA image: 8 bits per channel, row-major, top row first.
/// </summary>
public sealed class RgbaImage
{
    /// <summary>
    ///     Width of the image in pixels.
    /// </summary>
    public required int Width { get; init; }

    /// <summary>
    ///     Height of the image in pixels.
    /// </summary>
    public required int Height { get; init; }

    /// <summary>
    ///     Packed RGBA pixel data in row-major order, top row first.
    /// </summary>
    public required byte[] Pixels { get; init; }
}

/// <summary>
///     Minimal PNG decoder for the client's spritesheet art. Supports 8-bit
///     non-interlaced truecolor (RGB) and truecolor-with-alpha (RGBA) images, with
///     all five scanline filters. Indexed and grayscale PNGs are rejected: the block
///     spritesheets are RGBA.
/// </summary>
public static class PngReader
{
    /// <summary>
    ///     PNG file signature.
    /// </summary>
    private static readonly byte[] Signature = { 137, 80, 78, 71, 13, 10, 26, 10 };

    /// <summary>
    ///     Decodes a PNG file into RGBA.
    /// </summary>
    /// <param name="path">Path of the PNG file.</param>
    /// <returns>Decoded image.</returns>
    /// <exception cref="InvalidDataException">If the file is not a supported PNG.</exception>
    public static RgbaImage Read(string path)
    {
        return Decode(File.ReadAllBytes(path));
    }

    /// <summary>
    ///     Decodes PNG bytes into RGBA.
    /// </summary>
    /// <param name="data">Complete PNG file contents.</param>
    /// <returns>Decoded image.</returns>
    /// <exception cref="InvalidDataException">If the data is not a supported PNG.</exception>
    public static RgbaImage Decode(byte[] data)
    {
        if (data.Length < Signature.Length || !data.AsSpan(0, Signature.Length).SequenceEqual(Signature))
        {
            throw new InvalidDataException("Not a PNG file.");
        }

        var width = 0;
        var height = 0;
        var colorType = -1;
        using var idat = new MemoryStream();
        var pos = Signature.Length;
        while (pos + 12 <= data.Length)
        {
            var length = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(pos, 4));
            var type = Encoding.ASCII.GetString(data.AsSpan(pos + 4, 4));
            var payload = data.AsSpan(pos + 8, length);
            pos += 12 + length;

            switch (type)
            {
                case "IHDR":
                    width = BinaryPrimitives.ReadInt32BigEndian(payload[..4]);
                    height = BinaryPrimitives.ReadInt32BigEndian(payload.Slice(4, 4));
                    var bitDepth = payload[8];
                    colorType = payload[9];
                    var interlace = payload[12];
                    if (bitDepth != 8 || (colorType != 2 && colorType != 6) || interlace != 0)
                    {
                        throw new InvalidDataException(
                            $"Unsupported PNG format: bit depth {bitDepth}, colour type {colorType}, " +
                            $"interlace {interlace}. Only 8-bit non-interlaced RGB/RGBA is supported.");
                    }

                    break;

                case "IDAT":
                    idat.Write(payload);
                    break;

                case "IEND":
                    return Unfilter(width, height, colorType, idat);
            }
        }

        throw new InvalidDataException("PNG ended without an IEND chunk.");
    }

    /// <summary>
    ///     Inflates the scanlines, reverses the per-row filters, and widens to RGBA.
    /// </summary>
    /// <param name="width">Image width in pixels.</param>
    /// <param name="height">Image height in pixels.</param>
    /// <param name="colorType">PNG colour type (2 = RGB, 6 = RGBA).</param>
    /// <param name="idat">Concatenated IDAT payloads.</param>
    /// <returns>Decoded image.</returns>
    private static RgbaImage Unfilter(int width, int height, int colorType, MemoryStream idat)
    {
        var channels = colorType == 6 ? 4 : 3;
        var stride = width * channels;
        var expected = (stride + 1) * height;

        idat.Position = 0;
        using var zlib = new ZLibStream(idat, CompressionMode.Decompress);
        using var inflated = new MemoryStream();
        zlib.CopyTo(inflated);
        var raw = inflated.ToArray();
        if (raw.Length != expected)
        {
            throw new InvalidDataException(
                $"Expected {expected} inflated bytes for a {width}x{height} image, but decoded {raw.Length}.");
        }

        var filtered = new byte[stride * height];
        for (var y = 0; y < height; ++y)
        {
            var filter = raw[y * (stride + 1)];
            var source = raw.AsSpan(y * (stride + 1) + 1, stride);
            var target = filtered.AsSpan(y * stride, stride);
            var prior = y > 0 ? filtered.AsSpan((y - 1) * stride, stride) : ReadOnlySpan<byte>.Empty;
            for (var i = 0; i < stride; ++i)
            {
                var left = i >= channels ? target[i - channels] : (byte)0;
                var up = y > 0 ? prior[i] : (byte)0;
                var upLeft = y > 0 && i >= channels ? prior[i - channels] : (byte)0;
                int predictor = filter switch
                {
                    0 => 0,
                    1 => left,
                    2 => up,
                    3 => (left + up) / 2,
                    4 => Paeth(left, up, upLeft),
                    _ => throw new InvalidDataException($"Unsupported PNG scanline filter {filter}.")
                };
                target[i] = (byte)(source[i] + predictor);
            }
        }

        var rgba = new byte[width * height * 4];
        for (var y = 0; y < height; ++y)
        {
            for (var x = 0; x < width; ++x)
            {
                var src = (y * width + x) * channels;
                var dst = (y * width + x) * 4;
                rgba[dst] = filtered[src];
                rgba[dst + 1] = filtered[src + 1];
                rgba[dst + 2] = filtered[src + 2];
                rgba[dst + 3] = channels == 4 ? filtered[src + 3] : (byte)255;
            }
        }

        return new RgbaImage { Width = width, Height = height, Pixels = rgba };
    }

    /// <summary>
    ///     Predictor for filter type 4 (Paeth).
    /// </summary>
    /// <param name="left">Pixel to the left (a).</param>
    /// <param name="up">Pixel above (b).</param>
    /// <param name="upLeft">Pixel above and to the left (c).</param>
    /// <returns>Predicted byte.</returns>
    private static int Paeth(int left, int up, int upLeft)
    {
        var p = left + up - upLeft;
        var pa = Math.Abs(p - left);
        var pb = Math.Abs(p - up);
        var pc = Math.Abs(p - upLeft);
        if (pa <= pb && pa <= pc) return left;
        return pb <= pc ? up : upLeft;
    }
}
