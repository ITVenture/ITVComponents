using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using ITVComponents.Helpers;
using ITVComponents.Logging;

namespace ITVComponents.SimpleReporting.PdfSharp.Internal
{
    /// <summary>
    /// Removes the transparency of png images by painting them onto a white background. PDF/A-1 does not allow transparency (soft masks),
    /// and PDFsharp embeds the alpha channel of a png as soft mask. Implemented without System.Drawing so it runs on every platform
    /// </summary>
    internal static class PngAlphaFlattener
    {
        private static readonly byte[] Signature = { 137, 80, 78, 71, 13, 10, 26, 10 };

        private static readonly uint[] CrcTable = CreateCrcTable();

        /// <summary>
        /// Gets a version of the given image without transparency
        /// </summary>
        /// <param name="imageData">the encoded image</param>
        /// <returns>an opaque rgb png, if the image is a png with transparency. Otherwise the original data</returns>
        public static byte[] FlattenOntoWhite(byte[] imageData)
        {
            if (!IsPng(imageData))
            {
                return imageData;
            }

            try
            {
                return Flatten(imageData);
            }
            catch (Exception ex)
            {
                // the image is still embedded unchanged, the document is just not strictly PDF/A-1 compliant
                LogEnvironment.LogEvent($"Unable to remove the transparency of a png image for PDF/A. The image is embedded unchanged: {ex.OutlineException()}", LogSeverity.Warning);
                return imageData;
            }
        }

        private static bool IsPng(byte[] data)
        {
            if (data == null || data.Length < Signature.Length)
            {
                return false;
            }

            for (int i = 0; i < Signature.Length; i++)
            {
                if (data[i] != Signature[i])
                {
                    return false;
                }
            }

            return true;
        }

        private static byte[] Flatten(byte[] data)
        {
            int width = 0, height = 0, bitDepth = 0, colorType = 0, interlace = 0;
            byte[] palette = null, transparency = null, physicalSize = null;
            var compressed = new MemoryStream();
            int pos = Signature.Length;
            while (pos + 8 <= data.Length)
            {
                int length = (int)ReadUInt32(data, pos);
                string type = Encoding.ASCII.GetString(data, pos + 4, 4);
                int start = pos + 8;
                if (length < 0 || start + length > data.Length)
                {
                    throw new InvalidDataException($"png chunk {type} exceeds the image data");
                }

                switch (type)
                {
                    case "IHDR":
                        width = (int)ReadUInt32(data, start);
                        height = (int)ReadUInt32(data, start + 4);
                        bitDepth = data[start + 8];
                        colorType = data[start + 9];
                        interlace = data[start + 12];
                        break;
                    case "PLTE":
                        palette = Slice(data, start, length);
                        break;
                    case "tRNS":
                        transparency = Slice(data, start, length);
                        break;
                    case "pHYs":
                        physicalSize = Slice(data, start, length);
                        break;
                    case "IDAT":
                        compressed.Write(data, start, length);
                        break;
                }

                if (type == "IEND")
                {
                    break;
                }

                pos = start + length + 4;
            }

            bool hasAlpha = colorType == 4 || colorType == 6 || transparency != null;
            if (!hasAlpha)
            {
                return data;
            }

            if (interlace != 0)
            {
                LogEnvironment.LogEvent("Interlaced png images with transparency are not flattened for PDF/A. The image is embedded unchanged.", LogSeverity.Warning);
                return data;
            }

            int channels = colorType switch
            {
                0 => 1,
                2 => 3,
                3 => 1,
                4 => 2,
                6 => 4,
                _ => throw new InvalidDataException($"unknown png color type {colorType}")
            };

            if (colorType == 3 && palette == null)
            {
                throw new InvalidDataException("palette image without PLTE chunk");
            }

            int bitsPerPixel = channels * bitDepth;
            int stride = (width * bitsPerPixel + 7) / 8;
            int bytesPerPixel = Math.Max(1, bitsPerPixel / 8);
            byte[] raw = Inflate(compressed.ToArray(), (stride + 1) * height);
            var rgb = new byte[height * (width * 3 + 1)];
            var previous = new byte[stride];
            var current = new byte[stride];
            for (int y = 0; y < height; y++)
            {
                int rowStart = y * (stride + 1);
                Unfilter(raw[rowStart], raw, rowStart + 1, current, previous, bytesPerPixel);
                int target = y * (width * 3 + 1);
                rgb[target++] = 0; // filter type none
                for (int x = 0; x < width; x++)
                {
                    GetPixel(current, x, colorType, bitDepth, channels, palette, transparency, out int r, out int g, out int b, out int a);
                    rgb[target++] = Composite(r, a);
                    rgb[target++] = Composite(g, a);
                    rgb[target++] = Composite(b, a);
                }

                var tmp = previous;
                previous = current;
                current = tmp;
            }

            return Encode(width, height, rgb, physicalSize);
        }

        private static void GetPixel(byte[] row, int x, int colorType, int bitDepth, int channels, byte[] palette, byte[] transparency, out int r, out int g, out int b, out int a)
        {
            switch (colorType)
            {
                case 0:
                {
                    int raw = ReadSample(row, x, 0, channels, bitDepth);
                    r = g = b = To8Bit(raw, bitDepth);
                    a = transparency != null && transparency.Length >= 2 && raw == ((transparency[0] << 8) | transparency[1]) ? 0 : 255;
                    break;
                }
                case 2:
                {
                    int rr = ReadSample(row, x, 0, channels, bitDepth);
                    int gg = ReadSample(row, x, 1, channels, bitDepth);
                    int bb = ReadSample(row, x, 2, channels, bitDepth);
                    r = To8Bit(rr, bitDepth);
                    g = To8Bit(gg, bitDepth);
                    b = To8Bit(bb, bitDepth);
                    a = transparency != null && transparency.Length >= 6
                                             && rr == ((transparency[0] << 8) | transparency[1])
                                             && gg == ((transparency[2] << 8) | transparency[3])
                                             && bb == ((transparency[4] << 8) | transparency[5])
                        ? 0
                        : 255;
                    break;
                }
                case 3:
                {
                    int index = ReadSample(row, x, 0, channels, bitDepth);
                    if (index * 3 + 2 >= palette.Length)
                    {
                        throw new InvalidDataException($"palette index {index} is out of range");
                    }

                    r = palette[index * 3];
                    g = palette[index * 3 + 1];
                    b = palette[index * 3 + 2];
                    a = transparency != null && index < transparency.Length ? transparency[index] : 255;
                    break;
                }
                case 4:
                    r = g = b = To8Bit(ReadSample(row, x, 0, channels, bitDepth), bitDepth);
                    a = To8Bit(ReadSample(row, x, 1, channels, bitDepth), bitDepth);
                    break;
                default:
                    r = To8Bit(ReadSample(row, x, 0, channels, bitDepth), bitDepth);
                    g = To8Bit(ReadSample(row, x, 1, channels, bitDepth), bitDepth);
                    b = To8Bit(ReadSample(row, x, 2, channels, bitDepth), bitDepth);
                    a = To8Bit(ReadSample(row, x, 3, channels, bitDepth), bitDepth);
                    break;
            }
        }

        private static int ReadSample(byte[] row, int x, int channel, int channels, int bitDepth)
        {
            int sampleIndex = x * channels + channel;
            switch (bitDepth)
            {
                case 8:
                    return row[sampleIndex];
                case 16:
                    return (row[sampleIndex * 2] << 8) | row[sampleIndex * 2 + 1];
                case 1:
                case 2:
                case 4:
                {
                    int bit = sampleIndex * bitDepth;
                    int shift = 8 - bitDepth - bit % 8;
                    return (row[bit / 8] >> shift) & ((1 << bitDepth) - 1);
                }
                default:
                    throw new InvalidDataException($"unsupported png bit depth {bitDepth}");
            }
        }

        private static int To8Bit(int value, int bitDepth)
        {
            switch (bitDepth)
            {
                case 8:
                    return value;
                case 16:
                    return value >> 8;
                default:
                    return value * 255 / ((1 << bitDepth) - 1);
            }
        }

        private static byte Composite(int color, int alpha)
        {
            // same blending as the color handling of the generator: the color is put on a white background
            return (byte)((color * alpha + 255 * (255 - alpha)) / 255);
        }

        private static void Unfilter(byte filter, byte[] raw, int offset, byte[] current, byte[] previous, int bpp)
        {
            for (int i = 0; i < current.Length; i++)
            {
                int value = raw[offset + i];
                int left = i >= bpp ? current[i - bpp] : 0;
                int up = previous[i];
                int upLeft = i >= bpp ? previous[i - bpp] : 0;
                switch (filter)
                {
                    case 0:
                        break;
                    case 1:
                        value += left;
                        break;
                    case 2:
                        value += up;
                        break;
                    case 3:
                        value += (left + up) / 2;
                        break;
                    case 4:
                        value += Paeth(left, up, upLeft);
                        break;
                    default:
                        throw new InvalidDataException($"unknown png filter type {filter}");
                }

                current[i] = (byte)value;
            }
        }

        private static int Paeth(int a, int b, int c)
        {
            int p = a + b - c;
            int pa = Math.Abs(p - a);
            int pb = Math.Abs(p - b);
            int pc = Math.Abs(p - c);
            if (pa <= pb && pa <= pc)
            {
                return a;
            }

            return pb <= pc ? b : c;
        }

        private static byte[] Inflate(byte[] compressed, int expectedLength)
        {
            using (var input = new MemoryStream(compressed))
            using (var zlib = new ZLibStream(input, CompressionMode.Decompress))
            {
                var retVal = new byte[expectedLength];
                int read = 0;
                while (read < expectedLength)
                {
                    int n = zlib.Read(retVal, read, expectedLength - read);
                    if (n == 0)
                    {
                        throw new InvalidDataException("png image data is truncated");
                    }

                    read += n;
                }

                return retVal;
            }
        }

        private static byte[] Encode(int width, int height, byte[] filteredRgb, byte[] physicalSize)
        {
            using (var output = new MemoryStream())
            {
                output.Write(Signature, 0, Signature.Length);
                var header = new byte[13];
                WriteUInt32(header, 0, (uint)width);
                WriteUInt32(header, 4, (uint)height);
                header[8] = 8; // bit depth
                header[9] = 2; // rgb
                WriteChunk(output, "IHDR", header);
                if (physicalSize != null)
                {
                    WriteChunk(output, "pHYs", physicalSize);
                }

                using (var compressed = new MemoryStream())
                {
                    using (var zlib = new ZLibStream(compressed, CompressionLevel.Optimal, true))
                    {
                        zlib.Write(filteredRgb, 0, filteredRgb.Length);
                    }

                    WriteChunk(output, "IDAT", compressed.ToArray());
                }

                WriteChunk(output, "IEND", Array.Empty<byte>());
                return output.ToArray();
            }
        }

        private static void WriteChunk(Stream output, string type, byte[] data)
        {
            var buffer = new byte[4];
            WriteUInt32(buffer, 0, (uint)data.Length);
            output.Write(buffer, 0, 4);
            var typeAndData = new byte[4 + data.Length];
            Encoding.ASCII.GetBytes(type, 0, 4, typeAndData, 0);
            Buffer.BlockCopy(data, 0, typeAndData, 4, data.Length);
            output.Write(typeAndData, 0, typeAndData.Length);
            WriteUInt32(buffer, 0, Crc(typeAndData));
            output.Write(buffer, 0, 4);
        }

        private static byte[] Slice(byte[] data, int start, int length)
        {
            var retVal = new byte[length];
            Buffer.BlockCopy(data, start, retVal, 0, length);
            return retVal;
        }

        private static uint ReadUInt32(byte[] data, int offset)
        {
            return ((uint)data[offset] << 24) | ((uint)data[offset + 1] << 16) | ((uint)data[offset + 2] << 8) | data[offset + 3];
        }

        private static void WriteUInt32(byte[] data, int offset, uint value)
        {
            data[offset] = (byte)(value >> 24);
            data[offset + 1] = (byte)(value >> 16);
            data[offset + 2] = (byte)(value >> 8);
            data[offset + 3] = (byte)value;
        }

        private static uint Crc(IEnumerable<byte> data)
        {
            uint crc = 0xFFFFFFFF;
            foreach (var b in data)
            {
                crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
            }

            return crc ^ 0xFFFFFFFF;
        }

        private static uint[] CreateCrcTable()
        {
            var retVal = new uint[256];
            for (uint n = 0; n < 256; n++)
            {
                uint c = n;
                for (int k = 0; k < 8; k++)
                {
                    c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
                }

                retVal[n] = c;
            }

            return retVal;
        }
    }
}
